using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Управление ручной очередью (по порядку и случайно) и воспроизведением по ссылке YouTube.</summary>
internal sealed partial class TrayAppContext
{
    private ToolStripMenuItem BuildQueueMenu()
    {
        var menu = new ToolStripMenuItem("📃 Очередь / ссылки");

        var playLink = new ToolStripMenuItem("🔗 Включить по ссылке…");
        playLink.Click += async (_, _) => await PlayUrlFromLinkFlowAsync();

        var addLink = new ToolStripMenuItem("➕ Добавить ссылку в очередь…");
        addLink.Click += async (_, _) => await AddUrlToQueueFlowAsync();

        var open = new ToolStripMenuItem("📃 Открыть очередь…");
        open.Click += (_, _) => ShowQueuePane();

        var queueSeq = new ToolStripMenuItem("📃 Режим: очередь (по порядку)") { Tag = "queue" };
        queueSeq.Click += (_, _) => SetPlaybackMode("queue");
        var queueRand = new ToolStripMenuItem("🔀 Режим: очередь (случайно)")
        {
            Tag = "queue_random",
        };
        queueRand.Click += (_, _) => SetPlaybackMode("queue_random");
        _modeMenuItems.Add(queueSeq);
        _modeMenuItems.Add(queueRand);

        var clear = new ToolStripMenuItem("🧹 Очистить очередь…");
        clear.Click += (_, _) =>
        {
            if (
                _cfg.Queue.Count > 0
                && MessageBox.Show(
                    _menuForm,
                    "Удалить все треки из очереди?",
                    "Очередь",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2
                ) == DialogResult.Yes
            )
                QueueClearAll();
        };

        menu.DropDownItems.Add(playLink);
        menu.DropDownItems.Add(addLink);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(open);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(queueSeq);
        menu.DropDownItems.Add(queueRand);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(clear);
        menu.DropDownOpening += (_, _) =>
        {
            open.Text = "📃 Открыть очередь (" + _cfg.Queue.Count + ")…";
            clear.Enabled = _cfg.Queue.Count > 0;
            RefreshModeCheckmarks();
        };
        return menu;
    }

    public IReadOnlyList<FavoriteTrack> QueueItems => _cfg.Queue;

