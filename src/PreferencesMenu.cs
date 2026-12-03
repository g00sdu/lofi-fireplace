using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Настройки из ПКМ-меню трея и общие команды для окна настроек ЛКМ.</summary>
internal sealed partial class TrayAppContext
{
    private ToolStripMenuItem BuildSettingsMenu()
    {
        var settings = new ToolStripMenuItem("⚙️ Настройки");

        _notifyToggleItem = new ToolStripMenuItem("🔔 Уведомления Windows")
        {
            CheckOnClick = true,
            Checked = _cfg.EnableNotifications,
        };
        _notifyToggleItem.Click += (_, _) => SetEnableNotifications(_notifyToggleItem.Checked);

        _loggingToggleItem = new ToolStripMenuItem("📝 Вести лог-файл")
        {
            CheckOnClick = true,
            Checked = _cfg.EnableLogging,
        };
        _loggingToggleItem.Click += (_, _) => SetEnableLogging(_loggingToggleItem.Checked);

        _clearLogExitToggleItem = new ToolStripMenuItem("🧹 Очищать лог при выходе")
        {
            CheckOnClick = true,
            Checked = _cfg.ClearLogOnExit,
        };
        _clearLogExitToggleItem.Click += (_, _) => SetClearLogOnExit(_clearLogExitToggleItem.Checked);

        var qualityMenu = new ToolStripMenuItem("🎵 Качество звука");
        var qualityBestItem = new ToolStripMenuItem("Наилучшее (bestaudio)")
        {
            Checked = _cfg.AudioQuality == "best",
        };
        qualityBestItem.Click += (_, _) => SetAudioQuality("best");
        var qualityLowItem = new ToolStripMenuItem("Экономия трафика (worstaudio)")
        {
            Checked = _cfg.AudioQuality == "low",
        };
        qualityLowItem.Click += (_, _) => SetAudioQuality("low");
        qualityMenu.DropDownItems.Add(qualityBestItem);
        qualityMenu.DropDownItems.Add(qualityLowItem);
        qualityMenu.DropDownOpening += (_, _) =>
        {
            qualityBestItem.Checked = _cfg.AudioQuality == "best";
            qualityLowItem.Checked = _cfg.AudioQuality == "low";
        };

        var themesMenu = new ToolStripMenuItem("🎯 Темы поиска");
        themesMenu.DropDownOpening += (_, _) => PopulateSearchThemesSubmenu(themesMenu);

        var exportBackup = new ToolStripMenuItem("💾 Экспорт избранного и тем…");
        exportBackup.Click += (_, _) =>
        {
            try
            {
                if (ExportBackupWithDialog())
                    ShowBalloon(
                        "Экспорт завершён",
                        "Избранное, плейлисты и кастомные темы сохранены в JSON.",
                        ToolTipIcon.Info
                    );
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка экспорта: " + ex.Message, "Lofi Fireplace");
            }
        };

        var importBackup = new ToolStripMenuItem("📂 Импорт избранного и тем…");
        importBackup.Click += (_, _) =>
        {
            try
            {
                var summary = ImportBackupWithDialog();
                if (summary != null)
                    MessageBox.Show(
                        summary,
                        "Импорт завершён",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка импорта: " + ex.Message, "Lofi Fireplace");
            }
        };

        var queueOpen = new ToolStripMenuItem("📃 Очередь треков…");
        queueOpen.Click += (_, _) => ShowQueuePane();
        var changeIcon = new ToolStripMenuItem("🎨 Сменить иконку (.ico)…");
        changeIcon.Click += (_, _) => ChangeIcon();
        var resetIcon = new ToolStripMenuItem("🔄 Сбросить иконку");
        resetIcon.Click += (_, _) => ResetIcon();
        var updateTools = new ToolStripMenuItem("🔄 Обновить yt-dlp / mpv");
        updateTools.Click += (_, _) => StartToolsDownload(autoPlayAfter: false);
        var reinstall = new ToolStripMenuItem("Полная переустановка…");
        reinstall.Click += async (_, _) => await StartFullReinstallAsync();
        var uninstall = new ToolStripMenuItem("🗑️ Удалить все данные программы…");
        uninstall.Click += (_, _) => UninstallAndSelfDestruct();

        settings.DropDownItems.Add(_notifyToggleItem);
        settings.DropDownItems.Add(_loggingToggleItem);
        settings.DropDownItems.Add(_clearLogExitToggleItem);
        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(qualityMenu);
        settings.DropDownItems.Add(themesMenu);
        settings.DropDownItems.Add(exportBackup);
        settings.DropDownItems.Add(importBackup);
        settings.DropDownItems.Add(queueOpen);
        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(changeIcon);
        settings.DropDownItems.Add(resetIcon);
        settings.DropDownItems.Add(updateTools);
        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(reinstall);
        settings.DropDownItems.Add(uninstall);
        return settings;
    }

    private void PopulateSearchThemesSubmenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        var active = ActiveSearchTheme;
        foreach (var theme in _cfg.SearchThemes)
        {
            var id = theme.Id;
            var item = new ToolStripMenuItem(Trim(theme.Name, 36))
            {
                Checked = string.Equals(id, active.Id, StringComparison.OrdinalIgnoreCase),
            };
            item.Click += (_, _) => SelectSearchTheme(id);
            parent.DropDownItems.Add(item);
        }
        parent.DropDownItems.Add(new ToolStripSeparator());
        parent.DropDownItems.Add(
            "✏️ Управлять темами поиска…",
            null,
            (_, _) => OpenSearchThemesDialog()
        );
    }

