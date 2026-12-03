using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Компактная ЛКМ-панель плеера у трея с прогресс-баром, перемоткой ±10с и темами поиска.</summary>
internal sealed partial class FlyoutForm : Form
{
    private readonly TrayAppContext _context;
    private readonly ToolTip _toolTip = new ToolTip();
    private bool _suppressEvents;
    private bool _activatedOnce;
    private int _statePending;
    private int _progressPending;

    private readonly MarqueeLabel _lblTitle;
    private readonly Label _lblStatus;
    private readonly Label _lblMode;

    // Прогресс трека и время
    private readonly Label _lblTimeElapsed;
    private readonly Label _lblTimeTotal;
    private readonly AccentSlider _seekSlider;

    // Громкость
    private readonly Label _lblVolume;
    private readonly AccentSlider _volumeSlider;

    // Транспорт (включая -10с / +10с)
    private readonly FitButton _btnPrev;
    private readonly FitButton _btnSeekBack;
    private readonly FitButton _btnPlayPause;
    private readonly FitButton _btnSeekForward;
    private readonly FitButton _btnNext;

    // Источник звука, порядок и активная тема поиска
    private readonly FitButton _btnModeSearch;
    private readonly FitButton _btnModePlaylists;
    private readonly FitButton _btnModeFavorites;
    private readonly FitButton _btnModeQueue;
    private readonly FitButton _btnOrderRandom;
    private readonly FitButton _btnOrderSequential;
    private readonly Label _lblActiveTheme;
    private readonly FitButton _btnThemes;

    // Переключатели
    private readonly CheckBox _chkLoop;
    private readonly CheckBox _chkNotifications;
    private readonly CheckBox _chkTraffic;

    // Загрузка компонентов и первый запуск
    private readonly Panel _downloadPanel;
    private readonly Label _lblDownload;
    private readonly AccentProgressBar _downloadBar;
    private readonly Label _lblDownloadSpeed;
    private readonly Panel _setupPanel;
    private readonly FitButton _btnGetTools;

    // Быстрые действия
    private readonly FitButton _btnAddPlaylist;
    private readonly FitButton _btnReset;
    private readonly FitButton _btnFav;
    private readonly FitButton _btnBrowser;
    private readonly FitButton _btnLink;
    private readonly FitButton _btnSettings;
    private readonly FitButton _btnLibrary;
    private readonly FitButton _btnQueue;

    private readonly List<Control> _playControls = new List<Control>();
    private readonly Dictionary<FitButton, string[]> _flashCandidates =
        new Dictionary<FitButton, string[]>();

    public FlyoutForm(TrayAppContext context)
    {
        _context = context;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        Text = "Lofi Fireplace";
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = UiColors.Background;
        Font = UiFonts.Form;
        DoubleBuffered = true;
        KeyPreview = true;
        AutoSize = false;
        Padding = new Padding(UiKit.S(10));

        var root = _main = new TableLayoutPanel
        {
            Dock = DockStyle.None,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            MinimumSize = new Size(UiKit.S(360), 0),
            MaximumSize = new Size(UiKit.S(360), UiKit.S(2000)),
            BackColor = UiColors.Background,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        // ---------- 1. Шапка ----------
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = UiKit.S(36),
            BackColor = UiColors.Card,
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        header.Controls.Add(
            new Label
            {
                Text = "Lofi Fireplace",
                ForeColor = UiColors.Accent,
                Font = UiFonts.Logo,
                AutoSize = true,
                Location = new Point(UiKit.S(10), UiKit.S(6)),
            }
        );
        header.Controls.Add(
            new Label
            {
                Text = AppDefaults.Version,
                AutoSize = false,
                Dock = DockStyle.Right,
                Width = UiKit.S(56),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = UiColors.Muted,
                Font = UiFonts.Muted,
            }
        );
        root.Controls.Add(header, 0, 0);

        // ---------- 2. Полоса загрузки компонентов ----------
        var dlPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Card,
            Padding = new Padding(UiKit.S(10), UiKit.S(8), UiKit.S(10), UiKit.S(8)),
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
            Visible = false,
        };
        dlPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        var lblDlTitle = MakeLabel("⬇ Загрузка компонентов", UiColors.Accent, UiFonts.Status);
        lblDlTitle.Margin = new Padding(0, 0, 0, UiKit.S(4));
        _lblDownload = MakeLabel("Подготовка…", Color.White, UiFonts.Status);
        _lblDownload.Margin = new Padding(0, 0, 0, UiKit.S(5));
        _downloadBar = new AccentProgressBar
        {
            Dock = DockStyle.Top,
            Height = UiKit.S(10),
            Margin = new Padding(0, 0, 0, UiKit.S(5)),
            Percent = -1,
        };
        _lblDownloadSpeed = MakeLabel("", UiColors.Muted, UiFonts.Muted);
        _lblDownloadSpeed.Margin = Padding.Empty;

        dlPanel.Controls.Add(lblDlTitle, 0, 0);
        dlPanel.Controls.Add(_lblDownload, 0, 1);
        dlPanel.Controls.Add(_downloadBar, 0, 2);
        dlPanel.Controls.Add(_lblDownloadSpeed, 0, 3);
        _downloadPanel = dlPanel;
        root.Controls.Add(_downloadPanel, 0, 1);

        // ---------- 3. Карточка первичной установки ----------
        var setupCard = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Card,
            Padding = new Padding(UiKit.S(10)),
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
            Visible = false,
        };
        setupCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        var lblSetupTitle = MakeLabel("Первый запуск", UiColors.Accent, UiFonts.Status);
        lblSetupTitle.Margin = new Padding(0, 0, 0, UiKit.S(4));
        var lblSetupText = MakeLabel(
            "Нужно один раз скачать компоненты ("
                + AppDefaults.ToolsSizeHint
                + "): yt-dlp, QuickJS и mpv. Сеть не используется без вашей команды.",
            UiColors.Muted,
            UiFonts.Check
        );
        lblSetupText.Margin = new Padding(0, 0, 0, UiKit.S(6));
        lblSetupText.MaximumSize = new Size(UiKit.S(320), 0);

