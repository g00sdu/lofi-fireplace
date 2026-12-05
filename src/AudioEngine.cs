using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LofiFireplaceTray;

/// <summary>Клиент локального именованного канала mpv (--input-ipc-server).</summary>
internal static class MpvPipe
{
    public static async Task SendAsync(string pipeName, string jsonLine, Action<string> log)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous
            );
            await pipe.ConnectAsync(1200);

            using var writer = new StreamWriter(pipe, new UTF8Encoding(false));
            await writer.WriteAsync(jsonLine);
            await writer.FlushAsync();
        }
        catch (Exception ex)
        {
            log("Ошибка IPC mpv: " + ex.Message);
        }
    }

    /// <summary>
    /// Запрашивает time-pos, duration и pause за одно подключение к каналу.
    /// Игнорирует асинхронные события mpv ("event"), дожидаясь ответов по request_id.
    /// </summary>
    public static async Task<PlaybackProgress?> QueryProgressAsync(string pipeName)
    {
        const int posReqId = 101;
        const int durReqId = 102;
        const int pauseReqId = 103;

        try
        {
            using var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous
            );
            await pipe.ConnectAsync(800);

            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 128, leaveOpen: true);
            await writer.WriteAsync(
                "{\"command\":[\"get_property\",\"time-pos\"],\"request_id\":101}\n"
                    + "{\"command\":[\"get_property\",\"duration\"],\"request_id\":102}\n"
                    + "{\"command\":[\"get_property\",\"pause\"],\"request_id\":103}\n"
            );
            await writer.FlushAsync();

            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 512, leaveOpen: true);
            bool gotPos = false;
            bool gotDur = false;
            bool gotPause = false;
            double? pos = null;
            double? dur = null;
            bool? paused = null;

            var deadline = Stopwatch.StartNew();
            const int totalTimeoutMs = 900;

            while (
                (!gotPos || !gotDur || !gotPause) && deadline.ElapsedMilliseconds < totalTimeoutMs
            )
            {
                int remaining = totalTimeoutMs - (int)deadline.ElapsedMilliseconds;
                if (remaining <= 0)
                    break;

                var readTask = reader.ReadLineAsync();
                if (await Task.WhenAny(readTask, Task.Delay(remaining)) != readTask)
                    break;

                var line = readTask.Result;
                if (line == null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (
                        !root.TryGetProperty("request_id", out var idEl)
                        || idEl.ValueKind != JsonValueKind.Number
                    )
                        continue; // Пропускаем асинхронные события mpv без нашего request_id.

                    int id = idEl.GetInt32();
                    double? num =
                        root.TryGetProperty("data", out var data)
                        && data.ValueKind == JsonValueKind.Number
                            ? data.GetDouble()
                            : (double?)null;

                    if (id == posReqId)
                    {
                        gotPos = true;
                        pos = num;
                    }
                    else if (id == durReqId)
                    {
                        gotDur = true;
                        dur = num.HasValue && num.Value > 0 ? num : null;
                    }
                    else if (id == pauseReqId)
                    {
                        gotPause = true;
                        if (
                            root.TryGetProperty("data", out var flag)
                            && flag.ValueKind == JsonValueKind.True
                        )
                            paused = true;
                        else if (flag.ValueKind == JsonValueKind.False)
                            paused = false;
                    }
                }
                catch { }
            }

            if (pos.HasValue && !double.IsNaN(pos.Value) && pos.Value >= 0)
                return new PlaybackProgress(pos.Value, dur, paused);
        }
        catch { }

        return null;
    }
}

/// <summary>
/// Управляет одним процессом mpv на время одного трека.
/// Все IPC-команды сериализуются через семафор; частые изменения громкости и перемотки схлопываются.
/// </summary>
internal sealed class MpvEngine : IDisposable
{
    private readonly TrayAppContext _ctx;
    private Process? _proc;
    private string? _pipeName;
    private readonly SemaphoreSlim _commands = new SemaphoreSlim(1, 1);
    private int _volumeGeneration;
    private int _seekGeneration;
    private volatile bool _manualStop;
    private volatile bool _disposed;
    private DateTime _startUtc;

    /// <summary>Процесс mpv завершился сам (true = ненулевой код выхода).</summary>
    public event Action<bool>? NaturalEnded;

    public bool IsActive
    {
        get
        {
            try
            {
                return _proc is { HasExited: false };
            }
            catch
            {
                return false;
            }
        }
    }

    public MpvEngine(TrayAppContext ctx)
    {
        _ctx = ctx;
    }

