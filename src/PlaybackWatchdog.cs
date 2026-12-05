using System;
using System.Globalization;
using System.Threading.Tasks;

namespace LofiFireplaceTray;

/// <summary>
/// Единый цикл опроса позиции mpv и сторожа зависаний:
/// - когда панель закрыта (фон), опрос идёт раз в 5 сек;
/// - когда панель открыта, опрос идёт раз в 1 сек и питает и прогресс-бар, и сторож;
/// - на паузе опрос продолжается только ради синхронизации pause с mpv (внешние кнопки
///   и медиа-клавиши ставят паузу сами), данные на паузе сторожу не передаются.
/// </summary>
internal sealed partial class TrayAppContext
{
    private System.Windows.Forms.Timer? _progressTimer;
    private bool _pollInFlight;
    private bool _flyoutNeedsProgress;

    private double _trackPosition;
    private double _trackDuration;
    private bool _hasPosition;

    private double _wdLastPos = -1;
    private DateTime _wdLastCheckUtc = DateTime.MinValue;
    private int _wdFrozenTicks;
    private string? _wdTrackUrl;
    private int _wdRestarts;
    private bool _wdRestarting;
    private const int WdMaxRestartsPerTrack = 2;

    public double CurrentPositionSeconds => _trackPosition;
    public double CurrentDurationSeconds => _trackDuration;
    public bool HasValidPosition => _hasPosition;
    public event Action? ProgressChanged;

    internal void SetFlyoutProgressActive(bool active)
    {
        _flyoutNeedsProgress = active;
        if (active && _engine is { IsActive: true })
        {
            // Мгновенный разовый опрос при открытии панели (в т.ч. если трек на паузе).
            _ = PollProgressOnceAsync(feedWatchdog: !_isPaused);
        }
        StartOrUpdateProgressTimer();
    }

    private void ResetProgressState()
    {
        _trackPosition = 0;
        _trackDuration = 0;
        _hasPosition = false;
        NotifyProgressChanged();
    }

    private void ResetWatchdogCounters()
    {
        _wdLastPos = -1;
        _wdFrozenTicks = 0;
        _wdLastCheckUtc = DateTime.UtcNow;
    }

    private void ResetWatchdog()
    {
        if (!string.Equals(_wdTrackUrl, _currentUrl, StringComparison.OrdinalIgnoreCase))
        {
            _wdTrackUrl = _currentUrl;
            _wdRestarts = 0;
        }
        ResetWatchdogCounters();
        _wdRestarting = false;
        StartOrUpdateProgressTimer();
    }

    private void StartOrUpdateProgressTimer()
    {
        RunOnUi(() =>
        {
            if (_shuttingDown)
                return;

            // На паузе опрос не останавливаем: mpv меняет pause сам (SMTC, кнопки
            // наушников), и без медленного опроса приложение не заметит ни внешнюю
            // паузу, ни внешнее продолжение. Сторожу данные на паузе не передаются.
            bool shouldRun = _engine is { IsActive: true };
            if (!shouldRun)
            {
                _progressTimer?.Stop();
                return;
            }

            int interval = _flyoutNeedsProgress ? 1000 : 5000;
            if (_progressTimer == null)
            {
                _progressTimer = new System.Windows.Forms.Timer { Interval = interval };
                _progressTimer.Tick += (_, _) => _ = PollProgressOnceAsync(feedWatchdog: true);
            }
            else if (_progressTimer.Interval != interval)
            {
                _progressTimer.Interval = interval;
            }

            if (!_progressTimer.Enabled)
                _progressTimer.Start();
        });
    }

    private void StopProgressTimer()
    {
        RunOnUi(() => _progressTimer?.Stop());
    }

    private void NotifyProgressChanged()
    {
        try
        {
            ProgressChanged?.Invoke();
        }
        catch { }
    }

    private async Task PollProgressOnceAsync(bool feedWatchdog)
    {
        var engine = _engine;
        if (engine == null || _shuttingDown || _wdRestarting || _pollInFlight)
            return;
        if (!engine.IsActive)
            return;

        _pollInFlight = true;
        try
        {
            var progress = await engine.GetProgressAsync();
            if (progress == null || engine != _engine || _shuttingDown)
                return;

            _trackPosition = progress.Value.Position;
            if (progress.Value.Duration.HasValue && progress.Value.Duration.Value > 0)
                _trackDuration = progress.Value.Duration.Value;
            _hasPosition = true;

            // Внешняя пауза/продолжение (наушники, медиа-клавиши через SMTC) —
            // подхватываем состояние mpv до того, как сторож решит, что поток завис.
            SyncMpvPauseState(progress.Value.Paused);

            if (_flyoutNeedsProgress)
                NotifyProgressChanged();

            if (!feedWatchdog || _isPaused)
                return;

            // Первые 25 секунд после старта даём yt-dlp и mpv буферизоваться без срабатывания сторожа.
            var now = DateTime.UtcNow;
            if ((now - _trackStartUtc).TotalSeconds < 25)
            {
                _wdLastPos = -1;
                return;
            }

            // Проверяем продвижение позиции не чаще раза в ~4.5 сек (идентично 5-секундному циклу).
            if (_wdLastCheckUtc != DateTime.MinValue && (now - _wdLastCheckUtc).TotalSeconds < 4.5)
                return;
            _wdLastCheckUtc = now;

            double pos = progress.Value.Position;
            if (_wdLastPos >= 0 && pos - _wdLastPos < 0.7)
            {
                _wdFrozenTicks++;
                if (_wdFrozenTicks >= 4) // ~20 секунд без движения позиции
                {
                    await WatchdogRestartAsync(pos);
                    return;
                }
            }
            else
            {
                _wdFrozenTicks = 0;
            }
            _wdLastPos = pos;
        }
        catch { }
        finally
        {
            _pollInFlight = false;
        }
    }

    private async Task WatchdogRestartAsync(double stuckAt)
    {
        _wdFrozenTicks = 0;
        // Занятый _playGate означает активное пользовательское переключение — попытку не тратим.
        if (_currentUrl == null || !_playGate.Wait(0))
            return;
        try
        {
            if (_wdRestarts >= WdMaxRestartsPerTrack)
            {
                Log(
                    "Сторож: поток уже "
                        + _wdRestarts
                        + " раз перезапускался и снова повис — остановка. "
                        + "Попробуйте: ПКМ → Настройки → «Обновить yt-dlp / mpv»."
                );
                StopPlaybackInternal();
                SetNowPlaying("—");
                SetStatus("ошибка — звук не идёт");
                return;
            }

            _wdRestarts++;
            _wdRestarting = true;
            Log(
                "Сторож: позиция замерла на "
                    + stuckAt.ToString("0.#", CultureInfo.InvariantCulture)
                    + "с — перезапускаю трек (попытка "
                    + _wdRestarts
                    + "/"
                    + WdMaxRestartsPerTrack
                    + ")…"
            );

            var pick = new VideoResult(_nowPlayingTitle, _currentUrl);
            await PlayTrackAsync(pick, startAtSeconds: Math.Max(0, stuckAt - 1));
        }
        catch (Exception ex)
        {
            LogException("WatchdogRestart", ex);
        }
        finally
        {
            _playGate.Release();
            _wdRestarting = false;
            _wdLastPos = -1;
        }
    }
}