        _btnGetTools = new FitButton
        {
            Text = "Скачать компоненты",
            ForeColor = UiColors.Accent,
            Dock = DockStyle.Fill,
            Height = UiKit.S(32),
            Margin = Padding.Empty,
        };
        _btnGetTools.Click += (_, _) => _context.StartToolsDownload(autoPlayAfter: true);

        setupCard.Controls.Add(lblSetupTitle, 0, 0);
        setupCard.Controls.Add(lblSetupText, 0, 1);
        setupCard.Controls.Add(_btnGetTools, 0, 2);
        _setupPanel = setupCard;
        root.Controls.Add(_setupPanel, 0, 2);
        _flashCandidates[_btnGetTools] = new[] { "Скачать компоненты" };

        // ---------- 4. Карточка «Сейчас играет» + прогресс-бар и время ----------
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Card,
            Padding = new Padding(UiKit.S(10), UiKit.S(8), UiKit.S(10), UiKit.S(8)),
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _lblTitle = new MarqueeLabel
        {
            TrackTitle = _context.CurrentTrackTitle,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, UiKit.S(4)),
        };
        _lblStatus = MakeLabel("Статус: " + _context.StatusText, UiColors.Accent, UiFonts.Status);
        _lblStatus.Margin = new Padding(0, 0, 0, UiKit.S(2));
        _lblMode = MakeLabel(
            "Режим: " + _context.GetPlaybackModeFriendlyName(_context.PlaybackMode),
            UiColors.Muted,
            UiFonts.Muted
        );
        _lblMode.Margin = new Padding(0, 0, 0, UiKit.S(6));

        var timeRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = UiColors.Card,
            Margin = Padding.Empty,
        };
        timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        timeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _lblTimeElapsed = new Label
        {
            Text = "0:00",
            ForeColor = Color.White,
            Font = UiFonts.Muted,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
        };
        _lblTimeTotal = new Label
        {
            Text = "0:00",
            ForeColor = UiColors.Muted,
            Font = UiFonts.Muted,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
        };
        timeRow.Controls.Add(_lblTimeElapsed, 0, 0);
        timeRow.Controls.Add(_lblTimeTotal, 1, 0);

        _seekSlider = new AccentSlider
        {
            Dock = DockStyle.Top,
            Height = UiKit.S(20),
            Minimum = 0,
            Maximum = 0,
            Value = 0,
            Step = 10,
            Enabled = false,
            Margin = Padding.Empty,
            AccessibleName = "Позиция воспроизведения",
        };
        _seekSlider.ValueChanged += (_, _) =>
        {
            if (_seekSlider.IsDragging)
                _lblTimeElapsed.Text = TimeFormat.Format(_seekSlider.Value);
        };
        _seekSlider.ValueCommitted += async (_, _) =>
        {
            if (_suppressEvents)
                return;
            await _context.SeekAbsoluteAsync(_seekSlider.Value);
        };
        _toolTip.SetToolTip(_seekSlider, "Перемотка трека (клик или перетаскивание)");

        card.Controls.Add(_lblTitle, 0, 0);
        card.Controls.Add(_lblStatus, 0, 1);
        card.Controls.Add(_lblMode, 0, 2);
        card.Controls.Add(_seekSlider, 0, 3);
        card.Controls.Add(timeRow, 0, 4);
        root.Controls.Add(card, 0, 3);

        // ---------- 5. Транспорт (Назад | -10с | Играть/Пауза | +10с | Дальше) ----------
        var transport = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 5,
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19f));
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16f));
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30f));
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16f));
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19f));

        _btnPrev = MakeButton("Назад");
        _btnPrev.Click += async (_, _) => await Transport(_context.PlayPreviousAsync);
        _toolTip.SetToolTip(_btnPrev, "Предыдущий трек");

        _btnSeekBack = MakeButton("-10с");
        _btnSeekBack.Font = UiFonts.ButtonSmall;
        _btnSeekBack.Click += async (_, _) => await _context.SeekRelativeAsync(-10);
        _toolTip.SetToolTip(_btnSeekBack, "Назад на 10 секунд (←)");

        _btnPlayPause = MakeButton(!_context.IsPlaying || _context.IsPaused ? "Играть" : "Пауза");
        _btnPlayPause.ForeColor = UiColors.Accent;
        _btnPlayPause.Click += async (_, _) => await Transport(_context.TogglePauseAsync);
        _toolTip.SetToolTip(_btnPlayPause, "Пауза / продолжить (Пробел)");

        _btnSeekForward = MakeButton("+10с");
        _btnSeekForward.Font = UiFonts.ButtonSmall;
        _btnSeekForward.Click += async (_, _) => await _context.SeekRelativeAsync(10);
        _toolTip.SetToolTip(_btnSeekForward, "Вперёд на 10 секунд (→)");

        _btnNext = MakeButton("Дальше");
        _btnNext.Click += async (_, _) => await Transport(() => _context.PlayNextAsync());
        _toolTip.SetToolTip(_btnNext, "Следующий трек");

        transport.Controls.Add(_btnPrev, 0, 0);
        transport.Controls.Add(_btnSeekBack, 1, 0);
        transport.Controls.Add(_btnPlayPause, 2, 0);
        transport.Controls.Add(_btnSeekForward, 3, 0);
        transport.Controls.Add(_btnNext, 4, 0);
        root.Controls.Add(transport, 0, 4);
        _playControls.AddRange(
            new Control[] { _btnPrev, _btnSeekBack, _btnPlayPause, _btnSeekForward, _btnNext }
        );
        _flashCandidates[_btnPlayPause] = new[] { "Играть", "Пауза" };

        // ---------- 6. Громкость (тёмный ползунок AccentSlider) ----------
        var volumePanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Card,
            Padding = new Padding(UiKit.S(10), UiKit.S(6), UiKit.S(10), UiKit.S(6)),
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        volumePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _lblVolume = new Label
        {
            Text = $"Громкость: {_context.Volume}%",
            ForeColor = Color.White,
            Font = UiFonts.Volume,
            Dock = DockStyle.Top,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, UiKit.S(2)),
        };
        _volumeSlider = new AccentSlider
        {
            Minimum = 0,
            Maximum = 100,
            Value = _context.Volume,
            Step = 5,
            Dock = DockStyle.Top,
            Height = UiKit.S(22),
            Margin = Padding.Empty,
            AccessibleName = "Громкость",
        };
        _volumeSlider.ValueChanged += async (_, _) =>
        {
            if (_suppressEvents)
                return;
            int vol = (int)Math.Round(_volumeSlider.Value);
            _lblVolume.Text = $"Громкость: {vol}%";
            await _context.ChangeVolumeAsync(vol);
        };
        volumePanel.Controls.Add(_lblVolume, 0, 0);
        volumePanel.Controls.Add(_volumeSlider, 0, 1);
        root.Controls.Add(volumePanel, 0, 5);

        // ---------- 7. Источник звука + активная тема поиска ----------
        var lblSource = MakeLabel("ИСТОЧНИК ЗВУКА", UiColors.Muted, UiFonts.Section);
        lblSource.Margin = new Padding(UiKit.S(2), 0, 0, UiKit.S(3));
        root.Controls.Add(lblSource, 0, 6);

        var modes = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            Margin = new Padding(0, 0, 0, UiKit.S(5)),
        };
        for (int i = 0; i < 4; i++)
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

        _btnModeSearch = MakeButton("Поиск");
        _btnModeSearch.Click += (_, _) => Safe(() => _context.SetPlaybackMode("search_random"));
        _toolTip.SetToolTip(_btnModeSearch, "Случайные треки по выбранной теме поиска");

        _btnModePlaylists = MakeButton("Плейлисты");
        _btnModePlaylists.Click += (_, _) =>
            Safe(() => _context.SetPlaybackMode("playlist_random"));
        _toolTip.SetToolTip(_btnModePlaylists, "Ваши сохранённые и созданные плейлисты");

        _btnModeFavorites = MakeButton("Избранное");
        _btnModeFavorites.Click += (_, _) =>
            Safe(() => _context.SetPlaybackMode("favorites_random"));
        _toolTip.SetToolTip(_btnModeFavorites, "Ваши избранные треки");

        _btnModeQueue = MakeButton("Очередь");
        _btnModeQueue.Click += async (_, _) => await Transport(_context.PlayQueueModeAsync);
        _toolTip.SetToolTip(_btnModeQueue, "Играть треки из очереди (по порядку или случайно)");

        modes.Controls.Add(_btnModeSearch, 0, 0);
        modes.Controls.Add(_btnModePlaylists, 1, 0);
        modes.Controls.Add(_btnModeFavorites, 2, 0);
        modes.Controls.Add(_btnModeQueue, 3, 0);
        root.Controls.Add(modes, 0, 7);
        _playControls.AddRange(
            new Control[] { _btnModeSearch, _btnModePlaylists, _btnModeFavorites, _btnModeQueue }
        );

        // ---------- 8. Порядок (Случайно / По порядку) ----------
        var order = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, UiKit.S(5)),
        };
        order.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        order.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _btnOrderRandom = MakeButton("Случайно");
        _toolTip.SetToolTip(
            _btnOrderRandom,
            "Выбирать случайный трек из активного списка (плейлисты, избранное или очередь)"
        );
        _btnOrderRandom.Click += (_, _) =>
        {
            if (_busy)
                return;
            if (_context.PlaybackMode == "queue" || _context.PlaybackMode == "queue_random")
                _context.SetPlaybackMode("queue_random");
            else if (_context.PlaybackMode.StartsWith("favorites"))
                _context.SetPlaybackMode("favorites_random");
            else if (_context.PlaybackMode.StartsWith("playlist"))
                _context.SetPlaybackMode("playlist_random");
        };

        _btnOrderSequential = MakeButton("По порядку");
        _toolTip.SetToolTip(
            _btnOrderSequential,
            "Воспроизводить треки по списку (плейлисты, избранное или очередь)"
        );
        _btnOrderSequential.Click += (_, _) =>
        {
            if (_busy)
                return;
            if (_context.PlaybackMode == "queue" || _context.PlaybackMode == "queue_random")
                _context.SetPlaybackMode("queue");
            else if (_context.PlaybackMode.StartsWith("favorites"))
                _context.SetPlaybackMode("favorites_sequential");
            else if (_context.PlaybackMode.StartsWith("playlist"))
                _context.SetPlaybackMode("playlist_sequential");
        };

        order.Controls.Add(_btnOrderRandom, 0, 0);
        order.Controls.Add(_btnOrderSequential, 1, 0);
        root.Controls.Add(order, 0, 8);
        _playControls.AddRange(new Control[] { _btnOrderRandom, _btnOrderSequential });

        // ---------- 9. Активная тема поиска + редактирование тем в ЛКМ ----------
        var themeBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = UiColors.Card,
            Padding = new Padding(UiKit.S(8), UiKit.S(4), UiKit.S(4), UiKit.S(4)),
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        themeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
        themeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));

        _lblActiveTheme = new Label
        {
            Text = "Тема: " + _context.ActiveSearchTheme.Name,
            ForeColor = Color.White,
            Font = UiFonts.ButtonSmall,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, UiKit.S(4), 0),
        };
        _lblActiveTheme.Click += (_, _) => Safe(() => _context.OpenSearchThemesDialog(this));
        _toolTip.SetToolTip(_lblActiveTheme, "Активный пресет для режима «Поиск»");

        _btnThemes = MakeSmallButton("Темы поиска…");
        _btnThemes.BackColor = UiColors.Button;
        _btnThemes.ForeColor = Color.White;
        _btnThemes.Margin = Padding.Empty;
        _btnThemes.Click += (_, _) => Safe(() => _context.OpenSearchThemesDialog(this));
        _toolTip.SetToolTip(
            _btnThemes,
            "Создать, выбрать или отредактировать пресеты тем поиска"
        );

        themeBar.Controls.Add(_lblActiveTheme, 0, 0);
        themeBar.Controls.Add(_btnThemes, 1, 0);
        root.Controls.Add(themeBar, 0, 9);

        // ---------- 10. Переключатели ----------
        var toggles = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Card,
            Padding = new Padding(UiKit.S(8), UiKit.S(5), UiKit.S(8), UiKit.S(5)),
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        toggles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _chkLoop = MakeCheck("Повторять текущий трек", _context.LoopVideo);
        _chkLoop.CheckedChanged += (_, _) =>
        {
            if (!_suppressEvents)
                _context.SetLoopVideo(_chkLoop.Checked);
        };

        _chkNotifications = MakeCheck("Уведомления Windows", _context.EnableNotifications);
        _chkNotifications.CheckedChanged += (_, _) =>
        {
            if (!_suppressEvents)
                _context.SetEnableNotifications(_chkNotifications.Checked);
        };

        _chkTraffic = MakeCheck("Экономия интернет-трафика", _context.AudioQuality == "low");
        _chkTraffic.CheckedChanged += (_, _) =>
        {
            if (!_suppressEvents)
                _context.SetAudioQuality(_chkTraffic.Checked ? "low" : "best");
        };

        toggles.Controls.Add(_chkLoop, 0, 0);
        toggles.Controls.Add(_chkNotifications, 0, 1);
        toggles.Controls.Add(_chkTraffic, 0, 2);
        root.Controls.Add(toggles, 0, 10);

        // ---------- 11. Быстрые действия ----------
        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, UiKit.S(7)),
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        _btnAddPlaylist = MakeSmallButton("+ Плейлист");
        _toolTip.SetToolTip(_btnAddPlaylist, "Добавить плейлист YouTube");
        _btnAddPlaylist.Click += (_, _) =>
            Safe(() =>
            {
                if (_context.AddCustomPlaylist())
                    UiKit.Flash(_btnAddPlaylist, "✓ Добавлен", UiColors.Ok);
            });

        _btnReset = MakeSmallButton("Сначала");
        _toolTip.SetToolTip(_btnReset, "Заново запустить текущий трек, не меняя очередь");
        _btnReset.Click += async (_, _) => await Transport(_context.RestartCurrentAsync);

        _btnFav = MakeSmallButton("В избранное");
        _toolTip.SetToolTip(_btnFav, "Сохранить/убрать текущий трек — переключатель");
        _btnFav.Click += (_, _) => _context.ToggleCurrentFavorite(_btnFav);

        _btnBrowser = MakeSmallButton("В браузер");
        _toolTip.SetToolTip(_btnBrowser, "Открыть текущий трек в браузере");
        _btnBrowser.Click += (_, _) => _context.OpenCurrentUrlInBrowser();

        _btnLink = MakeSmallButton("По ссылке…");
        _toolTip.SetToolTip(
            _btnLink,
            "Включить трек по ссылке сейчас; плейлист — целиком в очередь"
        );
        _btnLink.Click += async (_, _) => await Command(_context.PlayUrlFromLinkFlowAsync);

        _btnSettings = MakeSmallButton("Настройки…");
        _toolTip.SetToolTip(
            _btnSettings,
            "Экспорт/импорт, логи, иконка трея, обновление компонентов и обслуживание"
        );
        _btnSettings.Click += (_, _) => Safe(() => _context.OpenSettingsDialog(this));

        _btnLibrary = MakeSmallButton("Избранное");
        _toolTip.SetToolTip(_btnLibrary, "Показать / скрыть панель избранного");
        _btnLibrary.Click += (_, _) => Safe(() => SetPane(true, !_favOpen));

        _btnQueue = MakeSmallButton("Очередь…");
        _toolTip.SetToolTip(_btnQueue, "Показать / скрыть панель очереди");
        _btnQueue.Click += (_, _) => Safe(() => SetPane(false, !_queueOpen));

        actions.Controls.Add(_btnAddPlaylist, 0, 0);
        actions.Controls.Add(_btnReset, 1, 0);
        actions.Controls.Add(_btnFav, 0, 1);
        actions.Controls.Add(_btnBrowser, 1, 1);
        actions.Controls.Add(_btnLink, 0, 2);
        actions.Controls.Add(_btnSettings, 1, 2);
        actions.Controls.Add(_btnLibrary, 0, 3);
        actions.Controls.Add(_btnQueue, 1, 3);
        root.Controls.Add(actions, 0, 11);

        _playControls.AddRange(new Control[] { _btnAddPlaylist, _btnReset, _btnFav, _btnLink });
        _flashCandidates[_btnAddPlaylist] = new[] { "✓ Добавлен" };
        _flashCandidates[_btnReset] = new[] { "✓" };
        _flashCandidates[_btnFav] = new[] { "✓ Добавлено", "✗ Удалено", "— ничего не играет" };

        // ---------- 12. Выход ----------
        var btnExit = MakeButton("Закрыть приложение");
        btnExit.BackColor = UiColors.Danger;
        btnExit.Margin = Padding.Empty;
        btnExit.Click += (_, _) => _context.Exit();
        root.Controls.Add(btnExit, 0, 12);

        _strip.Controls.AddRange(new Control[] { root, _favRule, _queueRule });
        _viewport.Controls.Add(_strip);
        Controls.AddRange(new Control[] { _viewport, _across, _downBar });
        _across.ValueChanged += (_, _) => ApplyWings(false);
        _downBar.ValueChanged += (_, _) => ApplyWings(false);

        int contentWidth = _mainWidth = ComputeRequiredContentWidth(root);
        root.MinimumSize = new Size(contentWidth, 0);
        root.MaximumSize = new Size(contentWidth, UiKit.S(2000));

        _context.LibraryChanged += RefreshLibraries;
        _context.StateChanged += OnStateChanged;
        _context.ProgressChanged += OnProgressChanged;
        _context.DownloadChanged += OnDownloadChanged;
        _context.SetFlyoutProgressActive(true);

        FormClosed += (_, _) =>
        {
            _context.SetFlyoutProgressActive(false);
            _context.LibraryChanged -= RefreshLibraries;
            _context.StateChanged -= OnStateChanged;
            _context.ProgressChanged -= OnProgressChanged;
            _context.DownloadChanged -= OnDownloadChanged;
            Region?.Dispose();
            _toolTip.Dispose();
        };

        KeyDown += OnFlyoutKeyDown;

        _queueOpen = _context.QueuePaneOpen;
        _favOpen = _context.FavoritesPaneOpen;
        EnsurePanes();
        ApplyDownloadUi();
        RenderProgress();
        Arrange();
        PerformLayout();
    }

    private void OnFlyoutKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }

        if (ActiveControl is TextBoxBase or AccentSlider)
            return;

        if (e.KeyCode == Keys.Left && _btnSeekBack.Enabled)
        {
            e.Handled = true;
            _ = _context.SeekRelativeAsync(-10);
        }
        else if (e.KeyCode == Keys.Right && _btnSeekForward.Enabled)
        {
            e.Handled = true;
            _ = _context.SeekRelativeAsync(10);
        }
        else if (e.KeyCode == Keys.Space && ActiveControl is not ButtonBase && _btnPlayPause.Enabled)
        {
            e.Handled = true;
            _ = Transport(_context.TogglePauseAsync);
        }
    }

    private void OnDownloadChanged()
    {
        if (IsDisposed)
            return;
        if (InvokeRequired)
        {
            try
            {
                BeginInvoke((Action)OnDownloadChanged);
            }
            catch { }
            return;
        }
        ApplyDownloadUi();
    }

    private void ApplyDownloadUi()
    {
        var s = _context.DownloadState;
        bool changed =
            _downloadPanel.Visible != s.Active
            || _setupPanel.Visible != (!s.Active && _context.SetupNeeded);
        _downloadPanel.Visible = s.Active;
        if (s.Active)
        {
            if (!string.IsNullOrEmpty(s.Stage))
            {
                _lblDownload.Text = s.Stage;
                _downloadBar.Percent = -1;
                _lblDownloadSpeed.Text = "";
            }
            else
            {
                double mb = s.Received / 1_048_576.0;
                _lblDownload.Text =
                    s.Total > 0
                        ? $"{s.What} — {mb:0.0} МБ из {s.Total / 1_048_576.0:0.0} МБ"
                        : $"{s.What} — {mb:0.0} МБ";
                _downloadBar.Percent =
                    s.Total > 0 ? Math.Min(100.0, s.Received * 100.0 / s.Total) : -1;
                _lblDownloadSpeed.Text =
                    s.Speed > 0 ? $"Скорость: {s.Speed / 1_048_576.0:0.0} МБ/с" : "";
            }
        }
        _setupPanel.Visible = !s.Active && _context.SetupNeeded;
        if (changed)
            Arrange();
        UpdateHighlights();
    }

    /// <summary>Вычисляет ширину панели по реальным подписям кнопок (включая flash-тексты).</summary>
    private int ComputeRequiredContentWidth(Control root)
    {
        int needed = UiKit.S(360);
        foreach (var btn in FindFitButtons(root))
        {
            float fraction = ColumnWidthFraction(btn);
            if (fraction <= 0.01f)
                continue;

            foreach (var text in AllCandidateTexts(btn))
            {
                if (string.IsNullOrEmpty(text))
                    continue;
                int w =
                    TextRenderer
                        .MeasureText(
                            text,
                            btn.Font,
                            new Size(int.MaxValue, int.MaxValue),
                            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
                        )
                        .Width
                    + UiKit.S(14)
                    + btn.Margin.Left
                    + btn.Margin.Right;
                int outer = (int)Math.Ceiling(w / fraction);
                if (outer > needed)
                    needed = outer;
            }
        }
        return needed + UiKit.S(8);
    }

    private IEnumerable<string> AllCandidateTexts(FitButton btn)
    {
        if (!string.IsNullOrEmpty(btn.Text))
            yield return btn.Text;
        if (_flashCandidates.TryGetValue(btn, out var extra) && extra != null)
            foreach (var t in extra)
                yield return t;
    }

    private static IEnumerable<FitButton> FindFitButtons(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is FitButton fb)
                yield return fb;
            if (c.HasChildren)
                foreach (var inner in FindFitButtons(c))
                    yield return inner;
        }
    }

    private static float ColumnWidthFraction(FitButton btn)
    {
        try
        {
            if (btn?.Parent is not TableLayoutPanel tlp)
                return 1f;
            int col = tlp.GetColumn(btn);
            int span = Math.Max(1, tlp.GetColumnSpan(btn));
            int colCount =
                tlp.ColumnStyles.Count > 0 ? tlp.ColumnStyles.Count : Math.Max(1, tlp.ColumnCount);
            if (col < 0 || col >= tlp.ColumnStyles.Count)
                return 1f / Math.Max(1, colCount);

            float pct = 0f;
            for (int i = col; i < col + span && i < tlp.ColumnStyles.Count; i++)
            {
                var st = tlp.ColumnStyles[i];
                if (st.SizeType == SizeType.Percent)
                    pct += st.Width;
                else
                    return 1f;
            }
            return pct > 0f ? pct / 100f : 1f;
        }
        catch
        {
            return 1f;
        }
    }

    private static Label MakeLabel(string text, Color color, Font font) =>
        new Label
        {
            Text = text,
            ForeColor = color,
            Font = font,
            AutoSize = true,
            Dock = DockStyle.Top,
            TextAlign = ContentAlignment.TopLeft,
        };

    private static FitButton MakeButton(string text) =>
        new FitButton
        {
            Text = text,
            Font = UiFonts.Button,
            Dock = DockStyle.Fill,
            Height = UiKit.S(34),
            Margin = new Padding(UiKit.S(2)),
        };

    private static FitButton MakeSmallButton(string text)
    {
        var b = new FitButton
        {
            Text = text,
            Font = UiFonts.ButtonSmall,
            ForeColor = Color.FromArgb(190, 190, 195),
            BackColor = UiColors.Card,
            Dock = DockStyle.Fill,
            Height = UiKit.S(28),
            Margin = new Padding(UiKit.S(2)),
        };
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(48, 48, 52);
        return b;
    }

    private static CheckBox MakeCheck(string text, bool isChecked) =>
        new PanelCheck
        {
            Text = text,
            Checked = isChecked,
            Dock = DockStyle.Top,
            Margin = new Padding(UiKit.S(2)),
        };

    private void UpdateHighlights()
    {
        bool ready = !_context.DownloadState.Active && _context.ToolsReady;
        bool playing = _context.IsPlaying;
        bool canSeek =
            ready && playing && _context.HasValidPosition && _context.CurrentDurationSeconds > 0;
        var mode = _context.PlaybackMode;

        bool search = mode == "search_random";
        bool queue = mode == "queue" || mode == "queue_random";
        bool isRandom = mode.EndsWith("_random", StringComparison.Ordinal);

        _btnModeSearch.BackColor = search ? UiColors.Accent : UiColors.Button;
        _btnModePlaylists.BackColor = mode.StartsWith("playlist")
            ? UiColors.Accent
            : UiColors.Button;
        _btnModeFavorites.BackColor = mode.StartsWith("favorites")
            ? UiColors.Accent
            : UiColors.Button;
        _btnModeQueue.BackColor = queue ? UiColors.Accent : UiColors.Button;

        _btnOrderRandom.BackColor =
            search ? UiColors.Card
            : isRandom ? UiColors.Accent
            : UiColors.Button;
        _btnOrderSequential.BackColor =
            search ? UiColors.Card
            : !isRandom ? UiColors.Accent
            : UiColors.Button;

        string playCaption = !playing || _context.IsPaused ? "Играть" : "Пауза";
        if (_btnPlayPause.Text != playCaption)
            _btnPlayPause.Text = playCaption;

        _btnBrowser.Enabled = !string.IsNullOrEmpty(_context.CurrentUrl);
        _lblActiveTheme.ForeColor = search ? Color.White : UiColors.Muted;
        _btnQueue.BackColor = _queueOpen ? UiColors.ButtonHover : UiColors.Card;
        _btnLibrary.BackColor = _favOpen ? UiColors.ButtonHover : UiColors.Card;

        foreach (
            var button in new[]
            {
                _btnModeSearch,
                _btnModePlaylists,
                _btnModeFavorites,
                _btnModeQueue,
                _btnOrderRandom,
                _btnOrderSequential,
            }
        )
        {
            if (button.BackColor == UiColors.Accent)
            {
                button.ForeColor = Color.Black;
                button.FlatAppearance.MouseOverBackColor = UiColors.AccentHover;
            }
            else
            {
                button.ForeColor = Color.White;
                button.FlatAppearance.MouseOverBackColor = UiColors.ButtonHover;
            }
        }

        foreach (var c in _playControls)
        {
            bool enabled = ready;
            if (c == _btnOrderRandom || c == _btnOrderSequential)
                enabled &= !search;
            if (c == _btnReset)
                enabled &= playing;
            if (c == _btnSeekBack || c == _btnSeekForward)
                enabled &= canSeek;
            if (c.Enabled != enabled)
                c.Enabled = enabled;
        }
    }

    private void OnStateChanged()
    {
        if (IsDisposed || !IsHandleCreated || Disposing)
            return;
        if (Interlocked.Exchange(ref _statePending, 1) != 0)
            return;
        try
        {
            BeginInvoke(
                (Action)(
                    () =>
                    {
                        Interlocked.Exchange(ref _statePending, 0);
                        if (!IsDisposed && !Disposing)
                            RenderState();
                    }
                )
            );
        }
        catch (InvalidOperationException)
        {
            Interlocked.Exchange(ref _statePending, 0);
        }
    }

    private void OnProgressChanged()
    {
        if (IsDisposed || !IsHandleCreated || Disposing)
            return;
        if (Interlocked.Exchange(ref _progressPending, 1) != 0)
            return;
        try
        {
            BeginInvoke(
                (Action)(
                    () =>
                    {
                        Interlocked.Exchange(ref _progressPending, 0);
                        if (!IsDisposed && !Disposing)
                            RenderProgress();
                    }
                )
            );
        }
        catch (InvalidOperationException)
        {
            Interlocked.Exchange(ref _progressPending, 0);
        }
    }

    private void RenderState()
    {
        _suppressEvents = true;
        try
        {
            _lblTitle.TrackTitle = _context.CurrentTrackTitle;
            _lblStatus.Text = "Статус: " + _context.StatusText;
            _lblMode.Text = "Режим: " + _context.GetPlaybackModeFriendlyName(_context.PlaybackMode);
            _lblActiveTheme.Text = "Тема: " + _context.ActiveSearchTheme.Name;

            if (!_volumeSlider.IsDragging && Math.Abs(_volumeSlider.Value - _context.Volume) >= 0.5)
                _volumeSlider.Value = _context.Volume;
            _lblVolume.Text = $"Громкость: {(int)Math.Round(_volumeSlider.Value)}%";

            _chkLoop.Checked = _context.LoopVideo;
            _chkNotifications.Checked = _context.EnableNotifications;
            _chkTraffic.Checked = _context.AudioQuality == "low";
        }
        finally
        {
            _suppressEvents = false;
        }
        UpdateHighlights();
        RenderProgress();
    }

    private void RenderProgress()
    {
        bool playing = _context.IsPlaying;
        bool hasPos = playing && _context.HasValidPosition;
        double pos = hasPos ? _context.CurrentPositionSeconds : 0;
        double dur = hasPos ? _context.CurrentDurationSeconds : 0;
        bool seekable = hasPos && dur > 0;

        _suppressEvents = true;
        try
        {
            if (!_seekSlider.IsDragging)
            {
                _seekSlider.Enabled = seekable;
                _seekSlider.Maximum = seekable ? dur : 0;
                _seekSlider.Value = seekable ? Math.Min(pos, dur) : 0;
                _lblTimeElapsed.Text = hasPos ? TimeFormat.Format(pos) : "0:00";
            }
            _lblTimeTotal.Text = !hasPos ? "0:00" : (dur > 0 ? TimeFormat.Format(dur) : "Эфир");
        }
        finally
        {
            _suppressEvents = false;
        }

        bool canStep = !_context.DownloadState.Active && _context.ToolsReady && seekable;
        if (_btnSeekBack.Enabled != canStep)
            _btnSeekBack.Enabled = canStep;
        if (_btnSeekForward.Enabled != canStep)
            _btnSeekForward.Enabled = canStep;
    }

    protected override void OnActivated(EventArgs e)
    {
        _activatedOnce = true;
        base.OnActivated(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_activatedOnce && _hold == 0 && !Disposing && !IsDisposed && IsHandleCreated)
            BeginInvoke(
                (Action)(
                    () =>
                    {
                        if (
                            !IsDisposed
                            && !Disposing
                            && _hold == 0
                            && !ContainsFocus
                            && ActiveForm != this
                        )
                            Close();
                    }
                )
            );
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(UiColors.Border, 1);
        if (!_mask.IsEmpty)
            e.Graphics.DrawRectangle(pen, _mask.X, _mask.Y, _mask.Width - 1, _mask.Height - 1);
    }
}
