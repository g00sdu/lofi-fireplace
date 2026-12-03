using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Загрузка, проверка SHA-256 и атомарная замена компонентов (yt-dlp, QuickJS, mpv).</summary>
internal sealed partial class TrayAppContext
{
    private bool ComponentsPresent =>
        File.Exists(_mpvPath)
        && File.Exists(_ytDlpPath)
        && File.Exists(Path.Combine(_toolsDir, "qjs.exe"));
    private CancellationTokenSource? _install;

    private sealed record Asset(string Url, string Sha);

    private static readonly Asset StableYt = new Asset(
        "https://github.com/yt-dlp/yt-dlp/releases/download/2026.10.26/yt-dlp.exe",
        "f5389d3698ecde4ef06f4e6b1ce0294fe9ac1396228c8990b8d3416d6d177a7d"
    );
    private static readonly Asset StableMpv = new Asset(
        "https://github.com/zhongfly/mpv-winbuild/releases/download/2026-11-19-b7339522cd/mpv-x86_64-20261119-git-b7339522cd.7z",
        "be4986a504be2ed3176e1074feee52e7cc6482abf8f88103fe056cc612665bdc"
    );

    private async Task GetComponent(bool mpv, string file, CancellationToken token)
    {
        string repo = mpv ? "zhongfly/mpv-winbuild" : "yt-dlp/yt-dlp";
        var fallback = mpv ? StableMpv : StableYt;
        string name = mpv ? "mpv" : "yt-dlp";
        Asset? latest = null;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(8000);
            using var res = await Http.GetAsync(
                "https://api.github.com/repos/" + repo + "/releases/latest",
                deadline.Token
            );
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                string n = asset.GetProperty("name").GetString() ?? "";
                if (
                    mpv
                        ? !System.Text.RegularExpressions.Regex.IsMatch(
                            n,
                            @"^mpv-x86_64-\d{8}-git-[a-zA-Z0-9]+\.7z$"
                        )
                        : n != "yt-dlp.exe"
                )
                    continue;
                string url = asset.GetProperty("browser_download_url").GetString() ?? "";
                string hash = asset.GetProperty("digest").GetString() ?? "";
                if (
                    url.StartsWith(
                        "https://github.com/" + repo + "/releases/download/",
                        StringComparison.Ordinal
                    ) && System.Text.RegularExpressions.Regex.IsMatch(hash, "^sha256:[a-f0-9]{64}$")
                )
                    latest = new Asset(url, hash.Substring(7));
                break;
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Log(name + ": API недоступен: " + ex.Message);
        }
        token.ThrowIfCancellationRequested();
        if (latest != null)
            try
            {
                await FetchAsset(latest, file, name, token);
                return;
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                Log(name + ": " + ex.Message);
            }
        await FetchAsset(fallback, file, name + " (закреплённый релиз)", token);
    }

    private async Task FetchAsset(Asset asset, string file, string label, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await Http.GetAsync(
            asset.Url,
            HttpCompletionOption.ResponseHeadersRead,
            timeout.Token
        );
        response.EnsureSuccessStatusCode();
        using var source = await response.Content.ReadAsStreamAsync();
        using var abort = timeout.Token.Register(source.Dispose);
        long total = response.Content.Headers.ContentLength ?? 0,
            count = 0;
        var timer = Stopwatch.StartNew();
        const long limit = 180 * 1024 * 1024;
        if (total > limit)
            throw new IOException("Слишком большой файл: " + label);
        using (var dest = File.Create(file))
        {
            var buf = new byte[65536];
            int read;
            while ((read = await source.ReadAsync(buf, 0, buf.Length, timeout.Token)) > 0)
            {
                count += read;
                if (count > limit)
                    throw new IOException("Превышен предел загрузки: " + label);
                await dest.WriteAsync(buf, 0, read, timeout.Token);
                ReportDownloadProgress(
                    label,
                    count,
                    total,
                    count / Math.Max(.01, timer.Elapsed.TotalSeconds)
                );
            }
        }
        if (count == 0 || (total > 0 && count != total) || ProfileFiles.Hash(file) != asset.Sha)
            throw new IOException("Не совпали размер или SHA-256: " + label);
    }

    private async Task Prepare(string stage, bool reset, CancellationToken token)
    {
        string tools = Path.Combine(stage, "tools");
        Directory.CreateDirectory(tools);
        await GetComponent(false, Path.Combine(tools, "yt-dlp.exe"), token);
        await FetchAsset(
            new Asset(
                "https://github.com/quickjs-ng/quickjs/releases/download/v0.18.0/qjs-windows-x86_64.exe",
                "ff03398d74ea6e6bd3a8e58058f7003225abcac229d7d57775b7aaae812a49c7"
            ),
            Path.Combine(tools, "qjs.exe"),
            "QuickJS-NG",
            token
        );
        string archive = Path.Combine(stage, "mpv.7z");
        await GetComponent(true, archive, token);
        ReportDownloadStage("Распаковка mpv…");
        await RunLowPriorityAsync(() => MpvPackage.Extract(archive, tools, token));
        File.Delete(archive);
        if (reset)
        {
            Launcher.CopyShell(Launcher.Source, stage);
            string link = Launcher.Source + ".release-url";
            if (File.Exists(link))
            {
                if (
                    !Uri.TryCreate(File.ReadAllText(link).Trim(), UriKind.Absolute, out var uri)
                    || uri.Scheme != "https"
                )
                    throw new IOException(
                        "В .release-url нужна прямая HTTPS-ссылка на EXE этой версии."
                    );
                var shell = Directory.GetFiles(Path.Combine(stage, "app"), "*.exe").Single();
                await FetchAsset(
                    new Asset(uri.AbsoluteUri, ProfileFiles.Hash(Launcher.Source)),
                    shell,
                    "Lofi Fireplace",
                    token
                );
            }
        }
        token.ThrowIfCancellationRequested();
    }

    public async void StartToolsDownload(bool autoPlayAfter) =>
        await InstallAsync(false, autoPlayAfter);

    private async Task InstallAsync(bool reset, bool autoPlay)
    {
        if (_install != null)
        {
            if (
                MessageBox.Show("Отменить текущую загрузку?", "Компоненты", MessageBoxButtons.YesNo)
                == DialogResult.Yes
            )
                _install.Cancel();
            return;
        }

        bool hasLookups;
        lock (_lookupsLock)
            hasLookups = _lookups.Count != 0;

        if (hasLookups || !_playGate.Wait(0))
        {
            MessageBox.Show("Дождитесь окончания поиска или переключения трека.");
            return;
        }

        Guid id = Guid.NewGuid();
        string stage = Launcher.Stage(id);
        bool handedOff = false,
            ok = false;
        using var cancel = new CancellationTokenSource();
        try
        {
            if (reset)
            {
                if (!File.Exists(Launcher.Source))
                    throw new IOException(
                        "Запустите плеер из распакованного комплекта. Для восстановления нужен исходный EXE."
                    );
                if (
                    MessageBox.Show(
                        "Будут заменены установленный плеер и его компоненты. Настройки, очередь, избранное, темы поиска, логи и своя иконка будут удалены.\n\nСначала скачаем и проверим новый комплект. Исходный файл запуска останется. Продолжить?",
                        "Чистая переустановка",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2
                    ) != DialogResult.Yes
                )
                    return;
            }
            _install = cancel;
            _toolsReady = false;
            StopPlaybackInternal();
            SetNowPlaying("—");
            ReportDownloadStage("Подготовка новой установки…");
            SetStatus("установка компонентов");
            RefreshMenuEnablement();
            await Task.Run(() => Prepare(stage, reset, cancel.Token));
            cancel.Token.ThrowIfCancellationRequested();
            if (reset)
            {
                using var me = Process.GetCurrentProcess();
                Launcher.Start(Launcher.Source, "--activate " + me.Id + " " + id.ToString("N"));
                handedOff = true;
            }
            else
            {
                string? old = ProfileFiles.Swap(_toolsDir, Path.Combine(stage, "tools"));
                if (old != null)
                    try
                    {
                        await Task.Run(() => ProfileFiles.Remove(old));
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(
                            "Компоненты обновлены; старую папку не удалось очистить: "
                                + old
                                + "\n"
                                + ex.Message
                        );
                    }
            }
            ok = true;
        }
        catch (Exception ex)
        {
            SetStatus(cancel.IsCancellationRequested ? "загрузка отменена" : "ошибка установки");
            if (!cancel.IsCancellationRequested)
                MessageBox.Show("Установка не завершена.\n" + ex.Message, "Lofi Fireplace");
        }
        finally
        {
            if (!handedOff)
                try
                {
                    ProfileFiles.Remove(stage);
                }
                catch (Exception ex)
                {
                    Log(ex.Message);
                }
            _toolsReady = ComponentsPresent;
            _install = null;
            EndDownloadProgress();
            RefreshMenuEnablement();
            NotifyStateChanged();
            _playGate.Release();
        }
        if (handedOff)
        {
            Exit();
            return;
        }
        if (ok)
        {
            SetStatus("готово");
            if (autoPlay)
                await PlayRandomAsync();
        }
    }
}
