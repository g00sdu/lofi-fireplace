using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LofiFireplaceTray;

internal static class UiColors
{
    public static readonly Color Background = Color.FromArgb(24, 24, 26);
    public static readonly Color Card = Color.FromArgb(32, 32, 35);
    public static readonly Color Input = Color.FromArgb(22, 22, 24);
    public static readonly Color Border = Color.FromArgb(64, 64, 68);
    public static readonly Color Track = Color.FromArgb(56, 56, 62);
    public static readonly Color Button = Color.FromArgb(44, 44, 46);
    public static readonly Color ButtonHover = Color.FromArgb(58, 58, 60);
    public static readonly Color ButtonPressed = Color.FromArgb(72, 72, 76);
    public static readonly Color Accent = Color.FromArgb(255, 110, 0);
    public static readonly Color AccentHover = Color.FromArgb(255, 134, 36);
    public static readonly Color Muted = Color.FromArgb(160, 160, 165);
    public static readonly Color Danger = Color.FromArgb(100, 30, 30);
    public static readonly Color Ok = Color.FromArgb(35, 120, 65);
    public static readonly Color Bad = Color.FromArgb(150, 45, 45);
}

/// <summary>
/// Согласованное DPI-масштабирование шрифтов и пикселей (AutoScaleMode.None на формах).
/// Все абсолютные размеры должны проходить через UiKit.S(...).
/// </summary>
internal static class UiFonts
{
    private static readonly float Factor = ComputeFactor();
    public static float Scale => Factor;

    private static float ComputeFactor()
    {
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            float f = g.DpiX / 96f;
            return f < 0.75f ? 0.75f : (f > 3f ? 3f : f);
        }
        catch
        {
            return 1f;
        }
    }

    private static Font Create(float size, FontStyle style)
    {
        foreach (string family in new[] { "Segoe UI", "Tahoma", "Arial", "DejaVu Sans" })
            try
            {
                return new Font(family, size * 96f / 72f, style, GraphicsUnit.Pixel);
            }
            catch (ArgumentException) { }
        return new Font(FontFamily.GenericSansSerif, size * 96f / 72f, style, GraphicsUnit.Pixel);
    }

    public static readonly Font Logo = Create(12f * Factor, FontStyle.Bold);
    public static readonly Font Title = Create(9f * Factor, FontStyle.Bold);
    public static readonly Font Status = Create(8f * Factor, FontStyle.Bold);
    public static readonly Font Muted = Create(7.5f * Factor, FontStyle.Regular);
    public static readonly Font Section = Create(7.5f * Factor, FontStyle.Bold);
    public static readonly Font Volume = Create(8.5f * Factor, FontStyle.Bold);
    public static readonly Font Button = Create(9f * Factor, FontStyle.Bold);
    public static readonly Font ButtonSmall = Create(8f * Factor, FontStyle.Regular);
    public static readonly Font Check = Create(8.5f * Factor, FontStyle.Regular);
    public static readonly Font Form = Create(8.5f * Factor, FontStyle.Regular);
    public static readonly Font Dialog = Create(9f * Factor, FontStyle.Regular);
}

