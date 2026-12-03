using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace LofiFireplaceTray;

/// <summary>Текстовые запросы к yt-dlp: поиск, раскрытие плейлистов и кэш треков плейлистов.</summary>
internal sealed partial class TrayAppContext
{
    private async Task<List<VideoResult>> SearchYouTubeAsync(string query, int max)
    {
        var result = await RunYtDlpAsync(
            "--print \"%(.{id,title,webpage_url})j\" --flat-playlist --no-warnings --ignore-errors -- "
                + MpvEngine.QuoteArg($"ytsearch{max}:{query}"),
            timeoutMs: 60_000
        );

        if (result.TimedOut)
            throw new InvalidOperationException("Поиск занял больше минуты — проверьте интернет.");

        var list = ParseFlatJson(result.StdOut, preferWebpageUrl: true);
        if (list.Count == 0 && result.ExitCode != 0)
            throw new InvalidOperationException("yt-dlp ошибка: " + Trim(result.StdErr, 300));
        return list;
    }

    private async Task<List<VideoResult>> LoadPlaylistTracksAsync(string playlistUrl)
    {
        Log(
            (IsPlaylistUrl(playlistUrl) ? "Загрузка плейлиста: " : "Получение данных видео: ")
                + playlistUrl
        );
        var result = await RunYtDlpAsync(
            "--print \"%(.{id,title,webpage_url})j\" --flat-playlist --no-warnings --ignore-errors -- "
                + MpvEngine.QuoteArg(playlistUrl),
            timeoutMs: 120_000
        );
        if (result.TimedOut)
            throw new InvalidOperationException("Загрузка плейлиста заняла больше 2 минут.");
        return ParseFlatJson(result.StdOut, preferWebpageUrl: false);
    }

    internal sealed record YtDlpResult(int ExitCode, string StdOut, string StdErr, bool TimedOut);

    private async Task<YtDlpResult> RunYtDlpAsync(string arguments, int timeoutMs)
    {
        if (_install != null || _shuttingDown)
            throw new InvalidOperationException("Плеер занят обслуживанием.");

        var psi = new ProcessStartInfo
        {
            FileName = _ytDlpPath,
            Arguments =
                "--ignore-config --encoding utf-8 --js-runtimes "
                + MpvEngine.QuoteArg("quickjs:" + Path.Combine(_toolsDir, "qjs.exe"))
                + " "
                + arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var p =
            Process.Start(psi)
            ?? throw new InvalidOperationException("Не удалось запустить yt-dlp.");

        lock (_lookupsLock)
            _lookups.Add(p);
        try
        {
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();

            var finished = await WaitForExitAsync(p, timeoutMs);
            if (!finished)
            {
                Log("yt-dlp таймаут (" + timeoutMs + " мс) — завершаю принудительно.");
                try
                {
                    KillProcTree(p);
                }
                catch { }
                return new YtDlpResult(-1, "", "timeout", TimedOut: true);
            }
            return new YtDlpResult(p.ExitCode, await outTask, await errTask, TimedOut: false);
        }
        finally
        {
            lock (_lookupsLock)
                _lookups.Remove(p);
        }
    }

    private static List<VideoResult> ParseFlatJson(string output, bool preferWebpageUrl)
    {
        var list = new List<VideoResult>();
        foreach (var rawLine in output.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                string? id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                string? title = root.TryGetProperty("title", out var tEl) ? tEl.GetString() : null;
                string? url = root.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
                string? webpage = root.TryGetProperty("webpage_url", out var wEl)
                    ? wEl.GetString()
                    : null;

                string? finalUrl;
                if (preferWebpageUrl && !string.IsNullOrWhiteSpace(webpage))
                    finalUrl = webpage;
                else if (!string.IsNullOrWhiteSpace(id))
                    finalUrl = "https://www.youtube.com/watch?v=" + id;
                else if (
                    !string.IsNullOrWhiteSpace(url)
                    && url!.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                )
                    finalUrl = url;
                else
                    finalUrl = null;

                if (MediaLinks.Valid(finalUrl))
                    list.Add(
                        new VideoResult(
                            string.IsNullOrWhiteSpace(title) ? "YouTube audio" : title!,
                            finalUrl!
                        )
                    );
            }
            catch { }
        }
        return list;
    }

    private async Task EnsurePlaylistCacheAsync()
    {
        if (_playlistCache.Count > 0)
            return;

        if (_activeLocalPlaylistOverride != null)
        {
            _playlistCache = _activeLocalPlaylistOverride
                .Tracks.Select(t => new VideoResult(t.Title, t.Url))
                .ToList();
            if (_playlistCache.Count == 0)
                throw new InvalidOperationException("В выбранном плейлисте нет треков.");
            return;
        }

        var merged = new List<VideoResult>();

        if (_activePlaylistOverride == null)
        {
            foreach (var local in _cfg.LocalPlaylists)
                merged.AddRange(local.Tracks.Select(t => new VideoResult(t.Title, t.Url)));
        }

        var urlSources =
            _activePlaylistOverride != null
                ? new List<string> { _activePlaylistOverride }
                : _cfg.CustomPlaylists.ToList();

        if (urlSources.Count > 0)
        {
            SetStatus("загружаю плейлисты...");
            foreach (var playlist in urlSources)
            {
                try
                {
                    merged.AddRange(await LoadPlaylistTracksAsync(playlist));
                }
                catch (Exception ex)
                {
                    Log("Ошибка плейлиста " + playlist + ": " + ex.Message);
                }
            }
        }

        if (merged.Count == 0)
            throw new InvalidOperationException("Не удалось получить треки из плейлистов.");

        _playlistCache = merged;
        Log("Кэш плейлистов: " + merged.Count + " треков.");
    }
}
