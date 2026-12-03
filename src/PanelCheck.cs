using System;
using System.Drawing;
using System.Windows.Forms;

namespace LofiFireplaceTray;

// Keep native checkbox keyboard/UIA behaviour; paint the two states ourselves.
internal sealed class PanelCheck : CheckBox
{
    public PanelCheck()
    {
        SetStyle(
            ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
            true
        );
        AutoSize = false;
        Height = UiKit.S(25);
        Cursor = Cursors.Hand;
        BackColor = UiColors.Card;
        ForeColor = Color.White;
        Font = UiFonts.Check;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int n = UiKit.S(16),
            x = UiKit.S(3),
            y = (Height - n) / 2;
        var rect = new Rectangle(x, y, n, n);
        using var bg = new SolidBrush(Checked ? UiColors.Accent : UiColors.Background);
        using var border = new Pen(Checked ? UiColors.Accent : Color.Silver);
        g.FillRectangle(bg, rect);
        g.DrawRectangle(border, rect);
        if (Checked)
        {
            using var pen = new Pen(Color.Black, Math.Max(2, n / 6));
            g.DrawLines(
                pen,
                new[]
                {
                    new Point(x + n / 5, y + n / 2),
                    new Point(x + n * 2 / 5, y + n * 3 / 4),
                    new Point(x + n * 4 / 5, y + n / 4),
                }
            );
        }
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            new Rectangle(x + n + UiKit.S(9), 0, Width - x - n - UiKit.S(9), Height),
            ForeColor,
            TextFormatFlags.VerticalCenter
                | TextFormatFlags.Left
                | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix
        );
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, ForeColor, BackColor);
    }
}
