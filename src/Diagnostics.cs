using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Статус в трее, уведомления, запись и ротация журнала.</summary>
internal sealed partial class TrayAppContext
{
    private readonly object _logLock = new object();
    private bool _logDirCreated;

    private void SetStatus(string text)
    {
        _statusText = text;
        RunOnUi(() =>
        {
            _statusItem.Text = "Статус: " + text;
            try
            {
                _tray.Text = Trim("Lofi Fireplace — " + text, 63);
            }
            catch { }
        });
        NotifyStateChanged();
    }

    private void SetNowPlaying(string title)
    {
        _nowPlayingTitle = string.IsNullOrWhiteSpace(title) ? "—" : title;
        RunOnUi(() => _nowPlayingItem.Text = "Сейчас: " + Trim(_nowPlayingTitle, 70));
        NotifyStateChanged();
    }

    private void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        if (!_cfg.EnableNotifications)
            return;
        RunOnUi(() =>
        {
            try
            {
                if (!_cfg.EnableNotifications || _shuttingDown)
                    return;
                _tray.BalloonTipTitle = title;
                _tray.BalloonTipText = Trim(text, 230);
                _tray.BalloonTipIcon = icon;
                _tray.ShowBalloonTip(4000);
            }
            catch { }
        });
    }

    internal void Log(string message)
    {
        if (!_cfg.EnableLogging)
            return;
        lock (_logLock)
        {
            try
            {
                if (!_logDirCreated)
                {
                    Directory.CreateDirectory(_logDir);
                    _logDirCreated = true;
                }
                File.AppendAllText(
                    _logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}",
                    Encoding.UTF8
                );
            }
            catch { }
        }
    }

    private void LogException(string where, Exception ex)
    {
        Log($"ERROR in {where}: {ex.GetType().FullName}: {ex.Message}");
        Log(ex.ToString());
    }

    private void RotateLogIfNeeded()
    {
        try
        {
            if (!File.Exists(_logPath))
                return;
            if (new FileInfo(_logPath).Length < 1_048_576)
                return;
            var text = File.ReadAllText(_logPath, Encoding.UTF8);
            File.WriteAllText(
                _logPath,
                "… лог сокращён автоматически …"
                    + Environment.NewLine
                    + TrimFromStart(text, 400_000),
                Encoding.UTF8
            );
        }
        catch { }
    }

    private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

    private static string Trim(string s, int max) =>
        s.Length <= max ? s : s.Substring(0, Math.Max(0, max - 1)) + "…";

    private static string TrimFromStart(string s, int max) =>
        s.Length <= max
            ? s
            : "… обрезано начало …" + Environment.NewLine + s.Substring(s.Length - max);
}