    private ToolStripMenuItem BuildDebugMenu()
    {
        var debug = new ToolStripMenuItem("🐞 Дебаг / ошибки");
        debug.DropDownItems.Add("📋 Скопировать лог в буфер", null, (_, _) => CopyLogToClipboard());
        debug.DropDownItems.Add(
            "🩺 Скопировать диагностику",
            null,
            (_, _) => CopyDiagnosticsToClipboard()
        );
        debug.DropDownItems.Add("📄 Открыть лог", null, (_, _) => OpenPath(_logPath));
        debug.DropDownItems.Add("📂 Открыть папку логов", null, (_, _) => OpenPath(_logDir));
        debug.DropDownItems.Add(new ToolStripSeparator());
        debug.DropDownItems.Add("🧹 Очистить лог сейчас", null, (_, _) => ClearLog());
        return debug;
    }

    public void SetPlaybackMode(string mode)
    {
        if (_cfg.PlaybackMode == mode)
        {
            NotifyStateChanged();
            return;
        }
        bool stayingInQueue =
            (_cfg.PlaybackMode == "queue" || _cfg.PlaybackMode == "queue_random")
            && (mode == "queue" || mode == "queue_random");
        bool stayingInPlaylist =
            _cfg.PlaybackMode.StartsWith("playlist") && mode.StartsWith("playlist");

        _cfg.PlaybackMode = mode;
        if (!stayingInPlaylist)
        {
            _activePlaylistOverride = null;
            _activeLocalPlaylistOverride = null;
            _playlistCache.Clear();
            _playlistSeqIndex = 0;
        }
        _favoriteRound.Reset();
        if (mode == "queue_random")
        {
            _queueRound.Reset();
            if (stayingInQueue && _currentQueueTrack != null)
                _queueRound.MarkPlayed(_currentQueueTrack);
        }

        SaveSettings();
        Log("Режим воспроизведения: " + mode);
        RefreshModeCheckmarks();
        NotifyLibraryChanged();
        NotifyStateChanged();
    }

    public string GetPlaybackModeFriendlyName(string mode) =>
        mode switch
        {
            "search_random" => "Поиск · " + Trim(ActiveSearchTheme.Name, 24),
            "playlist_random" => "Плейлисты (случайно)",
            "playlist_sequential" => "Плейлисты (по порядку)",
            "favorites_random" => "Избранное (случайно)",
            "favorites_sequential" => "Избранное (по порядку)",
            "queue" => "Очередь (по порядку)",
            "queue_random" => "Очередь (случайно)",
            _ => mode,
        };

    public void SetAudioQuality(string quality)
    {
        _cfg.AudioQuality = quality == "low" ? "low" : "best";
        SaveSettings();
        NotifyStateChanged();
    }

    public void SetLoopVideo(bool loop)
    {
        _cfg.LoopVideo = loop;
        _loopToggleItem.Checked = loop;
        SaveSettings();
        _engine?.SetLoop(loop);
        NotifyStateChanged();
    }

    public void SetEnableNotifications(bool notify)
    {
        _cfg.EnableNotifications = notify;
        _notifyToggleItem.Checked = notify;
        SaveSettings();
        NotifyStateChanged();
    }

    public void SetEnableLogging(bool enable)
    {
        _cfg.EnableLogging = enable;
        _loggingToggleItem.Checked = enable;
        SaveSettings();
        NotifyStateChanged();
    }

    public void SetClearLogOnExit(bool clear)
    {
        _cfg.ClearLogOnExit = clear;
        _clearLogExitToggleItem.Checked = clear;
        SaveSettings();
        NotifyStateChanged();
    }

    internal Task StartFullReinstallAsync() => InstallAsync(reset: true, autoPlay: false);

