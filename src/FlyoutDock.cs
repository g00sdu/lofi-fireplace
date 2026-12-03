using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>
/// Раскладка боковых панелей (Избранное / Очередь) и drag-and-drop внутри FlyoutForm.
/// Окно заранее получает максимальную ширину; неиспользуемые области отсекаются через Region,
/// поэтому переключение панелей не вызывает мерцания и артефактов изменения Bounds.
/// </summary>
internal sealed partial class FlyoutForm
{
    private TableLayoutPanel _main = null!;

    private sealed class BufferedPanel : Panel
    {
        internal BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    private readonly Panel _viewport = new BufferedPanel { AutoScroll = false };
    private readonly Panel _strip = new BufferedPanel { Location = Point.Empty };
    private readonly Panel _favRule = new Panel
    {
        Visible = false,
        BackColor = Color.FromArgb(76, 66, 61),
    };
    private readonly Panel _queueRule = new Panel
    {
        Visible = false,
        BackColor = Color.FromArgb(76, 66, 61),
    };
    private readonly HScrollBar _across = new HScrollBar
    {
        Visible = false,
        TabStop = true,
        AccessibleName = "Прокрутка панелей",
    };
    private readonly VScrollBar _downBar = new VScrollBar
    {
        Visible = false,
        TabStop = true,
        AccessibleName = "Прокрутка по высоте",
    };

    private Rectangle _mask;
    private int _contentHeight;
    private Point? _anchor;
    private Rectangle _workArea;

    private LibraryPane? _queuePane;
    private LibraryPane? _favPane;
    private bool _queueOpen;
    private bool _favOpen;
    private bool _arranging;
    private bool _busy;
    private int _hold;
    private int _mainWidth;
    private LibraryPane? _movingFrom;
    private FavoriteTrack? _moving;
    private readonly string _dragFormat = "Lofi.Track." + Guid.NewGuid().ToString("N");

    private readonly Stopwatch _clicks = Stopwatch.StartNew();
    private long _lastTransport = -1000;
    private bool _libraryPending;

    internal void PlaceAtTray(Point cursor)
    {
        _workArea = Screen.FromPoint(cursor).WorkingArea;
        _anchor = new Point(
            Math.Min(_workArea.Right, cursor.X + (_mainWidth + Padding.Horizontal) / 2),
            cursor.Y - UiKit.S(8)
        );
        Arrange();
    }

    internal void Safe(Action a)
    {
        if (IsDisposed || Disposing || _busy)
            return;
        _hold++;
        try
        {
            a();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
        finally
        {
            _hold--;
        }
    }

    internal async Task Command(Func<Task> action)
    {
        if (IsDisposed || Disposing || _busy)
            return;
        _hold++;
        _busy = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Report(ex);
        }
        finally
        {
            _busy = false;
            _hold--;
            if (!IsDisposed && !Disposing)
                OnStateChanged();
        }
    }

    internal Task Transport(Func<Task> action)
    {
        long now = _clicks.ElapsedMilliseconds;
        if (_busy || now - _lastTransport < 220)
            return Task.CompletedTask;
        _lastTransport = now;
        return Command(action);
    }

