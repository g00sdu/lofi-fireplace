using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>
/// Владелец UI-потока, значка трея, настроек и аудиодвижка.
/// Всплывающая панель (FlyoutForm) создаётся по требованию; закрытие окна не останавливает музыку.
/// </summary>
internal sealed partial class TrayAppContext : ApplicationContext
{
    // --- Трей и ПКМ-меню ---
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _nowPlayingItem;
    private readonly ToolStripMenuItem _playPauseItem;
    private readonly ToolStripMenuItem _loopToggleItem;
    private readonly ToolStripMenuItem _openInBrowserItem;
    private readonly ToolStripMenuItem _volumeMenu;
    private readonly ToolStripMenuItem _miRandom;
    private readonly ToolStripMenuItem _miNext;
    private readonly ToolStripMenuItem _miPrev;
    private readonly ToolStripMenuItem _miGetTools;
    private readonly List<ToolStripMenuItem> _volumePresetItems = new List<ToolStripMenuItem>();
    private readonly List<ToolStripMenuItem> _modeMenuItems = new List<ToolStripMenuItem>();

    private ToolStripMenuItem _notifyToggleItem = null!;
    private ToolStripMenuItem _loggingToggleItem = null!;
    private ToolStripMenuItem _clearLogExitToggleItem = null!;
    private ToolStripMenuItem _favoriteToggleTrayItem = null!;

    // --- Пути профиля ---
    private readonly string _appDir;
    private readonly string _toolsDir;
    private readonly string _ytDlpPath;
    private readonly string _mpvPath;
    private readonly string _settingsPath;
    private readonly string _logDir;
    private readonly string _logPath;

    // --- Состояние воспроизведения ---
    private MpvEngine? _engine;
    private string? _currentUrl;
    private string _statusText = "запуск...";
    private string _nowPlayingTitle = "—";
    private bool _isPaused;
    // Время последней команды паузы от самого приложения: mpv применяет её асинхронно,
    // и CommandGraceSeconds после неё состояние mpv ещё не считается внешним.
    private DateTime _lastPauseCommandUtc = DateTime.MinValue;
    private volatile bool _shuttingDown;
    private bool _toolsReady;
    private int _consecutiveFails;
    private DateTime _trackStartUtc = DateTime.MinValue;

    private readonly Random _random = new Random();
    private Icon? _ownedTrayIcon;
    private FlyoutForm? _menuForm;

    // _playGate сериализует переходы треков, исключая гонки при быстрых кликах и автопереключении.
    private readonly SemaphoreSlim _playGate = new SemaphoreSlim(1, 1);
    private readonly object _lookupsLock = new object();
    private readonly HashSet<Process> _lookups = new HashSet<Process>();
    private readonly Control _uiInvoker;

    // --- Навигация и списки ---
    private readonly List<VideoResult> _history = new List<VideoResult>();
    private int _historyIndex = -1;
    private List<VideoResult> _playlistCache = new List<VideoResult>();
    private int _playlistSeqIndex;
    private readonly FavoriteRound _favoriteRound = new FavoriteRound();
    private readonly FavoriteRound _queueRound = new FavoriteRound();
    private int _queueSeqIndex; // Указывает на следующий индекс в последовательной очереди.
    private FavoriteTrack? _currentQueueTrack;
    private string? _activePlaylistOverride;
    private LocalPlaylist? _activeLocalPlaylistOverride;

    // --- Настройки ---
    private AppSettings _cfg = new AppSettings();

    private readonly EventWaitHandle _activateSignal = new EventWaitHandle(
        false,
        EventResetMode.AutoReset,
        Launcher.ActivateName
    );
    private RegisteredWaitHandle? _activateWait;
    public event Action? StateChanged;

    private const int MaxConsecutiveFails = 5;