internal static class UiKit
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    public static int S(int px) => (int)Math.Round(px * UiFonts.Scale);

    /// <summary>Кратковременная визуальная обратная связь на кнопке (с очисткой при Dispose).</summary>
    public static void Flash(Button btn, string flashText, Color flashBack, int ms = 1300)
    {
        if (btn.IsDisposed)
            return;
        if (btn.InvokeRequired)
        {
            try
            {
                btn.BeginInvoke(new Action(() => Flash(btn, flashText, flashBack, ms)));
            }
            catch { }
            return;
        }

        lock (_flashTimers)
        {
            CancelFlashLocked(btn, restore: true);

            var originalText = btn.Text;
            var originalBack = btn.BackColor;
            var originalFore = btn.ForeColor;

            void Restore()
            {
                try
                {
                    if (btn.IsDisposed)
                        return;
                    btn.Text = originalText;
                    btn.BackColor = originalBack;
                    btn.ForeColor = originalFore;
                    btn.Invalidate();
                }
                catch { }
            }

            btn.BackColor = flashBack;
            btn.ForeColor = Color.White;
            btn.Text = flashText;
            btn.Invalidate();

            var timer = new Timer { Interval = ms };
            EventHandler onDisposed = (_, _) =>
            {
                lock (_flashTimers)
                    CancelFlashLocked(btn, restore: false);
            };
            btn.Disposed += onDisposed;

            timer.Tick += (_, _) =>
            {
                lock (_flashTimers)
                    CancelFlashLocked(btn, restore: true);
            };
            _flashTimers[btn] = (timer, Restore, onDisposed);
            timer.Start();
        }
    }

    private static void CancelFlashLocked(Button btn, bool restore)
    {
        if (!_flashTimers.TryGetValue(btn, out var running))
            return;
        _flashTimers.Remove(btn);
        try
        {
            btn.Disposed -= running.OnDisposed;
        }
        catch { }
        running.Timer.Stop();
        running.Timer.Dispose();
        if (restore)
            running.Restore();
    }

    private static readonly Dictionary<
        Button,
        (Timer Timer, Action Restore, EventHandler OnDisposed)
    > _flashTimers = new Dictionary<
        Button,
        (Timer Timer, Action Restore, EventHandler OnDisposed)
    >();
}

/// <summary>Плоская кнопка с полной отрисовкой подписи и аккуратными состояниями hover/press.</summary>
internal class FitButton : Button
{
    private bool _hovered;
    private bool _pressed;

    public FitButton()
    {
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint,
            true
        );
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = UiColors.Button;
        ForeColor = Color.White;
        Font = UiFonts.Button;
        TextAlign = ContentAlignment.MiddleCenter;
        UseCompatibleTextRendering = false;
        FlatAppearance.MouseOverBackColor = UiColors.ButtonHover;
        Margin = new Padding(2);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled)
        {
            _hovered = false;
            _pressed = false;
        }
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Color bg = BackColor;
        if (Enabled)
        {
            if (_pressed)
                bg = BackColor == UiColors.Accent ? UiColors.AccentHover : UiColors.ButtonPressed;
            else if (_hovered && !FlatAppearance.MouseOverBackColor.IsEmpty)
                bg = FlatAppearance.MouseOverBackColor;
        }

        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, ClientRectangle);

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            ClientRectangle,
            Enabled ? ForeColor : UiColors.Muted,
            TextFormatFlags.HorizontalCenter
                | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPrefix
        );

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(
                e.Graphics,
                Rectangle.Inflate(ClientRectangle, -2, -2),
                ForeColor,
                BackColor
            );
    }
}

/// <summary>
/// Бегущая строка названия трека. Единое вертикальное центрирование и NoPrefix
/// при измерении и отрисовке исключают «прыжок» текста и обрезку строк с символом «&amp;».
/// </summary>
internal sealed class MarqueeLabel : Control
{
    private string _marqueeText = "";
    private int _textWidth;
    private int _offset;
    private int _holdTicks;
    private readonly Timer _timer;
    private static readonly int GapPx = UiKit.S(48);
    private const int HoldStart = 45; // ~1.5 c пауза перед началом прокрутки
    private const int PixPerTick = 1;

    private const TextFormatFlags DrawFlags =
        TextFormatFlags.SingleLine
        | TextFormatFlags.VerticalCenter
        | TextFormatFlags.NoPadding
        | TextFormatFlags.NoPrefix;

    public MarqueeLabel()
    {
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw,
            true
        );

        // Таймер создаётся до установки Height, так как Height вызывает OnSizeChanged.
        _timer = new Timer { Interval = 33 };
        _timer.Tick += (_, _) =>
        {
            if (_textWidth <= Width)
                return;
            if (_holdTicks > 0)
            {
                _holdTicks--;
                return;
            }
            _offset += PixPerTick;
            if (_offset >= _textWidth + GapPx)
            {
                _offset = 0;
                _holdTicks = HoldStart;
            }
            Invalidate();
        };