    /// <summary>Индекс трека очереди, который играет прямо сейчас (−1 — не из очереди).</summary>
    public int QueueCurrentPlayingIndex
    {
        get
        {
            if (_cfg.PlaybackMode != "queue" && _cfg.PlaybackMode != "queue_random")
                return -1;
            if (_currentQueueTrack != null)
            {
                int tracked = _cfg.Queue.IndexOf(_currentQueueTrack);
                if (
                    tracked >= 0
                    && string.Equals(
                        _cfg.Queue[tracked].Url,
                        _currentUrl,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                    return tracked;
            }
            int idx = _queueSeqIndex - 1;
            if (idx < 0 || idx >= _cfg.Queue.Count)
                return -1;
            if (
                !string.Equals(_cfg.Queue[idx].Url, _currentUrl, StringComparison.OrdinalIgnoreCase)
            )
                return -1;
            return idx;
        }
    }

    public void ShowQueuePane()
    {
        RunOnUi(() =>
        {
            if (_menuForm == null || _menuForm.IsDisposed)
                ToggleFlyout();
            _menuForm?.OpenQueue();
        });
    }

    private void NotifyLibraryChanged() => RunOnUi(() => LibraryChanged?.Invoke());

    public async Task PlayExplicitPickAsync(VideoResult pick, FavoriteTrack? queueTrack = null)
    {
        if (_shuttingDown || !_playGate.Wait(0))
            return;
        try
        {
            TrimHistoryTail();
            _history.Add(pick);
            _historyIndex = _history.Count - 1;
            await PlayTrackAsync(pick, queueTrack: queueTrack);
        }
        catch (Exception ex)
        {
            LogException("PlayExplicitPickAsync", ex);
            SetStatus("ошибка");
            ShowBalloon("Ошибка воспроизведения", ex.Message, ToolTipIcon.Warning);
        }
        finally
        {
            _playGate.Release();
        }
    }

    /// <summary>Включить трек по ссылке сразу; если ссылка на плейлист — загрузить его в очередь.</summary>
    public async Task PlayUrlFromLinkFlowAsync()
    {
        if (!_toolsReady)
        {
            ShowBalloon(
                "Lofi Fireplace",
                "Сначала скачайте компоненты — ЛКМ по значку → «Скачать компоненты».",
                ToolTipIcon.Info
            );
            return;
        }
        var url = "";
        if (
            InputBox.Show(
                "Играть по ссылке",
                "Вставьте ссылку на видео YouTube.\n"
                    + "Если это плейлист — очередь заменится его треками и заиграет по списку.",
                ref url,
                _menuForm
            ) != DialogResult.OK
        )
            return;
        url = (url ?? "").Trim();
        if (url.Length == 0)
            return;
        if (!MediaLinks.Valid(url))
        {
            MessageBox.Show(
                _menuForm,
                "Нужна ссылка YouTube (например, https://youtube.com/watch?v=…).",
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        try
        {
            SetStatus("читаю ссылку…");
            var tracks = await LoadPlaylistTracksAsync(url);
            if (tracks.Count == 0)
                throw new InvalidOperationException("По ссылке ничего не нашлось — проверьте URL.");

            if (tracks.Count == 1)
            {
                await PlayExplicitPickAsync(tracks[0]);
            }
            else
            {
                _cfg.Queue.Clear();
                foreach (var t in tracks)
                    _cfg.Queue.Add(new FavoriteTrack { Title = t.Title, Url = t.Url });
                _queueRound.Reset();
                SaveSettings();
                NotifyLibraryChanged();
                SetPlaybackMode("queue");
                _queueSeqIndex = 0;
                ShowBalloon(
                    "Lofi Fireplace",
                    "Плейлист: " + tracks.Count + " треков — играю очередь по списку.",
                    ToolTipIcon.Info
                );
                await QueuePlayAtAsync(0);
            }
        }
        catch (Exception ex)
        {
            LogException("PlayUrlFromLinkFlowAsync", ex);
            SetStatus("ошибка");
            ShowBalloon("Не удалось открыть ссылку", ex.Message, ToolTipIcon.Warning);
        }
    }

    public async Task AddUrlToQueueFlowAsync()
    {
        if (!_toolsReady)
        {
            ShowBalloon(
                "Lofi Fireplace",
                "Сначала скачайте компоненты — ЛКМ по значку → «Скачать компоненты».",
                ToolTipIcon.Info
            );
            return;
        }
        var url = "";
        if (
            InputBox.Show(
                "Добавить в очередь",
                "Вставьте ссылку на видео или плейлист YouTube — всё найденное добавится в конец очереди.",
                ref url,
                _menuForm
            ) != DialogResult.OK
        )
            return;
        url = (url ?? "").Trim();
        if (url.Length == 0)
            return;
        if (!MediaLinks.Valid(url))
        {
            MessageBox.Show(
                _menuForm,
                "Нужна ссылка YouTube (например, https://youtube.com/watch?v=…).",
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        try
        {
            var tracks = await LoadPlaylistTracksAsync(url);
            if (tracks.Count == 0)
                throw new InvalidOperationException("По ссылке ничего не нашлось — проверьте URL.");
            foreach (var t in tracks)
                _cfg.Queue.Add(new FavoriteTrack { Title = t.Title, Url = t.Url });
            SaveSettings();
            NotifyLibraryChanged();
            ShowBalloon(
                "Очередь",
                "Добавлено треков: " + tracks.Count + ". Всего в очереди: " + _cfg.Queue.Count + ".",
                ToolTipIcon.Info
            );
        }
        catch (Exception ex)
        {
            LogException("AddUrlToQueueFlowAsync", ex);
            ShowBalloon("Не удалось добавить ссылку", ex.Message, ToolTipIcon.Warning);
        }
    }

    public async Task PlayQueueModeAsync()
    {
        if (_cfg.Queue.Count == 0)
        {
            ShowBalloon(
                "Очередь",
                "Очередь пока пуста. Добавьте треки: ЛКМ → «Очередь…» → «+ Ссылка».",
                ToolTipIcon.Info
            );
            ShowQueuePane();
            return;
        }

        if (_cfg.PlaybackMode == "queue_random")
        {
            if (!_queueRound.HasUnplayed(_cfg.Queue))
                _queueRound.Reset();
            await PlayRandomAsync();
            return;
        }

        SetPlaybackMode("queue");
        if (_queueSeqIndex < 0 || _queueSeqIndex >= _cfg.Queue.Count)
            _queueSeqIndex = 0;
        Log("Режим «Очередь»: запуск с позиции " + (_queueSeqIndex + 1) + "/" + _cfg.Queue.Count + ".");
        await QueuePlayAtAsync(_queueSeqIndex);
    }

    public async Task QueuePlayAtAsync(int i)
    {
        if (
            !_toolsReady
            || _shuttingDown
            || _playGate.CurrentCount == 0
            || i < 0
            || i >= _cfg.Queue.Count
        )
            return;
        if (_cfg.PlaybackMode != "queue" && _cfg.PlaybackMode != "queue_random")
            SetPlaybackMode("queue");
        var q = _cfg.Queue[i];
        _queueSeqIndex = i + 1;
        _queueRound.MarkPlayed(q);
        await PlayExplicitPickAsync(new VideoResult(q.Title, q.Url), queueTrack: q);
    }

    public void QueueRemoveAt(int i)
    {
        var q = _cfg.Queue;
        if (i < 0 || i >= q.Count)
            return;
        if (ReferenceEquals(q[i], _currentQueueTrack))
            _currentQueueTrack = null;
        q.RemoveAt(i);
        if (i < _queueSeqIndex)
            _queueSeqIndex--;
        if (_queueSeqIndex < 0)
            _queueSeqIndex = 0;
        SaveSettings();
        NotifyLibraryChanged();
    }

    public void QueueClearAll()
    {
        _cfg.Queue.Clear();
        _queueSeqIndex = 0;
        _currentQueueTrack = null;
        _queueRound.Reset();
        SaveSettings();
        NotifyLibraryChanged();
        Log("Очередь очищена.");
    }
}