    // --- Публичное API состояния для UI ---
    public int Volume => _cfg.Volume;
    public bool LoopVideo => _cfg.LoopVideo;
    public bool EnableNotifications => _cfg.EnableNotifications;
    public bool EnableLogging => _cfg.EnableLogging;
    public bool ClearLogOnExit => _cfg.ClearLogOnExit;
    public string AudioQuality => _cfg.AudioQuality;
    public string PlaybackMode => _cfg.PlaybackMode;
    public string CurrentUrl => _currentUrl ?? "";
    public string CurrentTrackTitle => _nowPlayingTitle;
    public string StatusText => _statusText;
    public bool IsPlaying => _engine?.IsActive ?? false;
    public bool IsPaused => _isPaused;
    public bool ToolsReady => _toolsReady;

    public List<FavoriteTrack> FavoriteTracks => _cfg.FavoriteTracks;
    public List<string> FavoritePlaylists => _cfg.FavoritePlaylists;
    public List<LocalPlaylist> LocalPlaylists => _cfg.LocalPlaylists;
    public IReadOnlyList<SearchTheme> SearchThemes => _cfg.SearchThemes;
    public SearchTheme ActiveSearchTheme => SearchThemeStore.GetActive(_cfg);

    public bool SetupNeeded => !_toolsReady && !_download.Active;

    internal string YtDlpPath => _ytDlpPath;
    internal string MpvPath => _mpvPath;
    internal string AppDir => _appDir;
    internal string SettingsPath => _settingsPath;
    internal string LogPath => _logPath;
    internal string LogDir => _logDir;

    public TrayAppContext()
    {
        _appDir = Launcher.Root;
        _toolsDir = Path.Combine(_appDir, "tools");
        _ytDlpPath = Path.Combine(_toolsDir, "yt-dlp.exe");
        _mpvPath = Path.Combine(_toolsDir, "mpv", "mpv.exe");
        _settingsPath = Path.Combine(_appDir, "settings.json");
        _logDir = Path.Combine(_appDir, "logs");
        _logPath = Path.Combine(_logDir, "lofi-fireplace.log");

        _uiInvoker = new Control();
        _uiInvoker.CreateControl();

        try
        {
            Directory.CreateDirectory(_toolsDir);
            Directory.CreateDirectory(_logDir);
            _logDirCreated = true;
        }
        catch (Exception ex)
        {
            Log("Не удалось создать рабочие папки: " + ex.Message);
        }

        RotateLogIfNeeded();
        LoadSettings();
        MigrateLegacyTextFiles();

        Log("=== LofiFireplace " + AppDefaults.Version + " start ===");
        Log("AppDir: " + _appDir);

        // --- ПКМ-меню трея ---
        _statusItem = new ToolStripMenuItem("Статус: " + _statusText) { Enabled = false };
        _nowPlayingItem = new ToolStripMenuItem("Сейчас: —") { Enabled = false };

        _playPauseItem = new ToolStripMenuItem("⏸ Пауза") { Enabled = false };
        _playPauseItem.Click += async (_, _) => await TogglePauseAsync();

        _loopToggleItem = new ToolStripMenuItem("🔁 Зациклить видео")
        {
            CheckOnClick = true,
            Checked = _cfg.LoopVideo,
        };
        _loopToggleItem.Click += (_, _) => SetLoopVideo(_loopToggleItem.Checked);

        _openInBrowserItem = new ToolStripMenuItem("🌐 Открыть трек в браузере")
        {
            Enabled = false,
        };
        _openInBrowserItem.Click += (_, _) => OpenCurrentUrlInBrowser();

        _volumeMenu = new ToolStripMenuItem($"🔊 Громкость: {_cfg.Volume}%");
        BuildVolumeMenu();

        _miRandom = new ToolStripMenuItem("🔀 Случайный трек / видео");
        _miRandom.Click += async (_, _) => await PlayRandomAsync();
        _miNext = new ToolStripMenuItem("⏭ Следующий трек");
        _miNext.Click += async (_, _) => await PlayNextAsync();
        _miPrev = new ToolStripMenuItem("⏮ Предыдущий трек");
        _miPrev.Click += async (_, _) => await PlayPreviousAsync();

        _miGetTools = new ToolStripMenuItem("⬇ Скачать компоненты");
        _miGetTools.Click += (_, _) => StartToolsDownload(autoPlayAfter: true);

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(_nowPlayingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_miRandom);
        menu.Items.Add(_miNext);
        menu.Items.Add(_miPrev);
        menu.Items.Add(_playPauseItem);
        menu.Items.Add(_loopToggleItem);
        menu.Items.Add(_openInBrowserItem);
        menu.Items.Add(_volumeMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(BuildPlaylistMenu());
        menu.Items.Add(BuildFavoritesMenu());
        menu.Items.Add(BuildQueueMenu());
        menu.Items.Add(BuildSettingsMenu());
        menu.Items.Add(_miGetTools);
        menu.Items.Add(BuildDebugMenu());
        menu.Items.Add("📂 Открыть папку программы", null, (_, _) => OpenPath(_appDir));
        menu.Items.Add("📄 Открыть файл настроек (JSON)", null, (_, _) => OpenPath(_settingsPath));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("❌ Закрыть приложение", null, (_, _) => Exit());
        menu.Opening += (_, _) => RefreshMenuEnablement();
        _trayMenu = menu;

        _tray = new NotifyIcon
        {
            Text = "Lofi Fireplace",
            ContextMenuStrip = menu,
            Visible = false,
        };

        ApplyTrayIcon();

        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ToggleFlyout();
        };
        menu.Opened += (_, _) =>
        {
            if (_menuForm != null && !_menuForm.IsDisposed)
                _menuForm.Close();
        };

        // Повторный запуск того же EXE поднимает панель текущего экземпляра.
        _activateWait = ThreadPool.RegisterWaitForSingleObject(
            _activateSignal,
            (_, _) =>
                RunOnUi(() =>
                {
                    if (_shuttingDown)
                        return;
                    if (_menuForm == null || _menuForm.IsDisposed)
                        ToggleFlyout();
                    else
                        _menuForm.Activate();
                }),
            null,
            Timeout.Infinite,
            false
        );

        _uiInvoker.BeginInvoke((Action)Startup);
    }