        Font = UiFonts.Title;
        ForeColor = Color.White;
        BackColor = UiColors.Card;
        Height = UiKit.S(24);
    }

    public string TrackTitle
    {
        get => _marqueeText;
        set
        {
            var t = value ?? "";
            if (t == _marqueeText)
                return;
            _marqueeText = t;
            Measure();
            _offset = 0;
            _holdTicks = HoldStart;
            UpdateTimer();
            Invalidate();
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Measure();
        UpdateTimer();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _timer.Stop();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Measure()
    {
        try
        {
            _textWidth = TextRenderer
                .MeasureText(
                    _marqueeText,
                    Font,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
                )
                .Width;
        }
        catch
        {
            _textWidth = 0;
        }
    }

    private void UpdateTimer()
    {
        if (_timer == null || IsDisposed)
            return;
        if (_textWidth > Width && Width > 0)
            _timer.Start();
        else
        {
            _timer.Stop();
            _offset = 0;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var bg = new SolidBrush(BackColor))
            e.Graphics.FillRectangle(bg, ClientRectangle);

        if (_textWidth <= Width)
        {
            TextRenderer.DrawText(e.Graphics, _marqueeText, Font, ClientRectangle, ForeColor, DrawFlags);
        }
        else
        {
            TextRenderer.DrawText(
                e.Graphics,
                _marqueeText,
                Font,
                new Rectangle(-_offset, 0, _textWidth + GapPx, Height),
                ForeColor,
                DrawFlags
            );
            TextRenderer.DrawText(
                e.Graphics,
                _marqueeText,
                Font,
                new Rectangle(-_offset + _textWidth + GapPx, 0, _textWidth + GapPx, Height),
                ForeColor,
                DrawFlags
            );
        }
    }
}

/// <summary>
/// Тёмный ползунок в стиле приложения — используется для перемотки трека и громкости
/// (заменяет системный светлый TrackBar). Разделяет ValueChanged (при перетаскивании)
/// и ValueCommitted (при отпускании мыши / нажатии клавиш).
/// </summary>
internal sealed class AccentSlider : Control
{
    private double _min;
    private double _max = 100;
    private double _value;
    private bool _hovered;
    private bool _dragging;

    public event EventHandler? ValueChanged;
    public event EventHandler? ValueCommitted;

    public bool IsDragging => _dragging;
    public double Step { get; set; } = 5;

    public double Minimum
    {
        get => _min;
        set
        {
            _min = value;
            if (_max < _min)
                _max = _min;
            _value = ClampValue(_value);
            Invalidate();
        }
    }

    public double Maximum
    {
        get => _max;
        set
        {
            _max = Math.Max(_min, value);
            _value = ClampValue(_value);
            Invalidate();
        }
    }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = ClampValue(value);
            if (Math.Abs(clamped - _value) < 0.0001)
                return;
            _value = clamped;
            Invalidate();
        }
    }

    public AccentSlider()
    {
        SetStyle(
            ControlStyles.Selectable
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw,
            true
        );
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = UiColors.Card;
        Height = UiKit.S(22);
        AccessibleRole = AccessibleRole.Slider;
    }

    private double ClampValue(double v) =>
        double.IsNaN(v) || double.IsInfinity(v) ? _min : (v < _min ? _min : (v > _max ? _max : v));

    private int TrackMargin => UiKit.S(7);

    private double ValueFromX(int x)
    {
        int m = TrackMargin;
        int span = Math.Max(1, Width - 2 * m);
        double ratio = (x - m) / (double)span;
        if (ratio < 0)
            ratio = 0;
        else if (ratio > 1)
            ratio = 1;
        return _min + ratio * (_max - _min);
    }

    private void SetFromUser(double v, bool commit)
    {
        double clamped = ClampValue(v);
        bool changed = Math.Abs(clamped - _value) >= 0.0001;
        _value = clamped;
        Invalidate();
        if (changed)
            ValueChanged?.Invoke(this, EventArgs.Empty);
        if (commit)
            ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (Enabled && e.Button == MouseButtons.Left && _max > _min)
        {
            Focus();
            _dragging = true;
            Capture = true;
            SetFromUser(ValueFromX(e.X), commit: false);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging && Enabled && _max > _min)
            SetFromUser(ValueFromX(e.X), commit: false);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging && e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
            if (Enabled && _max > _min)
                SetFromUser(ValueFromX(e.X), commit: true);
            Invalidate();
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (_dragging && !Capture)
        {
            _dragging = false;
            Invalidate();
        }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        if (!Enabled)
        {
            _dragging = false;
            _hovered = false;
        }
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && _max > _min)
        {
            double? next = e.KeyCode switch
            {
                Keys.Left => _value - Step,
                Keys.Right => _value + Step,
                Keys.Home => _min,
                Keys.End => _max,
                _ => null,
            };
            if (next.HasValue)
            {
                SetFromUser(next.Value, commit: true);
                e.Handled = true;
                return;
            }
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var bg = new SolidBrush(BackColor))
            g.FillRectangle(bg, ClientRectangle);

        int m = TrackMargin;
        int trackW = Math.Max(4, Width - 2 * m);
        int trackH = Math.Max(4, UiKit.S(5));
        int trackY = (Height - trackH) / 2;

        double ratio = _max > _min ? (_value - _min) / (_max - _min) : 0;
        if (ratio < 0)
            ratio = 0;
        else if (ratio > 1)
            ratio = 1;

        // Фон полосы
        using (var path = RoundedRect(new RectangleF(m, trackY, trackW, trackH), trackH / 2f))
        using (var trackBrush = new SolidBrush(UiColors.Track))
            g.FillPath(trackBrush, path);

        // Заполненная часть
        float fillW = (float)(trackW * ratio);
        if (fillW >= 1f)
        {
            Color fillColor = Enabled
                ? (_hovered || _dragging ? UiColors.AccentHover : UiColors.Accent)
                : UiColors.Muted;
            using var fillPath = RoundedRect(new RectangleF(m, trackY, Math.Max(trackH, fillW), trackH), trackH / 2f);
            using var fillBrush = new SolidBrush(fillColor);
            g.FillPath(fillBrush, fillPath);
        }

        // Бегунок
        if (Enabled && _max > _min)
        {
            float d = _dragging || _hovered ? UiKit.S(13) : UiKit.S(11);
            float cx = m + fillW;
            float cy = Height / 2f;
            var thumbRect = new RectangleF(cx - d / 2f, cy - d / 2f, d, d);
            using var thumbBrush = new SolidBrush(Color.White);
            using var ringPen = new Pen(UiColors.Accent, Math.Max(1.5f, UiKit.S(2)));
            g.FillEllipse(thumbBrush, thumbRect);
            g.DrawEllipse(ringPen, thumbRect);
        }

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, Color.White, BackColor);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>Полоса прогресса загрузки компонентов в стиле приложения.</summary>
internal sealed class AccentProgressBar : Control
{
    private double _percent; // 0..100, -1 = неопределённый режим
    private int _pulseOffset;
    private readonly Timer _pulse;

