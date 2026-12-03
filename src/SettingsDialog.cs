using System;
using System.Drawing;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>
/// Окно настроек из ЛКМ-панели: быстрый экспорт/импорт и все настройки из ПКМ-меню,
/// не дублирующие элементы основной ЛКМ-панели.
/// </summary>
internal sealed class SettingsDialog : Form
{
    private readonly TrayAppContext _ctx;
    private readonly Label _lblStatus;

    private static int S(int px) => UiKit.S(px);

    internal SettingsDialog(TrayAppContext ctx)
    {
        _ctx = ctx;

        Text = "Настройки — Lofi Fireplace";
        Font = UiFonts.Form;
        BackColor = UiColors.Background;
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimumSize = new Size(S(460), 0);
        DoubleBuffered = true;
        Padding = new Padding(S(12));

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            MinimumSize = new Size(S(436), 0),
            MaximumSize = new Size(S(436), S(1600)),
            BackColor = UiColors.Background,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        // --- 1. Резервная копия (единый экспорт и импорт) ---
        var backupCard = MakeCard("РЕЗЕРВНАЯ КОПИЯ (ИЗБРАННОЕ, ПЛЕЙЛИСТЫ И ТЕМЫ)");
        var backupBtns = MakeTwoColRow();
        var btnExport = MakeBtn("Экспорт…", UiColors.Accent, Color.Black);
        btnExport.FlatAppearance.MouseOverBackColor = UiColors.AccentHover;
        btnExport.Click += (_, _) => DoExport();

        var btnImport = MakeBtn("Импорт…", UiColors.Button, Color.White);
        btnImport.Click += (_, _) => DoImport();

        backupBtns.Controls.Add(btnExport, 0, 0);
        backupBtns.Controls.Add(btnImport, 1, 0);
        backupCard.Controls.Add(backupBtns, 0, 1);
        root.Controls.Add(backupCard, 0, 0);

        // --- 2. Логи, диагностика и файлы ---
        var logCard = MakeCard("ЛОГИ, ДИАГНОСТИКА И ФАЙЛЫ");

        var chkLog = new PanelCheck
        {
            Text = "Вести лог-файл",
            Checked = _ctx.EnableLogging,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, S(2)),
        };
        chkLog.CheckedChanged += (_, _) => _ctx.SetEnableLogging(chkLog.Checked);

