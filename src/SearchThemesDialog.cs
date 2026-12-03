using System;
using System.Drawing;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>
/// Менеджер пресетов тем поиска (открывается из ЛКМ-панели и ПКМ-меню).
/// Позволяет создавать, редактировать, удалять и активировать темы, а также
/// выполнять единый экспорт/импорт кастомных тем и избранного.
/// </summary>
internal sealed class SearchThemesDialog : Form
{
    private readonly TrayAppContext _ctx;
    private readonly ListBox _list;
    private readonly TextBox _txtName;
    private readonly TextBox _txtQueries;
    private readonly Label _lblCount;
    private readonly Label _lblStatus;
    private readonly FitButton _btnDelete;
    private readonly FitButton _btnSelect;

    private string? _editingThemeId;
    private bool _creatingNew;
    private bool _suppressSelection;

    private static int S(int px) => UiKit.S(px);

    internal SearchThemesDialog(TrayAppContext ctx)
    {
        _ctx = ctx;

        Text = "Темы поиска — Lofi Fireplace";
        Font = UiFonts.Form;
        BackColor = UiColors.Background;
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        ClientSize = new Size(S(640), S(430));
        Padding = new Padding(S(12));

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = UiColors.Background,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // --- Левая колонка: список тем ---
        var leftCard = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = UiColors.Card,
            Padding = new Padding(S(8)),
            Margin = new Padding(0, 0, S(8), S(8)),
        };
        leftCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        leftCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        leftCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        leftCard.Controls.Add(
            new Label
            {
                Text = "ПРЕСЕТЫ ТЕМ",
                ForeColor = UiColors.Muted,
                Font = UiFonts.Section,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, S(6)),
            },
            0,
            0
        );

        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = UiColors.Input,
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = Math.Max(S(28), UiFonts.Form.Height + S(10)),
            IntegralHeight = false,
            Margin = new Padding(0, 0, 0, S(8)),
        };
        _list.DrawItem += DrawThemeItem;
        _list.SelectedIndexChanged += (_, _) => OnThemeSelectionChanged();
        _list.DoubleClick += (_, _) => ActivateSelectedTheme();
        leftCard.Controls.Add(_list, 0, 1);

        var leftButtons = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            Margin = Padding.Empty,
        };
        leftButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        leftButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var btnNew = MakeBtn("+ Новая", UiColors.Button, Color.White);
        btnNew.Click += (_, _) => BeginCreateTheme();

        _btnDelete = MakeBtn("Удалить", UiColors.Danger, Color.White);
        _btnDelete.Click += (_, _) => DeleteSelectedTheme();

        _btnSelect = MakeBtn("Выбрать для поиска", UiColors.Accent, Color.Black);
        _btnSelect.FlatAppearance.MouseOverBackColor = UiColors.AccentHover;
        _btnSelect.Click += (_, _) => ActivateSelectedTheme();

        leftButtons.Controls.Add(btnNew, 0, 0);
        leftButtons.Controls.Add(_btnDelete, 1, 0);
        leftButtons.Controls.Add(_btnSelect, 0, 1);
        leftButtons.SetColumnSpan(_btnSelect, 2);
        leftCard.Controls.Add(leftButtons, 0, 2);

        // --- Правая колонка: редактор темы ---
        var rightCard = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = UiColors.Card,
            Padding = new Padding(S(10)),
            Margin = new Padding(0, 0, 0, S(8)),
        };
        rightCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        rightCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        rightCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        rightCard.Controls.Add(
            new Label
            {
                Text = "НАЗВАНИЕ ТЕМЫ",
                ForeColor = UiColors.Muted,
                Font = UiFonts.Section,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, S(4)),
            },
            0,
            0
        );

        _txtName = new TextBox
        {
            Dock = DockStyle.Top,
            BackColor = UiColors.Input,
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, S(10)),
        };
        rightCard.Controls.Add(_txtName, 0, 1);

        rightCard.Controls.Add(
            new Label
            {
                Text = "ЗАПРОСЫ ЧЕРЕЗ ЗАПЯТУЮ",
                ForeColor = UiColors.Muted,
                Font = UiFonts.Section,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, S(4)),
            },
            0,
            2
        );

        _txtQueries = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = false,
            BackColor = UiColors.Input,
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, S(6)),
        };
        _txtQueries.TextChanged += (_, _) => UpdateQueryCounter();
        rightCard.Controls.Add(_txtQueries, 0, 3);

        _lblCount = new Label
        {
            Text = "Запросов: 0",
            ForeColor = UiColors.Muted,
            Font = UiFonts.Muted,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, S(8)),
        };
        rightCard.Controls.Add(_lblCount, 0, 4);

        var editorButtons = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = Padding.Empty,
        };
        editorButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        editorButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var btnSave = MakeBtn("Сохранить", UiColors.Button, Color.White);
        btnSave.Click += (_, _) => SaveEditor(activate: false);

        var btnSaveActive = MakeBtn("Сохранить и выбрать", UiColors.Accent, Color.Black);
        btnSaveActive.FlatAppearance.MouseOverBackColor = UiColors.AccentHover;
        btnSaveActive.Click += (_, _) => SaveEditor(activate: true);

        editorButtons.Controls.Add(btnSave, 0, 0);
        editorButtons.Controls.Add(btnSaveActive, 1, 0);
        rightCard.Controls.Add(editorButtons, 0, 5);

        // --- Нижняя панель: статус + единый экспорт/импорт + закрытие ---
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            Margin = Padding.Empty,
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _lblStatus = new Label
        {
            Text = "Двойной щелчок по теме — выбрать активной",
            ForeColor = UiColors.Muted,
            Font = UiFonts.Muted,
            AutoSize = false,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, S(8), 0),
        };

        var btnImport = MakeBtn("Импорт…", UiColors.Button, Color.White);
        btnImport.Width = S(92);
        btnImport.Click += (_, _) => DoImport();

        var btnExport = MakeBtn("Экспорт…", UiColors.Button, Color.White);
        btnExport.Width = S(96);
        btnExport.Click += (_, _) => DoExport();

        var btnClose = MakeBtn("Закрыть", UiColors.Card, Color.White);
        btnClose.Width = S(92);
        btnClose.DialogResult = DialogResult.Cancel;

        footer.Controls.Add(_lblStatus, 0, 0);
        footer.Controls.Add(btnImport, 1, 0);
        footer.Controls.Add(btnExport, 2, 0);
        footer.Controls.Add(btnClose, 3, 0);

        root.Controls.Add(leftCard, 0, 0);
        root.Controls.Add(rightCard, 1, 0);
        root.Controls.Add(footer, 0, 1);
        root.SetColumnSpan(footer, 2);
        Controls.Add(root);

        CancelButton = btnClose;
        ReloadList(_ctx.ActiveSearchTheme.Id);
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

    private void ReloadList(string? selectId)
    {
        _suppressSelection = true;
        try
        {
            _list.Items.Clear();
            int targetIndex = 0;
            var themes = _ctx.SearchThemes;
            for (int i = 0; i < themes.Count; i++)
            {
                _list.Items.Add(themes[i]);
                if (
                    selectId != null
                    && string.Equals(themes[i].Id, selectId, StringComparison.OrdinalIgnoreCase)
                )
                    targetIndex = i;
            }
            if (_list.Items.Count > 0)
                _list.SelectedIndex = targetIndex;
        }
        finally
        {
            _suppressSelection = false;
        }

        _creatingNew = false;
        LoadSelectedIntoEditor();
        UpdateButtonsState();
        _list.Invalidate();
    }

    private void OnThemeSelectionChanged()
    {
        if (_suppressSelection)
            return;
        _creatingNew = false;
        LoadSelectedIntoEditor();
        UpdateButtonsState();
    }

    private void LoadSelectedIntoEditor()
    {
        if (_list.SelectedItem is SearchTheme t)
        {
            _editingThemeId = t.Id;
            _txtName.Text = t.Name;
            _txtQueries.Text = t.Queries;
        }
        else
        {
            _editingThemeId = null;
            _txtName.Text = "";
            _txtQueries.Text = "";
        }
        UpdateQueryCounter();
    }

    private void UpdateQueryCounter()
    {
        int count = SearchThemeStore.ParseQueries(_txtQueries.Text).Length;
        _lblCount.Text = "Запросов: " + count;
    }

    private void UpdateButtonsState()
    {
        bool hasSelection = _list.SelectedItem is SearchTheme;
        _btnDelete.Enabled = hasSelection && _ctx.SearchThemes.Count > 1;
        _btnSelect.Enabled = hasSelection;
    }

    private void BeginCreateTheme()
    {
        _creatingNew = true;
        _editingThemeId = null;
        _suppressSelection = true;
        _list.ClearSelected();
        _suppressSelection = false;
        _txtName.Text = "";
        _txtQueries.Text = "";
        UpdateQueryCounter();
        UpdateButtonsState();
        _lblStatus.Text = "Введите название новой темы и запросы через запятую";
        _txtName.Focus();
    }

    private void SaveEditor(bool activate)
    {
        try
        {
            string name = _txtName.Text.Trim();
            string queries = _txtQueries.Text.Trim();

            if (_creatingNew || string.IsNullOrEmpty(_editingThemeId))
            {
                var created = _ctx.AddSearchTheme(name, queries, activate);
                ReloadList(created.Id);
                _lblStatus.Text = activate
                    ? $"Тема «{created.Name}» создана и выбрана"
                    : $"Тема «{created.Name}» создана";
            }
            else
            {
                _ctx.UpdateSearchTheme(_editingThemeId!, name, queries);
                if (activate)
                    _ctx.SelectSearchTheme(_editingThemeId!);
                ReloadList(_editingThemeId);
                _lblStatus.Text = activate
                    ? $"Тема «{name}» сохранена и выбрана"
                    : $"Тема «{name}» сохранена";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                ex.Message,
                "Темы поиска",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
        }
    }

    private void ActivateSelectedTheme()
    {
        if (_list.SelectedItem is not SearchTheme t)
            return;
        if (_ctx.SelectSearchTheme(t.Id))
        {
            _list.Invalidate();
            _lblStatus.Text = $"Активная тема для поиска: «{t.Name}»";
        }
    }

    private void DeleteSelectedTheme()
    {
        if (_list.SelectedItem is not SearchTheme t)
            return;
        if (_ctx.SearchThemes.Count <= 1)
        {
            _lblStatus.Text = "Нельзя удалить последнюю тему";
            return;
        }
        if (
            MessageBox.Show(
                this,
                $"Удалить тему «{t.Name}»?",
                "Удаление темы",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2
            ) != DialogResult.Yes
        )
            return;

        if (_ctx.DeleteSearchTheme(t.Id))
        {
            ReloadList(_ctx.ActiveSearchTheme.Id);
            _lblStatus.Text = "Тема удалена";
        }
    }

    private void DoExport()
    {
        try
        {
            if (_ctx.ExportBackupWithDialog(this))
                _lblStatus.Text = "Избранное и кастомные темы сохранены в JSON";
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
            {
                ReloadList(_ctx.ActiveSearchTheme.Id);
                _lblStatus.Text = summary;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Ошибка импорта: " + ex.Message, "Lofi Fireplace");
        }
    }

    private void DrawThemeItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count)
            return;
        var theme = (SearchTheme)_list.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool active = string.Equals(
            theme.Id,
            _ctx.ActiveSearchTheme.Id,
            StringComparison.OrdinalIgnoreCase
        );

        Color bg = selected ? Color.FromArgb(78, 56, 40) : UiColors.Input;
        using (var brush = new SolidBrush(bg))
            e.Graphics.FillRectangle(brush, e.Bounds);

        int pad = S(6);
        int dotArea = S(16);
        if (active)
        {
            TextRenderer.DrawText(
                e.Graphics,
                "●",
                UiFonts.Form,
                new Rectangle(e.Bounds.Left + pad, e.Bounds.Top, dotArea, e.Bounds.Height),
                UiColors.Accent,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding
            );
        }

        var textRect = new Rectangle(
            e.Bounds.Left + pad + dotArea,
            e.Bounds.Top,
            Math.Max(10, e.Bounds.Width - pad * 2 - dotArea),
            e.Bounds.Height
        );
        TextRenderer.DrawText(
            e.Graphics,
            theme.Name,
            active ? UiFonts.Status : UiFonts.Form,
            textRect,
            active ? UiColors.Accent : Color.White,
            TextFormatFlags.VerticalCenter
                | TextFormatFlags.Left
                | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix
        );
    }
}
