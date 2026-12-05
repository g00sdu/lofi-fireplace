using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Выбор трека, кэш поисковой выдачи, навигация, перемотка и жизненный цикл MpvEngine.</summary>
internal sealed partial class TrayAppContext
{
    // Кэш результатов поиска для текущей темы: избавляет от запуска yt-dlp на каждый трек.
    private readonly List<VideoResult> _searchPool = new List<VideoResult>();
    private string _searchPoolKey = "";
    private int _searchBatchRemaining;
    private const int TracksPerSearchBatch = 5;

    internal void InvalidateSearchPool()
    {
        _searchPool.Clear();
        _searchPoolKey = "";
        _searchBatchRemaining = 0;
    }

    public async Task PlayRandomAsync()
    {
        if (_shuttingDown || !_playGate.Wait(0))
            return;
        try
        {
            if (!_toolsReady)
            {
                if (!_download.Active)
                    ShowBalloon(
                        "Lofi Fireplace",
                        "Сначала скачайте компоненты — ЛКМ по значку → «Скачать компоненты».",
                        ToolTipIcon.Info
                    );
                return;
            }
            await PlayNewTrackAsync();
        }
        catch (Exception ex)
        {
            LogException("PlayRandomAsync", ex);
            SetStatus("ошибка");
            ShowBalloon("Ошибка воспроизведения", ex.Message, ToolTipIcon.Warning);
        }
        finally
        {
            _playGate.Release();
        }
    }

    /// <summary>Выбирает следующий трек по активному режиму без запуска mpv.</summary>
    private async Task<(VideoResult? Pick, FavoriteTrack? QueueTrack)> SelectNextPickAsync()
    {
        bool hasPlaylistOverride =
            _activePlaylistOverride != null || _activeLocalPlaylistOverride != null;
        var hint = PlaybackAvailability.Hint(_cfg, _queueSeqIndex, hasPlaylistOverride);
        if (hint != null)
            return (NoNextTrack(hint), null);

        switch (_cfg.PlaybackMode)
        {
            case "queue":
            {
                if (_queueSeqIndex < 0 || _queueSeqIndex >= _cfg.Queue.Count)
                    _queueSeqIndex = 0;
                var q = _cfg.Queue[_queueSeqIndex++];
                _queueRound.MarkPlayed(q);
                return (new VideoResult(q.Title, q.Url), q);
            }
            case "queue_random":
            {
                var q = _queueRound.Take(
                    _cfg.Queue,
                    shuffle: true,
                    repeat: _cfg.RepeatQueue,
                    _random,
                    avoid: _currentQueueTrack
                );
                if (q == null)
                    return (NoNextTrack("очередь закончилась"), null);
                int idx = _cfg.Queue.IndexOf(q);
                if (idx >= 0)
                    _queueSeqIndex = idx + 1;
                return (new VideoResult(q.Title, q.Url), q);
            }
            case "search_random":
            {
                return (await PickFromSearchThemeAsync(), null);
            }
            case "playlist_random":
            case "playlist_sequential":
            {
                await EnsurePlaylistCacheAsync();
                if (_cfg.PlaybackMode == "playlist_random")
                    return (_playlistCache[_random.Next(_playlistCache.Count)], null);
                if (_playlistSeqIndex >= _playlistCache.Count || _playlistSeqIndex < 0)
                    _playlistSeqIndex = 0;
                return (_playlistCache[_playlistSeqIndex++], null);
            }
            default: // favorites_*
            {
                var f = _favoriteRound.Take(
                    _cfg.FavoriteTracks,
                    _cfg.PlaybackMode == "favorites_random",
                    _cfg.RepeatFavorites,
                    _random
                );
                if (f == null)
                    return (NoNextTrack("избранное закончилось"), null);
                return (new VideoResult(f.Title, f.Url), null);
            }
        }
    }