    public Task PlayAsync(string url, int volume, bool loop, bool lowQuality)
    {
        Stop();
        _pipeName = "lofi-fireplace-" + Guid.NewGuid().ToString("N");

        var args = new StringBuilder(512);
        // Минимальный аудио-режим без видеоокна, OSD/OSC и консольного ввода — экономит ОЗУ.
        args.Append(
            "--no-config --no-video --audio-display=no --force-window=no --idle=no "
                + "--no-osc --osd-level=0 --no-input-terminal "
                + "--msg-level=all=warn --term-status-msg= --term-playing-msg= "
        );
        // Ограничиваем буфер демультиплексора (4 МБ вперёд, 1 МБ назад для мгновенной перемотки -10с).
        args.Append("--demuxer-max-bytes=4MiB --demuxer-max-back-bytes=1MiB ");
        args.Append(lowQuality ? "--ytdl-format=worstaudio " : "--ytdl-format=bestaudio/best ");
        // Короткие сетевые сбои mpv переподключает сам; зависания ловит PlaybackWatchdog.
        args.Append("--network-timeout=20 ");
        args.Append(
            "--stream-lavf-o=reconnect=1,reconnect_streamed=1,reconnect_on_network_error=1,reconnect_delay_max=3 "
        );
        args.Append("--volume=").Append(volume).Append(' ');
        args.Append("--ytdl-raw-options=js-runtimes=quickjs ");
        args.Append("--input-ipc-server=").Append(_pipeName).Append(' ');
        args.Append("--loop-file=").Append(loop ? "inf" : "no").Append(' ');
        args.Append("--script-opts=ytdl_hook-ytdl_path=")
            .Append(QuoteArg(_ctx.YtDlpPath))
            .Append(' ');
        args.Append(QuoteArg(url));

        _ctx.Log("mpv start: " + url);
        _manualStop = false;
        _startUtc = DateTime.UtcNow;

        var p = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _ctx.MpvPath,
                Arguments = args.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(_ctx.MpvPath)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
            EnableRaisingEvents = true,
        };
        p.StartInfo.EnvironmentVariables["PATH"] =
            Path.GetDirectoryName(_ctx.YtDlpPath)
            + ";"
            + Environment.GetEnvironmentVariable("PATH");

        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null)
                return;
            var t = e.Data.Trim();
            if (
                t.StartsWith("A:")
                || t.StartsWith("AV:")
                || t.StartsWith("V:")
                || t.IndexOf("Cache:", StringComparison.Ordinal) >= 0
            )
                return;
            _ctx.Log("[mpv] " + PlaybackLog.SafeLine(e.Data));
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                _ctx.Log("[mpv!] " + PlaybackLog.SafeLine(e.Data));
        };
        p.Exited += (_, _) =>
        {
            var played = DateTime.UtcNow - _startUtc;
            _ctx.Log(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "mpv завершился ({0:F0}с, manualStop={1})",
                    played.TotalSeconds,
                    _manualStop
                )
            );
            bool failed;
            try
            {
                failed = p.ExitCode != 0;
            }
            catch
            {
                failed = true;
            }
            if (!_manualStop)
                NaturalEnded?.Invoke(failed);
        };

        _proc = p;
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return Task.CompletedTask;
    }

    public void SetVolume(int volume) =>
        _ = Send("{\"command\":[\"set_property\",\"volume\"," + volume + "]}\n", coalesceVolume: true);

    public void SetPaused(bool paused) =>
        _ = Send(
            "{\"command\":[\"set_property\",\"pause\"," + (paused ? "true" : "false") + "]}\n"
        );

    public void SetLoop(bool loop) =>
        _ = Send(
            "{\"command\":[\"set_property\",\"loop-file\",\"" + (loop ? "inf" : "no") + "\"]}\n"
        );

    public Task SeekAbsoluteAsync(double seconds) =>
        Send(
            "{\"command\":[\"seek\","
                + seconds.ToString("0.0", CultureInfo.InvariantCulture)
                + ",\"absolute\"]}\n",
            coalesceSeek: true
        );

    public Task SeekRelativeAsync(double deltaSeconds) =>
        Send(
            "{\"command\":[\"seek\","
                + deltaSeconds.ToString("0.0", CultureInfo.InvariantCulture)
                + ",\"relative\"]}\n"
        );

    public async Task<PlaybackProgress?> GetProgressAsync()
    {
        var proc = _proc;
        var pipe = _pipeName;
        if (proc == null || pipe == null || _manualStop)
            return null;
        try
        {
            if (proc.HasExited)
                return null;
        }
        catch
        {
            return null;
        }
        return await MpvPipe.QueryProgressAsync(pipe);
    }

    private async Task Send(string json, bool coalesceVolume = false, bool coalesceSeek = false)
    {
        var proc = _proc;
        var pipe = _pipeName;
        if (proc == null || pipe == null || _disposed)
            return;

        int volGen = coalesceVolume ? Interlocked.Increment(ref _volumeGeneration) : 0;
        int seekGen = coalesceSeek ? Interlocked.Increment(ref _seekGeneration) : 0;

        bool entered = false;
        try
        {
            await _commands.WaitAsync();
            entered = true;
            if (
                _disposed
                || proc != _proc
                || _manualStop
                || (coalesceVolume && volGen != Volatile.Read(ref _volumeGeneration))
                || (coalesceSeek && seekGen != Volatile.Read(ref _seekGeneration))
            )
                return;

            try
            {
                if (proc.HasExited)
                    return;
            }
            catch (InvalidOperationException)
            {
                return;
            }

            await MpvPipe.SendAsync(pipe, json, _ctx.Log);
        }
        catch (ObjectDisposedException) { }
        finally
        {
            if (entered)
            {
                try
                {
                    _commands.Release();
                }
                catch (ObjectDisposedException) { }
            }
        }
    }

    public void Stop()
    {
        _manualStop = true;
        var proc = _proc;
        _proc = null;
        _pipeName = null;
        if (proc == null)
            return;

        try
        {
            bool running = false;
            try
            {
                running = !proc.HasExited;
            }
            catch { }
            if (running)
                TrayAppContext.KillProcTree(proc);
        }
        catch (Exception ex)
        {
            _ctx.Log("Ошибка остановки mpv: " + ex.Message);
        }
        finally
        {
            try
            {
                proc.Dispose();
            }
            catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
        try
        {
            _commands.Dispose();
        }
        catch { }
    }

    public static string QuoteArg(string s)
    {
        var sb = new StringBuilder("\"");
        int bs = 0;
        foreach (var c in s)
        {
            if (c == '\\')
            {
                bs++;
                continue;
            }
            if (bs > 0)
                sb.Append('\\', c == '"' ? bs * 2 : bs);
            bs = 0;
            if (c == '"')
                sb.Append('\\');
            sb.Append(c);
        }
        sb.Append('\\', bs * 2).Append('"');
        return sb.ToString();
    }
}