    private void Startup()
    {
        try
        {
            _toolsReady = ComponentsPresent;
            if (_toolsReady)
            {
                SetStatus("готово — выберите трек");
            }
            else
            {
                SetStatus("нужно скачать компоненты");
                Log("Компоненты не найдены — ожидание команды пользователя на загрузку.");
            }
        }
        catch (Exception ex)
        {
            LogException("Startup", ex);
            SetStatus("ошибка запуска");
        }
        finally
        {
            RefreshMenuEnablement();
        }
    }

    internal void RunOnUi(Action action)
    {
        try
        {
            if (_uiInvoker.IsDisposed)
                return;
            if (_uiInvoker.InvokeRequired)
                _uiInvoker.BeginInvoke(action);
            else
                action();
        }
        catch { }
    }

    private void NotifyStateChanged()
    {
        try
        {
            StateChanged?.Invoke();
        }
        catch { }
    }

    private void ToggleFlyout()
    {
        try
        {
            if (_menuForm != null && !_menuForm.IsDisposed)
            {
                _menuForm.Close();
                _menuForm = null;
                return;
            }

            try
            {
                if (_trayMenu.Visible)
                    _trayMenu.Close();
            }
            catch { }

            _menuForm = new FlyoutForm(this);
            _menuForm.FormClosed += (_, _) => _menuForm = null;

            _menuForm.PlaceAtTray(Cursor.Position);
            _menuForm.Show();
            _menuForm.Activate();
            UiKit.SetForegroundWindow(_menuForm.Handle);
        }
        catch (Exception ex)
        {
            LogException("ToggleFlyout", ex);
            ShowBalloon(
                "Lofi Fireplace",
                "Не удалось открыть панель плеера: " + ex.Message,
                ToolTipIcon.Warning
            );
        }
    }

