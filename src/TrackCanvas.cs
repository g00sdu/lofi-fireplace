using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Элемент списка библиотеки (трек, URL-плейлист или локальный плейлист).</summary>
internal sealed class LibraryRow
{
    internal FavoriteTrack? Track;
    internal LocalPlaylist? LocalPlaylist;
    internal int Index;
    internal string Title = "";
    internal string Url = "";

    internal bool SameItem(LibraryRow? other) =>
        other != null
        && (
            Track != null ? ReferenceEquals(Track, other.Track)
            : LocalPlaylist != null ? ReferenceEquals(LocalPlaylist, other.LocalPlaylist)
            : other.Track == null && other.LocalPlaylist == null && Url == other.Url
        );
}

/// <summary>
/// Виртуальный холст списка треков: переносит длинные строки без ограничений высоты ListBox
/// и не создаёт отдельный HWND на каждую строку.
/// </summary>
internal sealed class TrackCanvas : ScrollableControl
{
    internal List<LibraryRow> Items { get; private set; } = new List<LibraryRow>();

    // _starts[i] — верхняя координата строки i до прокрутки; последний элемент — общая высота.
    private int[] _starts = { 0 };
    private int _measuredWidth = -1;
    private int _selected = -1;
    private int _playing = -1;
    internal int DropGap = -1;

    private readonly StringFormat _format = new StringFormat
    {
        Trimming = StringTrimming.None,
        Alignment = StringAlignment.Near,
    };

    private int Gutter =>
        Math.Max(
            UiKit.S(30),
            TextRenderer.MeasureText(Math.Max(1, Items.Count).ToString(), Font).Width + UiKit.S(7)
        );

    private int TextWidth =>
        Math.Max(12, Width - SystemInformation.VerticalScrollBarWidth - Gutter - 2 * UiKit.S(8));

    internal int Selection
    {
        get => _selected;
        set
        {
            int n = value >= 0 && value < Items.Count ? value : -1;
            if (n != _selected)
            {
                _selected = n;
                Invalidate();
            }
        }
    }

    internal LibraryRow? Selected =>
        _selected >= 0 && _selected < Items.Count ? Items[_selected] : null;

    public TrackCanvas()
    {
        SetStyle(
            ControlStyles.Selectable
                | ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
            true
        );
        AutoScroll = true;
        TabStop = true;
        BackColor = UiColors.Background;
        ForeColor = Color.White;
        Font = UiFonts.Form;
        AccessibleRole = AccessibleRole.List;
    }

    internal bool Replace(List<LibraryRow> rows, int current)
    {
        bool changed = rows.Count != Items.Count;
        if (!changed)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var old = Items[i];
                var r = rows[i];
                if (
                    !r.SameItem(old)
                    || r.Title != old.Title
                    || r.Index != old.Index
                    || old.Url != r.Url
                )
                {
                    changed = true;
                    break;
                }
            }
        }

        bool markerChanged = _playing != current;
        _playing = current;
        if (!changed)
        {
            if (markerChanged)
                Invalidate();
            return false;
        }

        var prevSelection = Selected;
        Items = rows;
        _selected = rows.FindIndex(r => r.SameItem(prevSelection));
        _measuredWidth = -1;
        MeasureRows();
        Invalidate();
        return true;
    }

    private void MeasureRows()
    {
        if (!IsHandleCreated || IsDisposed || _measuredWidth == TextWidth)
            return;

        int width = _measuredWidth = TextWidth;
        using var g = CreateGraphics();
        var next = new int[Items.Count + 1];
        for (int i = 0; i < Items.Count; i++)
        {
            int h = (int)Math.Ceiling(g.MeasureString(Items[i].Title, Font, width, _format).Height);
            next[i + 1] = next[i] + Math.Max(UiKit.S(32), h + 2 * UiKit.S(7));
        }
        _starts = next;
        int totalHeight = next[next.Length - 1];
        AutoScrollMinSize = new Size(0, totalHeight);

        int maxScroll = Math.Max(0, totalHeight - ClientSize.Height);
        if (-AutoScrollPosition.Y > maxScroll)
            AutoScrollPosition = new Point(0, maxScroll);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        MeasureRows();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Items != null)
            MeasureRows();
    }

    internal int Hit(Point p)
    {
        MeasureRows();
        int y = p.Y - AutoScrollPosition.Y;
        if (y < 0 || y >= _starts[_starts.Length - 1])
            return -1;
        int i = Array.BinarySearch(_starts, y);
        return i < 0 ? ~i - 1 : i;
    }

    internal Rectangle RowBounds(int i) =>
        new Rectangle(
            0,
            _starts[i] + AutoScrollPosition.Y,
            ClientSize.Width,
            _starts[i + 1] - _starts[i]
        );

    internal void ScrollBy(int dy)
    {
        int maxScroll = Math.Max(0, _starts[_starts.Length - 1] - ClientSize.Height);
        int y = Math.Max(0, Math.Min(maxScroll, -AutoScrollPosition.Y + dy));
        AutoScrollPosition = new Point(0, y);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        MeasureRows();
        if (Items.Count == 0)
            return;

        int first = Hit(new Point(0, 0));
        if (first < 0)
            first = 0;

        int gutter = Gutter;
        int w = TextWidth;
        int pad = UiKit.S(7);

        using var bg = new SolidBrush(Color.FromArgb(78, 56, 40));
        using var fg = new SolidBrush(ForeColor);
        using var line = new Pen(UiColors.Accent, 2);

        for (int i = first; i < Items.Count; i++)
        {
            var b = RowBounds(i);
            if (b.Bottom < 0)
                continue;
            if (b.Top >= ClientSize.Height)
                break;

            if (i == _selected)
                e.Graphics.FillRectangle(bg, b);

            var r = Items[i];
            string mark = r.Index == _playing ? "▶" : (r.Index + 1).ToString();
            TextRenderer.DrawText(
                e.Graphics,
                mark,
                Font,
                new Rectangle(pad, b.Top + pad, gutter, Font.Height + 3),
                UiColors.Accent,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine
            );
            e.Graphics.DrawString(
                r.Title,
                Font,
                fg,
                new RectangleF(gutter + pad, b.Top + pad, w, b.Height - 2 * pad),
                _format
            );

            if (i == _selected && Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, b, ForeColor, BackColor);

            if (i == DropGap || (i == Items.Count - 1 && DropGap == Items.Count))
            {
                int y = i == DropGap ? b.Top : b.Bottom - 2;
                e.Graphics.DrawLine(line, 0, y, b.Width, y);
            }
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        Selection = Hit(e.Location);
        base.OnMouseDown(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override bool IsInputKey(Keys k) =>
        k is Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int n = Items.Count;
        if (n > 0 && e.KeyCode is Keys.Up or Keys.Down or Keys.Home or Keys.End)
        {
            Selection =
                e.KeyCode == Keys.Home ? 0
                : e.KeyCode == Keys.End ? n - 1
                : Math.Max(0, Math.Min(n - 1, _selected + (e.KeyCode == Keys.Up ? -1 : 1)));
            var b = RowBounds(_selected);
            if (b.Top < 0)
                ScrollBy(b.Top);
            else if (b.Bottom > ClientSize.Height)
                ScrollBy(Math.Min(b.Top, b.Bottom - ClientSize.Height));
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnScroll(ScrollEventArgs e)
    {
        base.OnScroll(e);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _format.Dispose();
        base.Dispose(disposing);
    }
}