    internal void UninstallAndSelfDestruct()
    {
        if (_install != null)
        {
            MessageBox.Show("Сначала завершите или отмените установку.");
            return;
        }
        try
        {
            if (!File.Exists(Launcher.Source))
                throw new IOException("Запустите программу из комплекта запуска.");
            using var me = Process.GetCurrentProcess();
            Launcher.Start(Launcher.Source, "--remove " + me.Id);
            Exit();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message);
        }
    }

    public void CopyLogToClipboard(bool quiet = false)
    {
        try
        {
            var text = File.Exists(_logPath)
                ? File.ReadAllText(_logPath, Encoding.UTF8)
                : "Лог пока пуст.";
            RunOnUi(() => Clipboard.SetText(TrimFromStart(text, 60000)));
            if (!quiet)
                MessageBox.Show(
                    "Лог скопирован в буфер обмена.",
                    "Lofi Fireplace",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
        }
        catch (Exception ex)
        {
            if (!quiet)
                MessageBox.Show(
                    "Ошибка: " + ex.Message,
                    "Ошибка",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
        }
    }

    public void CopyDiagnosticsToClipboard(bool quiet = false)
    {
        try
        {
            var activeTheme = ActiveSearchTheme;
            var sb = new StringBuilder();
            sb.AppendLine("LofiFireplace diagnostics v" + AppDefaults.Version);
            sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("OS: " + Environment.OSVersion);
            sb.AppendLine("64-bit OS: " + Environment.Is64BitOperatingSystem);
            sb.AppendLine("Runtime: " + Environment.Version);
            sb.AppendLine("AppDir: " + _appDir);
            sb.AppendLine("yt-dlp exists: " + File.Exists(_ytDlpPath));
            sb.AppendLine("mpv exists: " + File.Exists(_mpvPath));
            sb.AppendLine("ToolsReady: " + _toolsReady + " | Download active: " + _download.Active);
            sb.AppendLine("Engine: mpv");
            sb.AppendLine("Volume: " + _cfg.Volume + " | Loop: " + _cfg.LoopVideo);
            sb.AppendLine("Mode: " + _cfg.PlaybackMode + " | Quality: " + _cfg.AudioQuality);
            sb.AppendLine(
                "Search themes: " + _cfg.SearchThemes.Count + " | Active: " + activeTheme.Name
            );
            sb.AppendLine(
                "Playlists: "
                    + _cfg.CustomPlaylists.Count
                    + " URL, "
                    + _cfg.LocalPlaylists.Count
                    + " local | Favorites: "
                    + _cfg.FavoriteTracks.Count
                    + " tracks, "
                    + _cfg.FavoritePlaylists.Count
                    + " playlists"
            );
            sb.AppendLine(
                "Queue: "
                    + _cfg.Queue.Count
                    + " tracks"
                    + (
                        _cfg.PlaybackMode == "queue" || _cfg.PlaybackMode == "queue_random"
                            ? " | next index " + _queueSeqIndex
                            : ""
                    )
            );
            sb.AppendLine("History: " + _historyIndex + "/" + _history.Count);
            sb.AppendLine("— LOG TAIL —");
            sb.Append(
                File.Exists(_logPath)
                    ? TrimFromStart(File.ReadAllText(_logPath, Encoding.UTF8), 50000)
                    : "Лог пуст."
            );
            RunOnUi(() => Clipboard.SetText(sb.ToString()));
            if (!quiet)
                MessageBox.Show(
                    "Диагностика скопирована в буфер обмена.",
                    "Lofi Fireplace",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
        }
        catch (Exception ex)
        {
            if (!quiet)
                MessageBox.Show(
                    "Ошибка: " + ex.Message,
                    "Ошибка",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
        }
    }

    public void ClearLog()
    {
        try
        {
            Directory.CreateDirectory(_logDir);
            File.WriteAllText(_logPath, "");
            Log("Лог очищен пользователем.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Ошибка: " + ex.Message,
                "Ошибка",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    public void OpenPath(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else
                MessageBox.Show(
                    "Путь не найден: " + path,
                    "Lofi Fireplace",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Ошибка открытия: " + ex.Message,
                "Ошибка",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    private void BuildVolumeMenu()
    {
        _volumeMenu.DropDownItems.Clear();
        _volumePresetItems.Clear();
        _volumeMenu.DropDownItems.Add(
            "🔉 Тише на 10%",
            null,
            async (_, _) => await ChangeVolumeAsync(_cfg.Volume - 10)
        );
        _volumeMenu.DropDownItems.Add(
            "🔊 Громче на 10%",
            null,
            async (_, _) => await ChangeVolumeAsync(_cfg.Volume + 10)
        );
        _volumeMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var v in new[] { 10, 25, 40, 60, 80, 100 })
        {
            var item = new ToolStripMenuItem(v + "%") { Tag = v };
            item.Click += async (_, _) => await ChangeVolumeAsync(v);
            _volumePresetItems.Add(item);
            _volumeMenu.DropDownItems.Add(item);
        }
    }

    private System.Windows.Forms.Timer? _saveVolumeTimer;

    public Task ChangeVolumeAsync(int value)
    {
        if (_shuttingDown)
            return Task.CompletedTask;
        _cfg.Volume = Clamp(value, 0, 100);
        if (_saveVolumeTimer == null)
        {
            _saveVolumeTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _saveVolumeTimer.Tick += (_, _) =>
            {
                _saveVolumeTimer.Stop();
                SaveSettings();
            };
        }
        _saveVolumeTimer.Stop();
        _saveVolumeTimer.Start();
        RunOnUi(() =>
        {
            _volumeMenu.Text = $"🔊 Громкость: {_cfg.Volume}%";
            foreach (var item in _volumePresetItems)
                item.Checked = item.Tag is int v && v == _cfg.Volume;
        });
        _engine?.SetVolume(_cfg.Volume);
        NotifyStateChanged();
        return Task.CompletedTask;
    }
}