    public AccentProgressBar()
    {
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw,
            true
        );
        Height = UiKit.S(10);
        _pulse = new Timer { Interval = 40 };
        _pulse.Tick += (_, _) =>
        {
            if (_percent >= 0)
                return;
            _pulseOffset = (_pulseOffset + UiKit.S(6)) % (Width + 80);
            Invalidate();
        };
    }

    public double Percent
    {
        get => _percent;
        set
        {
            _percent = value;
            if (value < 0 && Visible)
                _pulse.Start();
            else
                _pulse.Stop();
            Invalidate();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (_pulse == null || IsDisposed)
            return;
        if (Visible && _percent < 0)
            _pulse.Start();
        else
            _pulse.Stop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pulse.Stop();
            _pulse.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var rc = ClientRectangle;
        using (var frame = new SolidBrush(UiColors.Card))
            g.FillRectangle(frame, rc);

        using var fill = new SolidBrush(UiColors.Accent);
        if (_percent >= 0)
        {
            int w = (int)(rc.Width * Math.Max(0, Math.Min(100, _percent)) / 100.0);
            if (w > 0)
                g.FillRectangle(fill, new Rectangle(0, 0, w, rc.Height));
        }
        else
        {
            int w = Math.Max(24, rc.Width / 4);
            int x = _pulseOffset - w;
            if (x + w > 0 && x < rc.Width)
                g.FillRectangle(
                    fill,
                    new Rectangle(
                        Math.Max(0, x),
                        0,
                        Math.Min(w, rc.Width - Math.Max(0, x)),
                        rc.Height
                    )
                );
        }

        using var pen = new Pen(UiColors.Border);
        g.DrawRectangle(pen, 0, 0, rc.Width - 1, rc.Height - 1);
    }
}