    private void Report(Exception ex)
    {
        _context.Log("Панель: " + ex.Message);
        if (!IsDisposed)
            MessageBox.Show(
                this,
                ex.Message,
                "Lofi Fireplace",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
    }

    private void EnsurePanes()
    {
        if (_favPane == null)
        {
            _favPane = new LibraryPane(this, _context, true) { Visible = false };
            _strip.Controls.Add(_favPane);
        }
        if (_queuePane == null)
        {
            _queuePane = new LibraryPane(this, _context, false) { Visible = false };
            _strip.Controls.Add(_queuePane);
        }
    }

    private void SetPane(bool fav, bool open)
    {
        if (fav)
            _favOpen = open;
        else
            _queueOpen = open;
        ApplyWings(true);
        RefreshLibraries();
        UpdateHighlights();
        _context.SavePanes(_queueOpen, _favOpen);
    }

    internal void OpenQueue() => SetPane(false, true);

    private void RefreshLibraries()
    {
        if (_libraryPending || !IsHandleCreated || Disposing || IsDisposed)
            return;
        _libraryPending = true;
        BeginInvoke(
            (Action)(
                () =>
                {
                    _libraryPending = false;
                    if (Disposing || IsDisposed)
                        return;
                    if (_queueOpen)
                        _queuePane?.Reload();
                    if (_favOpen)
                        _favPane?.Reload();
                }
            )
        );
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Arrange();
    }

    private void Arrange()
    {
        if (_arranging || !_anchor.HasValue || _favPane == null || _queuePane == null)
            return;

        int gap = UiKit.S(9);
        _contentHeight = Math.Max(
            UiKit.S(330),
            _main.GetPreferredSize(new Size(_mainWidth, 0)).Height
        );
        var max = DockGeometry.Plan(
            _mainWidth,
            _favPane.NaturalWidth,
            _queuePane.NaturalWidth,
            _contentHeight,
            gap
        );

        int h = _contentHeight + Padding.Vertical;
        int w = max.Width + Padding.Horizontal;
        bool v = h > _workArea.Height;
        bool x = w + (v ? SystemInformation.VerticalScrollBarWidth : 0) > _workArea.Width;
        v |= h + (x ? SystemInformation.HorizontalScrollBarHeight : 0) > _workArea.Height;
        if (v)
            w += SystemInformation.VerticalScrollBarWidth;
        if (x)
            h += SystemInformation.HorizontalScrollBarHeight;

        var frame = DockGeometry.Window(_workArea, _anchor.Value, w, h);
        if (Bounds != frame)
            Bounds = frame;
        ApplyWings(true);
    }

    private static int Configure(ScrollBar bar, int length, int page, int value)
    {
        page = Math.Max(1, page);
        int limit = Math.Max(0, length - page);
        bar.Maximum = Math.Max(0, length - 1);
        bar.LargeChange = page;
        bar.SmallChange = Math.Max(1, page / 8);
        bar.Value = Math.Max(0, Math.Min(limit, value));
        return bar.Value;
    }

    private void ApplyWings(bool resetX)
    {
        if (_arranging || _contentHeight <= 0 || _queuePane == null || _favPane == null)
            return;
        _arranging = true;
        try
        {
            int gap = UiKit.S(9);
            var g = DockGeometry.Plan(
                _mainWidth,
                _favOpen ? _favPane.NaturalWidth : 0,
                _queueOpen ? _queuePane.NaturalWidth : 0,
                _contentHeight,
                gap
            );
            int sw = SystemInformation.VerticalScrollBarWidth;
            int sh = SystemInformation.HorizontalScrollBarHeight;
            int cw = Math.Max(1, ClientSize.Width - Padding.Horizontal);
            int ch = Math.Max(1, ClientSize.Height - Padding.Vertical);

            bool possibleH =
                _mainWidth + _queuePane.NaturalWidth + _favPane.NaturalWidth + 2 * gap > cw
                || (
                    _contentHeight > ch
                    && _mainWidth + _queuePane.NaturalWidth + _favPane.NaturalWidth + 2 * gap
                        > cw - sw
                );
            int right = cw - ((_contentHeight > ch - (possibleH ? sh : 0)) ? sw : 0);
            right = Math.Max(1, right);
            bool x = g.Width > right;
            int height = Math.Max(1, Math.Min(_contentHeight, ch - (x ? sh : 0)));
            bool v = _contentHeight > height;

            int sx = Configure(_across, g.Width, right, resetX ? int.MaxValue : _across.Value);
            int sy = Configure(_downBar, _contentHeight, height, _downBar.Value);
            int dx = Math.Max(0, right - g.Width) - sx;
            int left = Math.Max(0, right - g.Width);

            var clip = new Rectangle(
                left,
                0,
                ClientSize.Width - left,
                Math.Min(ClientSize.Height, height + Padding.Vertical + (x ? sh : 0))
            );

            if (!_favOpen || _favPane.Left != g.Favorites.X + dx)
                _favPane.Visible = false;
            if (!_queueOpen)
                _queuePane.Visible = false;

            _viewport.SetBounds(Padding.Left, Padding.Top, right, height);
            _strip.Bounds = _viewport.ClientRectangle;

            void Place(Control c, Rectangle r)
            {
                r.Offset(dx, -sy);
                if (c.Bounds != r)
                    c.Bounds = r;
            }
            Place(_main, g.Player);
            if (_favOpen)
                Place(_favPane, g.Favorites);
            if (_queueOpen)
                Place(_queuePane, g.Queue);

            void PlaceRule(Panel rule, Rectangle pane)
            {
                if (!pane.IsEmpty)
                    rule.SetBounds(pane.Right + dx + gap / 2, 0, 1, height);
                rule.Visible = !pane.IsEmpty;
            }
            PlaceRule(_favRule, g.Favorites);
            PlaceRule(_queueRule, g.Queue);

            if (x)
                _across.SetBounds(Padding.Left, _viewport.Bottom, right, sh);
            if (v)
                _downBar.SetBounds(_viewport.Right, Padding.Top, sw, height);
            _across.Visible = x;
            _downBar.Visible = v;
            _favPane.Visible = _favOpen;
            _queuePane.Visible = _queueOpen;

            if (clip != _mask)
            {
                _mask = clip;
                var oldRegion = Region;
                Region = new Region(_mask);
                oldRegion?.Dispose();
                Invalidate();
            }
        }
        finally
        {
            _arranging = false;
        }
    }

    internal void DragTrack(LibraryPane from, FavoriteTrack t, Control list)
    {
        if (_busy || _moving != null)
            return;
        _movingFrom = from;
        _moving = t;
        _hold++;
        try
        {
            var data = new DataObject();
            data.SetData(_dragFormat, false, "track");
            list.DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
        finally
        {
            _moving = null;
            _movingFrom = null;
            _hold--;
        }
    }

    internal DragDropEffects DragEffect(DragEventArgs e, bool playlists) =>
        !_busy
        && !playlists
        && _moving != null
        && e.Data?.GetDataPresent(_dragFormat, false) == true
            ? ((e.KeyState & 8) != 0 ? DragDropEffects.Copy : DragDropEffects.Move)
            : DragDropEffects.None;

    internal void DropTrack(LibraryPane to, int gap, DragEventArgs e)
    {
        if (_moving == null || _movingFrom == null || DragEffect(e, false) == DragDropEffects.None)
            return;
        bool ok = _context.Transfer(
            _moving,
            _movingFrom.Favorites,
            to.Favorites,
            gap,
            (e.KeyState & 8) != 0
        );
        to.Say(ok ? "Список обновлён" : "Без изменений · проверьте дубликат");
    }
}