        var chkClearExit = new PanelCheck
        {
            Text = "Очищать лог при выходе",
            Checked = _ctx.ClearLogOnExit,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, S(6)),
        };
        chkClearExit.CheckedChanged += (_, _) => _ctx.SetClearLogOnExit(chkClearExit.Checked);

        var logRow1 = MakeTwoColRow();
        var btnCopyLog = MakeBtn("Скопировать лог", UiColors.Button, Color.White);
        btnCopyLog.Click += (_, _) =>
        {
            _ctx.CopyLogToClipboard(quiet: true);
            SetNote("Лог скопирован в буфер обмена");
        };
        var btnCopyDiag = MakeBtn("Скопировать диагностику", UiColors.Button, Color.White);
        btnCopyDiag.Click += (_, _) =>
        {
            _ctx.CopyDiagnosticsToClipboard(quiet: true);
            SetNote("Диагностика скопирована в буфер обмена");
        };
        logRow1.Controls.Add(btnCopyLog, 0, 0);
        logRow1.Controls.Add(btnCopyDiag, 1, 0);

        var logRow2 = MakeTwoColRow();
        var btnOpenLog = MakeBtn("Открыть лог", UiColors.Button, Color.White);
        btnOpenLog.Click += (_, _) => _ctx.OpenPath(_ctx.LogPath);
        var btnClearLog = MakeBtn("Очистить лог", UiColors.Button, Color.White);
        btnClearLog.Click += (_, _) =>
        {
            _ctx.ClearLog();
            SetNote("Лог очищен");
        };
        logRow2.Controls.Add(btnOpenLog, 0, 0);
        logRow2.Controls.Add(btnClearLog, 1, 0);

        var logRow3 = MakeTwoColRow();
        var btnOpenFolder = MakeBtn("Папка программы", UiColors.Button, Color.White);
        btnOpenFolder.Click += (_, _) => _ctx.OpenPath(_ctx.AppDir);
        var btnOpenJson = MakeBtn("Файл settings.json", UiColors.Button, Color.White);
        btnOpenJson.Click += (_, _) => _ctx.OpenPath(_ctx.SettingsPath);
        logRow3.Controls.Add(btnOpenFolder, 0, 0);
        logRow3.Controls.Add(btnOpenJson, 1, 0);

        logCard.Controls.Add(chkLog, 0, 1);
        logCard.Controls.Add(chkClearExit, 0, 2);
        logCard.Controls.Add(logRow1, 0, 3);
        logCard.Controls.Add(logRow2, 0, 4);
        logCard.Controls.Add(logRow3, 0, 5);
        root.Controls.Add(logCard, 0, 1);

        // --- 3. Иконка в трее ---
        var iconCard = MakeCard("ИКОНКА В ТРЕЕ");
        var iconRow = MakeTwoColRow();
        var btnChangeIcon = MakeBtn("Сменить иконку (.ico)…", UiColors.Button, Color.White);
        btnChangeIcon.Click += (_, _) => _ctx.ChangeIcon(this);
        var btnResetIcon = MakeBtn("Сбросить иконку", UiColors.Button, Color.White);
        btnResetIcon.Click += (_, _) =>
        {
            _ctx.ResetIcon();
            SetNote("Иконка сброшена на стандартную");
        };
        iconRow.Controls.Add(btnChangeIcon, 0, 0);
        iconRow.Controls.Add(btnResetIcon, 1, 0);
        iconCard.Controls.Add(iconRow, 0, 1);
        root.Controls.Add(iconCard, 0, 2);

        // --- 4. Компоненты и обслуживание ---
        var toolsCard = MakeCard("КОМПОНЕНТЫ И ОБСЛУЖИВАНИЕ");
        var btnUpdateTools = MakeBtn(
            _ctx.ToolsReady ? "Обновить yt-dlp / mpv" : "Скачать компоненты",
            UiColors.Button,
            Color.White
        );
        btnUpdateTools.Margin = new Padding(S(2), S(2), S(2), S(4));
        btnUpdateTools.Click += (_, _) =>
        {
            bool autoPlay = !_ctx.ToolsReady;
            Close();
            _ctx.StartToolsDownload(autoPlayAfter: autoPlay);
        };

        var dangerRow = MakeTwoColRow();
        var btnReinstall = MakeBtn("Полная переустановка…", UiColors.Button, Color.White);
        btnReinstall.Click += async (_, _) =>
        {
            Close();
            await _ctx.StartFullReinstallAsync();
        };
        var btnUninstall = MakeBtn("Удалить все данные…", UiColors.Danger, Color.White);
        btnUninstall.Click += (_, _) =>
        {
            Close();
            _ctx.UninstallAndSelfDestruct();
        };
        dangerRow.Controls.Add(btnReinstall, 0, 0);
        dangerRow.Controls.Add(btnUninstall, 1, 0);

        toolsCard.Controls.Add(btnUpdateTools, 0, 1);
        toolsCard.Controls.Add(dangerRow, 0, 2);
        root.Controls.Add(toolsCard, 0, 3);

        // --- Нижняя строка: статус и закрытие ---
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, S(4), 0, 0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _lblStatus = new Label
        {
            Text = "Версия " + AppDefaults.Version,
            ForeColor = UiColors.Muted,
            Font = UiFonts.Muted,
            AutoSize = false,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, S(8), 0),
        };

        var btnClose = MakeBtn("Закрыть", UiColors.Card, Color.White);
        btnClose.Dock = DockStyle.None;
        btnClose.Width = S(96);
        btnClose.DialogResult = DialogResult.Cancel;

        footer.Controls.Add(_lblStatus, 0, 0);
        footer.Controls.Add(btnClose, 1, 0);
        root.Controls.Add(footer, 0, 4);

        Controls.Add(root);
        CancelButton = btnClose;
    }

    private static TableLayoutPanel MakeCard(string title)
    {
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Card,
            Padding = new Padding(S(8)),
            Margin = new Padding(0, 0, 0, S(8)),
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        card.Controls.Add(
            new Label
            {
                Text = title,
                ForeColor = UiColors.Muted,
                Font = UiFonts.Section,
                AutoSize = true,
                Margin = new Padding(S(2), 0, 0, S(6)),
            },
            0,
            0
        );
        return card;
    }

    private static TableLayoutPanel MakeTwoColRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, S(2)),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        return row;
    }

    private static FitButton MakeBtn(string text, Color back, Color fore) =>
        new FitButton
        {
            Text = text,
            Font = UiFonts.ButtonSmall,
            BackColor = back,
            ForeColor = fore,
            Dock = DockStyle.Fill,
            Height = S(30),
            Margin = new Padding(S(2)),
        };

    private void SetNote(string text)
    {
        if (!IsDisposed)
            _lblStatus.Text = text;
    }

    private void DoExport()
    {
        try
        {
            if (_ctx.ExportBackupWithDialog(this))
                SetNote("Избранное, плейлисты и темы сохранены в JSON");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Ошибка экспорта: " + ex.Message, "Lofi Fireplace");
        }
    }

    private void DoImport()
    {
        try
        {
            var summary = _ctx.ImportBackupWithDialog(this);
            if (summary != null)
                SetNote(summary);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Ошибка импорта: " + ex.Message, "Lofi Fireplace");
        }
    }
}