    /// <summary>
    /// Берёт трек из кэша активной темы поиска или подгружает новую порцию через yt-dlp.
    /// После TracksPerSearchBatch треков обновляет запрос, чтобы чередовать все запросы темы.
    /// </summary>
    private async Task<VideoResult> PickFromSearchThemeAsync()
    {
        var theme = SearchThemeStore.GetActive(_cfg);
        string poolKey = theme.Id + "|" + theme.Queries;

        if (_searchPoolKey != poolKey || _searchPool.Count == 0 || _searchBatchRemaining <= 0)
        {
            var queries = SearchThemeStore.GetActiveQueries(_cfg);
            var query = queries[_random.Next(queries.Length)];
            Log($"Поиск YouTube [{theme.Name}]: {query}");
            SetStatus("ищу видео...");

            var results = await SearchYouTubeAsync(query, 25);
            if (results.Count == 0)
                throw new InvalidOperationException(
                    "YouTube ничего не вернул по запросу: " + query
                );

            _searchPool.Clear();
            _searchPool.AddRange(results);
            _searchPoolKey = poolKey;
            _searchBatchRemaining = Math.Min(TracksPerSearchBatch, _searchPool.Count);
        }

        int idx = _random.Next(_searchPool.Count);
        var pick = _searchPool[idx];
        _searchPool.RemoveAt(idx);
        _searchBatchRemaining--;
        return pick;
    }

    private VideoResult? NoNextTrack(string hint)
    {
        if (!IsPlaying)
        {
            StopPlaybackInternal();
            SetNowPlaying("—");
        }
        SetStatus(hint);
        return null;
    }

    private async Task PlayNewTrackAsync()
    {
        var (pick, queueTrack) = await SelectNextPickAsync();
        if (pick == null)
            return;
        TrimHistoryTail();
        _history.Add(pick);
        _historyIndex = _history.Count - 1;
        await PlayTrackAsync(pick, queueTrack: queueTrack);
    }

    private void TrimHistoryTail()
    {
        if (_historyIndex >= 0 && _historyIndex < _history.Count - 1)
            _history.RemoveRange(_historyIndex + 1, _history.Count - (_historyIndex + 1));
        if (_history.Count > 200 && _historyIndex > 100)
        {
            _history.RemoveRange(0, 100);
            _historyIndex -= 100;
        }
    }

    public async Task PlayNextAsync(bool automatic = false)
    {
        if (_shuttingDown || !_playGate.Wait(0))
            return;
        try
        {
            if (!automatic)
                _consecutiveFails = 0;

            if (_cfg.PlaybackMode == "queue")
            {
                // Последовательная очередь: всегда идём к следующему треку по списку очереди.
                if (_currentQueueTrack != null)
                {
                    int cur = _cfg.Queue.IndexOf(_currentQueueTrack);
                    if (cur >= 0)
                        _queueSeqIndex = cur + 1;
                }
                await PlayNewTrackAsync();
                return;
            }

            if (_cfg.PlaybackMode == "queue_random")
            {
                // Случайная очередь: каждый переход берёт новый случайный трек из списка очереди.
                await PlayNewTrackAsync();
                return;
            }

            if (_historyIndex >= 0 && _historyIndex < _history.Count - 1)
            {
                _historyIndex++;
                await PlayTrackAsync(_history[_historyIndex]);
            }
            else
            {
                await PlayNewTrackAsync();
            }
        }
        catch (Exception ex)
        {
            LogException("PlayNextAsync", ex);
            SetStatus("ошибка");
            ShowBalloon("Ошибка", ex.Message, ToolTipIcon.Warning);
        }
        finally
        {
            _playGate.Release();
        }
    }

    public async Task PlayPreviousAsync()
    {
        if (_shuttingDown || !_playGate.Wait(0))
            return;
        try
        {
            _consecutiveFails = 0;

            if (_cfg.PlaybackMode == "queue")
            {
                // Последовательная очередь: кнопка «Назад» играет предыдущий трек именно из очереди.
                if (_cfg.Queue.Count == 0)
                {
                    NoNextTrack("очередь пуста — добавьте ссылку");
                    return;
                }

                int cur = _currentQueueTrack != null ? _cfg.Queue.IndexOf(_currentQueueTrack) : -1;
                int prev;
                if (cur > 0)
                {
                    prev = cur - 1;
                }
                else if (cur == 0)
                {
                    if (_cfg.RepeatQueue)
                        prev = _cfg.Queue.Count - 1;
                    else
                    {
                        SetStatus("это первый трек очереди");
                        return;
                    }
                }
                else
                {
                    prev = Clamp(_queueSeqIndex - 1, 0, _cfg.Queue.Count - 1);
                }

                var track = _cfg.Queue[prev];
                _queueSeqIndex = prev + 1;
                var pick = new VideoResult(track.Title, track.Url);
                TrimHistoryTail();
                _history.Add(pick);
                _historyIndex = _history.Count - 1;
                await PlayTrackAsync(pick, queueTrack: track);
                return;
            }

            if (_cfg.PlaybackMode == "queue_random")
            {
                // Случайная очередь: включает другой случайный трек из списка очереди.
                await PlayNewTrackAsync();
                return;
            }

            if (_historyIndex > 0)
            {
                _historyIndex--;
                await PlayTrackAsync(_history[_historyIndex]);
            }
            else
            {
                ShowBalloon(
                    "История пуста",
                    "Предыдущих треков в этой сессии не было.",
                    ToolTipIcon.Info
                );
            }
        }
        catch (Exception ex)
        {
            LogException("PlayPreviousAsync", ex);
            SetStatus("ошибка");
            ShowBalloon("Ошибка", ex.Message, ToolTipIcon.Warning);
        }
        finally
        {
            _playGate.Release();
        }
    }

