using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Выдвижная боковая панель очереди или избранного (с поиском, drag-and-drop и плейлистами).</summary>
internal sealed class LibraryPane : UserControl
{
    private readonly FlyoutForm _host;
    private readonly TrayAppContext _ctx;
    internal readonly bool Favorites;
    private readonly TrackCanvas _list = new TrackCanvas();
    private readonly TextBox _filter = new TextBox();
    private readonly Label _note = new Label();
    private readonly Label _count = new Label();
    private readonly ContextMenuStrip _menu = new ContextMenuStrip();

    private bool _playlists;
    private Point _down;
    private LibraryRow? _pressed;
    private int _dropAt = -1;

    private bool Playlists => Favorites && _playlists;
    private LibraryRow? Selected => _list.Selected;
    internal int NaturalWidth { get; private set; }

    private static int S(int n) => UiKit.S(n);

    internal LibraryPane(FlyoutForm host, TrayAppContext ctx, bool favorites)
    {
        _host = host;
        _ctx = ctx;
        Favorites = favorites;

        BackColor = UiColors.Card;
        ForeColor = Color.White;
        Font = UiFonts.Form;
        Padding = new Padding(S(10));
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        NaturalWidth = S(262);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 8,
            Margin = Padding.Empty,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 8; i++)
            grid.RowStyles.Add(
                i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize)
            );
        Controls.Add(grid);

        var heading = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Top,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, S(5)),
        };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.Controls.Add(
            new Label
            {
                AutoSize = true,
                Font = UiFonts.Logo,
                Text = favorites ? "Избранное" : "Очередь",
                Margin = Padding.Empty,
            },
            0,
            0
        );
        _count.AutoSize = true;
        _count.Anchor = AnchorStyles.Right;
        _count.ForeColor = UiColors.Accent;
        heading.Controls.Add(_count, 1, 0);
        grid.Controls.Add(heading, 0, 0);

        if (favorites)
        {
            var tabs = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Margin = new Padding(0, S(2), 0, S(6)),
            };
            FitButton MakeTab(string caption, int col)
            {
                tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                var b = new FitButton
                {
                    Text = caption,
                    Font = UiFonts.ButtonSmall,
                    Dock = DockStyle.Fill,
                    Height = Math.Max(S(28), Font.Height + S(10)),
                    Margin = new Padding(1),
                };
                tabs.Controls.Add(b, col, 0);
                return b;
            }
            var tracksTab = MakeTab("Треки", 0);
            var plsTab = MakeTab("Плейлисты", 1);

            void SelectTab(bool pl)
            {
                _playlists = pl;
                _ctx.FavoriteViewPlaylists = pl;
                tracksTab.BackColor = pl ? UiColors.Button : UiColors.Accent;
                plsTab.BackColor = pl ? UiColors.Accent : UiColors.Button;
                tracksTab.ForeColor = pl ? Color.White : Color.Black;
                plsTab.ForeColor = pl ? Color.Black : Color.White;
                tracksTab.FlatAppearance.MouseOverBackColor = pl
                    ? UiColors.ButtonHover
                    : UiColors.Accent;
                plsTab.FlatAppearance.MouseOverBackColor = pl
                    ? UiColors.Accent
                    : UiColors.ButtonHover;
                Reload();
            }

            tracksTab.Click += (_, _) => _host.Safe(() => SelectTab(false));
            plsTab.Click += (_, _) => _host.Safe(() => SelectTab(true));
            grid.Controls.Add(tabs, 0, 1);
            SelectTab(_ctx.FavoriteViewPlaylists);
        }
        else
        {
            grid.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    Text = "Порядок воспроизведения",
                    ForeColor = UiColors.Muted,
                    Margin = new Padding(0, S(5), 0, S(8)),
                },
                0,
                1
            );
        }

        var search = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, S(3), 0, S(8)),
        };
        search.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        search.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        search.Controls.Add(
            new Label
            {
                Text = "Поиск",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, S(8), 0),
            },
            0,
            0
        );
        _filter.AccessibleName = "Фильтр по названию или ссылке";
        _filter.BackColor = UiColors.Input;
        _filter.ForeColor = Color.White;
        _filter.BorderStyle = BorderStyle.FixedSingle;
        _filter.Dock = DockStyle.Fill;
        _filter.Margin = Padding.Empty;
        search.Controls.Add(_filter, 1, 0);
        grid.Controls.Add(search, 0, 2);

        _list.Dock = DockStyle.Fill;
        _list.Margin = Padding.Empty;
        _list.AllowDrop = true;
        _list.AccessibleName = favorites ? "Список избранного" : "Список очереди";
        grid.Controls.Add(_list, 0, 3);

        _note.AutoSize = true;
        _note.Dock = DockStyle.Top;
        _note.ForeColor = UiColors.Muted;
        _note.Margin = new Padding(0, S(7), 0, S(7));
        grid.Controls.Add(_note, 0, 4);

        var buttons = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            Margin = Padding.Empty,
        };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.Controls.Add(buttons, 0, 5);

        int btnSlot = 0;
        FitButton AddBtn(string text, Func<Task> action, bool spanTwo = false)
        {
            int col = spanTwo ? 0 : btnSlot % 2;
            int row = btnSlot / 2;
            btnSlot += spanTwo ? 2 : 1;

            int minW = spanTwo
                ? TextRenderer.MeasureText(text, Font).Width + S(24) + Padding.Horizontal
                : 2 * (TextRenderer.MeasureText(text, Font).Width + S(18))
                    + Padding.Horizontal
                    + S(6);
            NaturalWidth = Math.Max(NaturalWidth, minW);

            var b = new FitButton
            {
                Text = text,
                Font = Font,
                Dock = DockStyle.Fill,
                Height = Math.Max(S(29), Font.Height + S(10)),
                BackColor = UiColors.Button,
                ForeColor = Color.White,
                Margin = new Padding(S(1)),
                TabStop = true,
            };
            buttons.Controls.Add(b, col, row);
            if (spanTwo)
                buttons.SetColumnSpan(b, 2);
            b.Click += async (_, _) => await _host.Command(action);
            return b;
        }

        AddBtn("Играть", Play);
        AddBtn("+ Ссылка", Add);
        AddBtn("Удалить", () => Sync(Remove));
        if (favorites)
        {
            AddBtn("Переименовать", () => Sync(Rename));
            AddBtn("Импорт…", () => Sync(Import));
            AddBtn("Экспорт…", () => Sync(Export));
            AddBtn("Создать плейлист", () => Sync(CreatePlaylistFromFavorites), spanTwo: true);
        }
        else
        {
            AddBtn("Очистить очередь", () => Sync(ClearQueueConfirm));
            AddBtn("↑ Выше", () => Sync(() => MoveRow(-1)));
            AddBtn("↓ Ниже", () => Sync(() => MoveRow(1)));
        }

        var repeat = new PanelCheck
        {
            Text = favorites ? "Повторять избранное" : "Повторять очередь",
            Checked = _ctx.ListRepeat(favorites),
            Dock = DockStyle.Fill,
            Margin = new Padding(0, S(4), 0, 0),
        };
        repeat.CheckedChanged += (_, _) => _ctx.SetListRepeat(favorites, repeat.Checked);
        grid.Controls.Add(repeat, 0, 6);

        grid.Controls.Add(
            new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Margin = new Padding(0, S(8), 0, 0),
                Text = "Перетаскивание — перенос. Ctrl — копия.",
                ForeColor = UiColors.Muted,
                TextAlign = ContentAlignment.MiddleLeft,
            },
            0,
            7
        );

        void AddMenuItem(string text, Action a) =>
            _menu.Items.Add(text, null, (_, _) => _host.Safe(a));

        AddMenuItem(
            "Скопировать ссылку",
            () =>
            {
                if (Selected != null && !string.IsNullOrEmpty(Selected.Url))
                    Clipboard.SetText(Selected.Url);
            }
        );
        AddMenuItem(
            "Скопировать название",
            () =>
            {
                if (Selected != null)
                    Clipboard.SetText(Selected.Title);
            }
        );
        AddMenuItem(
            "Открыть в браузере",
            () =>
            {
                if (MediaLinks.Valid(Selected?.Url))
                    Process.Start(new ProcessStartInfo(Selected!.Url) { UseShellExecute = true });
            }
        );
        AddMenuItem(
            "Скопировать в " + (favorites ? "очередь" : "избранное"),
            () =>
            {
                if (Selected?.Track is FavoriteTrack t)
                {
                    Say(
                        _ctx.Transfer(
                            t,
                            Favorites,
                            !Favorites,
                            Favorites ? _ctx.QueueItems.Count : _ctx.FavoriteTracks.Count,
                            true
                        )
                            ? "Скопировано"
                            : "Уже в избранном"
                    );
                }
                else if (Selected?.LocalPlaylist is LocalPlaylist pl)
                {
                    _ctx.AppendLocalPlaylistToQueue(pl);
                    Say($"Добавлено в очередь: {pl.Tracks.Count}");
                }
            }
        );
        if (!favorites)
            AddMenuItem("Очистить очередь…", ClearQueueConfirm);

        _list.ContextMenuStrip = _menu;
        _list.MouseDown += (_, e) =>
        {
            int i = _list.Hit(e.Location);
            if (i >= 0)
                _list.Selection = i;
            _down = e.Location;
            _pressed = e.Button == MouseButtons.Left && i >= 0 ? _list.Items[i] : null;
        };
        _list.MouseUp += (_, _) => _pressed = null;
        _list.MouseMove += (_, e) =>
        {
            if (_pressed == null || e.Button != MouseButtons.Left)
                return;
            var sz = SystemInformation.DragSize;
            if (
                new Rectangle(
                    _down.X - sz.Width / 2,
                    _down.Y - sz.Height / 2,
                    sz.Width,
                    sz.Height
                ).Contains(e.Location)
            )
                return;
            var row = _pressed;
            _pressed = null;
            if (row.Track == null)
                return;
            _host.DragTrack(this, row.Track, _list);
        };
        _list.DragOver += (_, e) =>
        {
            e.Effect = _host.DragEffect(e, Playlists);
            var p = _list.PointToClient(new Point(e.X, e.Y));
            int i = _list.Hit(p);
            _dropAt =
                i < 0
                    ? _list.Items.Count
                    : i + (p.Y > _list.RowBounds(i).Top + _list.RowBounds(i).Height / 2 ? 1 : 0);
            if (p.Y < S(16))
                _list.ScrollBy(-S(12));
            else if (p.Y > _list.Height - S(16))
                _list.ScrollBy(S(12));
            _list.DropGap = _dropAt;
            _list.Invalidate();
        };
        _list.DragEnter += (_, e) => e.Effect = _host.DragEffect(e, Playlists);
        _list.DragLeave += (_, _) =>
        {
            _dropAt = _list.DropGap = -1;
            _list.Invalidate();
        };
        _list.DragDrop += (_, e) =>
        {
            int gap =
                _dropAt >= 0 && _dropAt < _list.Items.Count
                    ? _list.Items[_dropAt].Index
                    : (Favorites ? _ctx.FavoriteTracks.Count : _ctx.QueueItems.Count);
            _dropAt = _list.DropGap = -1;
            if (!Playlists)
                _host.DropTrack(this, gap, e);
            _list.Invalidate();
        };
        _list.DoubleClick += async (_, _) => await _host.Command(Play);
        _list.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await _host.Command(Play);
            }
            else if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                _host.Safe(Remove);
            }
        };
        _filter.TextChanged += (_, _) => Reload();
        Reload();
    }

    private static Task Sync(Action a)
    {
        a();
        return Task.CompletedTask;
    }

    internal void Say(string s)
    {
        if (!IsDisposed)
            _note.Text = s;
    }

    internal void Reload()
    {
        if (IsDisposed)
            return;

        var rows = new List<LibraryRow>();
        string q = _filter.Text.Trim();
        int totalCount;

        if (Playlists)
        {
            int rowIdx = 0;
            foreach (var pl in _ctx.LocalPlaylists)
            {
                string title = $"♫ {pl.Name} ({pl.Tracks.Count})";
                if (title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    rows.Add(
                        new LibraryRow
                        {
                            LocalPlaylist = pl,
                            Title = title,
                            Url = "",
                            Index = rowIdx,
                        }
                    );
                }
                rowIdx++;
            }
            foreach (var url in _ctx.FavoritePlaylists)
            {
                if (url.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    rows.Add(
                        new LibraryRow
                        {
                            Title = url,
                            Url = url,
                            Index = rowIdx,
                        }
                    );
                }
                rowIdx++;
            }
            totalCount = _ctx.LocalPlaylists.Count + _ctx.FavoritePlaylists.Count;
        }
        else
        {
            var items = Favorites ? (IReadOnlyList<FavoriteTrack>)_ctx.FavoriteTracks : _ctx.QueueItems;
            totalCount = items.Count;
            for (int i = 0; i < totalCount; i++)
            {
                var track = items[i];
                if (
                    track.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || track.Url.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                )
                {
                    rows.Add(
                        new LibraryRow
                        {
                            Track = track,
                            Title = track.Title,
                            Url = track.Url,
                            Index = i,
                        }
                    );
                }
            }
        }

        bool changed = _list.Replace(rows, Favorites ? -1 : _ctx.QueueCurrentPlayingIndex);
        _count.Text = totalCount.ToString();
        if (changed || _note.Text.Length == 0)
            Say(
                rows.Count == 0
                    ? (q.Length == 0 ? "Пока нет записей" : "Совпадений нет")
                    : "Двойной щелчок — играть"
            );
    }

    private async Task Play()
    {
        var r = Selected;
        if (r == null)
            return;
        if (!_ctx.ToolsReady)
        {
            Say("Сначала установите компоненты");
            return;
        }
        if (Playlists)
        {
            if (r.LocalPlaylist != null)
                await _ctx.PlayLocalPlaylistAsync(r.LocalPlaylist);
            else if (!string.IsNullOrEmpty(r.Url))
                await _ctx.PlaySpecificPlaylistAsync(r.Url);
        }
        else if (Favorites && r.Track != null)
        {
            await _ctx.PlayFavoriteAsync(r.Track);
        }
        else if (r.Track != null)
        {
            int i = _ctx.QueueItems.ToList().IndexOf(r.Track);
            if (i >= 0)
                await _ctx.QueuePlayAtAsync(i);
        }
    }

    private async Task Add()
    {
        string url = "";
        if (
            InputBox.Show("Добавить ссылку", "Видео или плейлист YouTube:", ref url, _host)
            != DialogResult.OK
        )
            return;
        await _ctx.AddLibraryUrl(url.Trim(), Favorites);
    }

    private void Remove()
    {
        var r = Selected;
        if (r == null)
            return;
        if (!Favorites)
        {
            _ctx.QueueRemoveAt(r.Index);
            return;
        }
        if (Playlists)
        {
            if (r.LocalPlaylist != null)
            {
                _ctx.DeleteLocalPlaylist(r.LocalPlaylist);
                return;
            }
            _ctx.FavoritePlaylists.Remove(r.Url);
        }
        else if (r.Track != null)
        {
            _ctx.FavoriteTracks.Remove(r.Track);
        }
        _ctx.LibrarySaved();
    }

    private void Rename()
    {
        if (Selected?.LocalPlaylist is LocalPlaylist pl)
        {
            string plName = pl.Name;
            if (
                InputBox.Show("Название плейлиста", "Новое название плейлиста:", ref plName, _host)
                    == DialogResult.OK
                && plName.Trim().Length > 0
            )
                _ctx.RenameLocalPlaylist(pl, plName);
            return;
        }

        if (Selected?.Track is not FavoriteTrack t)
        {
            Say("Выберите трек или плейлист");
            return;
        }
        string text = t.Title;
        if (
            InputBox.Show("Название трека", "Новое название в избранном:", ref text, _host)
                == DialogResult.OK
            && text.Trim().Length > 0
        )
        {
            t.Title = text.Trim();
            _ctx.LibrarySaved();
        }
    }

    private void CreatePlaylistFromFavorites()
    {
        if (_ctx.FavoriteTracks.Count == 0)
        {
            Say("В избранном нет треков для плейлиста");
            return;
        }

        string name = "Мой плейлист";
        if (
            InputBox.Show(
                "Создать плейлист",
                $"Название плейлиста из всех избранных треков ({_ctx.FavoriteTracks.Count} шт.):",
                ref name,
                _host
            ) != DialogResult.OK
        )
            return;

        if (string.IsNullOrWhiteSpace(name))
        {
            Say("Введите название плейлиста");
            return;
        }

        var created = _ctx.CreateLocalPlaylistFromFavorites(name);
        Say($"Создан плейлист «{created.Name}» ({created.Tracks.Count})");
    }

    private void ClearQueueConfirm()
    {
        if (_ctx.QueueItems.Count == 0)
        {
            Say("Очередь уже пуста");
            return;
        }
        if (
            MessageBox.Show(
                _host,
                "Удалить все треки из очереди?",
                "Очередь",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2
            ) == DialogResult.Yes
        )
        {
            _ctx.QueueClearAll();
            Say("Очередь очищена");
        }
    }

    private void MoveRow(int step)
    {
        var r = Selected;
        if (r?.Track == null)
            return;
        int gap = r.Index + (step < 0 ? -1 : 2);
        _ctx.Transfer(r.Track, false, false, gap, false);
    }

    /// <summary>Единый экспорт: избранные треки, плейлисты и кастомные темы поиска.</summary>
    private void Export()
    {
        if (_ctx.ExportBackupWithDialog(_host))
            Say("Избранное, плейлисты и темы сохранены");
    }

    /// <summary>Единый импорт: избранные треки, плейлисты и кастомные темы (v1 и v2).</summary>
    private void Import()
    {
        var summary = _ctx.ImportBackupWithDialog(_host);
        if (summary != null)
            Say(summary);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _menu.Dispose();
        base.Dispose(disposing);
    }
}