    private void RefreshMenuEnablement()
    {
        RunOnUi(() =>
        {
            _playPauseItem.Enabled = _toolsReady;
            if (!IsPlaying)
                _playPauseItem.Text = "▶ Играть";
            _miRandom.Enabled = _toolsReady;
            _miNext.Enabled = _toolsReady;
            _miPrev.Enabled = _toolsReady;
            _miGetTools.Visible = !ComponentsPresent;
            _miGetTools.Enabled = !_download.Active;
        });
    }

    private void ApplyTrayIcon()
    {
        Icon? iconToSet = null;
        try
        {
            var customIcon = Path.Combine(_appDir, "icon.ico");
            if (File.Exists(customIcon))
            {
                try
                {
                    using var fs = new FileStream(
                        customIcon,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read
                    );
                    iconToSet = new Icon(fs);
                }
                catch (Exception ex)
                {
                    Log("Пользовательская icon.ico повреждена: " + ex.Message);
                }
            }

            if (iconToSet == null)
            {
                using var res = typeof(Program).Assembly.GetManifestResourceStream(
                    "LofiFireplaceTray.icon.ico"
                );
                if (res != null)
                    iconToSet = new Icon(res);
            }

            _tray.Icon = iconToSet ?? SystemIcons.Application;
            _ownedTrayIcon?.Dispose();
            _ownedTrayIcon = iconToSet;
            iconToSet = null;
            _tray.Visible = true;
        }
        catch (Exception ex)
        {
            iconToSet?.Dispose();
            Log("Ошибка иконки: " + ex.Message);
            _tray.Icon = SystemIcons.Application;
            _tray.Visible = true;
        }
    }

    public void ChangeIcon(IWin32Window? owner = null)
    {
        try
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Выберите файл иконки (.ico)",
                Filter = "Файлы иконок (*.ico)|*.ico|Все файлы (*.*)|*.*",
            };
            var host = owner ?? _menuForm;
            if ((host != null ? ofd.ShowDialog(host) : ofd.ShowDialog()) != DialogResult.OK)
                return;
            File.Copy(ofd.FileName, Path.Combine(_appDir, "icon.ico"), overwrite: true);
            ApplyTrayIcon();
            ShowBalloon("Иконка изменена", "Новая иконка применена к трею!", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            LogException("ChangeIcon", ex);
            MessageBox.Show(
                owner ?? _menuForm,
                "Ошибка смены иконки: " + ex.Message,
                "Ошибка",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    public void ResetIcon()
    {
        try
        {
            var customIcon = Path.Combine(_appDir, "icon.ico");
            if (File.Exists(customIcon))
                File.Delete(customIcon);
            ApplyTrayIcon();
        }
        catch (Exception ex)
        {
            LogException("ResetIcon", ex);
        }
    }

    public void Exit()
    {
        if (_shuttingDown)
            return;
        if (_install != null)
        {
            _install.Cancel();
            MessageBox.Show("Установка отменяется. Закройте плеер после завершения отмены.");
            return;
        }
        _shuttingDown = true;

        Process[] activeLookups;
        lock (_lookupsLock)
            activeLookups = _lookups.ToArray();
        foreach (var proc in activeLookups)
            try
            {
                if (!proc.HasExited)
                    KillProcTree(proc);
            }
            catch { }

        StopPlaybackInternal();
        _progressTimer?.Dispose();
        _saveVolumeTimer?.Dispose();
        SaveSettings();

        try
        {
            if (_cfg.ClearLogOnExit && File.Exists(_logPath))
                File.WriteAllText(_logPath, "");
        }
        catch { }

        _activateWait?.Unregister(null);
        _activateSignal.Dispose();
        _playGate.Dispose();
        _uiInvoker.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _ownedTrayIcon?.Dispose();
        Application.Exit();
    }
}