    private async Task PlayTrackAsync(
        VideoResult pick,
        double? startAtSeconds = null,
        FavoriteTrack? queueTrack = null
    )
    {
        if (_shuttingDown || !_toolsReady)
            return;
        if (!MediaLinks.Valid(pick.Url))
            throw new IOException("Некорректная ссылка YouTube.");
        try
        {
            StopPlaybackInternal();

            _currentUrl = pick.Url;
            _currentQueueTrack = queueTrack;
            SetNowPlaying(pick.Title);
            SetStatus("подключаюсь...");

            var engine = _engine = new MpvEngine(this);
            engine.NaturalEnded += failed =>
                RunOnUi(() =>
                {
                    if (engine == _engine)
                        OnNaturalEnd(failed);
                });
            _trackStartUtc = DateTime.UtcNow;

            await _engine.PlayAsync(
                pick.Url,
                _cfg.Volume,
                _cfg.LoopVideo,
                _cfg.AudioQuality == "low"
            );
            if (startAtSeconds.HasValue && startAtSeconds.Value > 0.5)
            {
                await Task.Delay(900); // Даём mpv поднять IPC-канал перед перемоткой.
                if (_shuttingDown || engine != _engine)
                    return;
                await engine.SeekAbsoluteAsync(startAtSeconds.Value);
            }

            UpdatePlayTransport();
            SetStatus("играет");
            ResetWatchdog();
            NotifyLibraryChanged();
            ShowBalloon("Lofi Fireplace", "Играет: " + Trim(pick.Title, 90), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            LogException("PlayTrackAsync", ex);
            StopPlaybackInternal();
            SetNowPlaying("—");
            SetStatus("ошибка");
            throw;
        }
    }

    private void OnNaturalEnd(bool failed)
    {
        if (_shuttingDown)
            return;
        StopProgressTimer();
        _isPaused = false;
        _lastPauseCommandUtc = DateTime.MinValue;
        ResetProgressState();
        UpdatePlayTransport();

        if (failed)
            _consecutiveFails++;
        else
            _consecutiveFails = 0;

        if (_consecutiveFails >= MaxConsecutiveFails)
        {
            Log("Антишторм: " + _consecutiveFails + " ошибок mpv — стоп автопереключение.");
            _consecutiveFails = 0;
            StopPlaybackInternal();
            SetNowPlaying("—");
            SetStatus("ошибка — проверьте интернет");
            ShowBalloon(
                "Lofi Fireplace",
                "Несколько треков подряд не запустились. Проверьте интернет или обновите yt-dlp (Настройки → «Обновить yt-dlp / mpv»).",
                ToolTipIcon.Warning
            );
            return;
        }

        var ended = _engine;
        RunOnUi(async () =>
        {
            await Task.Delay(1000);
            if (_shuttingDown || ended != _engine)
                return;

            bool queueExhausted =
                (
                    _cfg.PlaybackMode == "queue"
                    && (!_cfg.RepeatQueue || _cfg.Queue.Count == 0)
                    && (_queueSeqIndex < 0 || _queueSeqIndex >= _cfg.Queue.Count)
                )
                || (
                    _cfg.PlaybackMode == "queue_random"
                    && (!_cfg.RepeatQueue || _cfg.Queue.Count == 0)
                    && !_queueRound.HasUnplayed(_cfg.Queue)
                );

            if (queueExhausted)
            {
                if (_cfg.Queue.Count > 0)
                    Log("Очередь доиграла до конца — мягкая остановка.");
                StopPlaybackInternal();
                SetNowPlaying("—");
                SetStatus("остановлено — очередь закончилась");
                NotifyLibraryChanged();
                return;
            }
            await PlayNextAsync(automatic: true);
        });
    }

    public void OpenCurrentUrlInBrowser()
    {
        if (!MediaLinks.Valid(_currentUrl))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(_currentUrl!) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                _menuForm,
                "Не удалось открыть браузер: " + ex.Message,
                "Ошибка",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    public Task TogglePauseAsync()
    {
        var engine = _engine;
        if (engine == null || !engine.IsActive)
        {
            if (
                _cfg.PlaybackMode == "favorites_random"
                || _cfg.PlaybackMode == "favorites_sequential"
            )
                _favoriteRound.Reset();
            else if (_cfg.PlaybackMode == "queue_random")
                _queueRound.Reset();
            return _toolsReady ? PlayRandomAsync() : Task.CompletedTask;
        }

        _isPaused = !_isPaused;
        _lastPauseCommandUtc = DateTime.UtcNow;
        // Таймер на паузе не останавливаем: он медленно сверяет pause с mpv,
        // чтобы подхватить внешнее продолжение (кнопки наушников, медиа-клавиши).
        ResetWatchdogCounters();
        StartOrUpdateProgressTimer();
        engine.SetPaused(_isPaused);
        UpdatePlayTransport();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Подхватывает паузу, поставленную вне приложения (кнопки наушников, медиа-клавиши,
    /// окно плеера): mpv меняет pause сам через SMTC, и без синхронизации кнопка не
    /// переключается, а сторож зависаний перезапускает «зависший» трек примерно через 20 секунд.
    /// </summary>
    private void SyncMpvPauseState(bool? mpvPaused)
    {
        if (_shuttingDown)
            return;
        bool? next = PauseSync.NextPauseState(
            mpvPaused,
            _isPaused,
            _lastPauseCommandUtc,
            DateTime.UtcNow
        );
        if (!next.HasValue)
            return;

        _isPaused = next.Value;
        ResetWatchdogCounters();
        StartOrUpdateProgressTimer();
        UpdatePlayTransport();
        Log(
            _isPaused
                ? "Пауза от внешнего устройства (наушники/медиа-клавиши) — принята."
                : "Продолжение от внешнего устройства (наушники/медиа-клавиши) — принято."
        );
    }

    /// <summary>Перемотка на относительное смещение (например, -10 или +10 секунд).</summary>
    public async Task SeekRelativeAsync(double deltaSeconds)
    {
        var engine = _engine;
        if (_shuttingDown || engine == null || !engine.IsActive)
            return;

        double target = TimeFormat.ClampSeek(_trackPosition + deltaSeconds, _trackDuration);
        _trackPosition = target;
        _hasPosition = true;
        ResetWatchdogCounters();
        NotifyProgressChanged();

        if (_trackDuration > 0)
            await engine.SeekAbsoluteAsync(target);
        else
            await engine.SeekRelativeAsync(deltaSeconds);
    }

    /// <summary>Перемотка на точную позицию в секундах (с прогресс-бара).</summary>
    public async Task SeekAbsoluteAsync(double targetSeconds)
    {
        var engine = _engine;
        if (_shuttingDown || engine == null || !engine.IsActive)
            return;

        double clamped = TimeFormat.ClampSeek(targetSeconds, _trackDuration);
        _trackPosition = clamped;
        _hasPosition = true;
        ResetWatchdogCounters();
        NotifyProgressChanged();

        await engine.SeekAbsoluteAsync(clamped);
    }

    private void UpdatePlayTransport()
    {
        RunOnUi(() =>
        {
            bool running = _engine is { IsActive: true };
            _playPauseItem.Enabled = _toolsReady;
            _playPauseItem.Text =
                !running ? "▶ Играть"
                : _isPaused ? "▶ Продолжить"
                : "⏸ Пауза";
            _openInBrowserItem.Enabled = !string.IsNullOrWhiteSpace(_currentUrl);
        });
        NotifyStateChanged();
    }

    private void StopPlaybackInternal()
    {
        StopProgressTimer();
        var engine = _engine;
        _engine = null;
        try
        {
            engine?.Dispose();
        }
        catch { }
        _isPaused = false;
        _lastPauseCommandUtc = DateTime.MinValue;
        _currentUrl = null;
        _currentQueueTrack = null;
        ResetProgressState();
        UpdatePlayTransport();
        NotifyLibraryChanged();
    }
}
