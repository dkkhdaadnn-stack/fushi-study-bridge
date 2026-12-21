using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FushiStudyBridge.App;

/// <summary>托盘助手内二级对话框共用的配色、圆角控件与排版辅助（与设置页/托盘菜单同一套浅色风格）。</summary>
internal static class DialogPalette
{
    public static readonly Color Background = Color.FromArgb(245, 246, 250);
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceSoft = Color.FromArgb(248, 250, 252);
    public static readonly Color Ink = Color.FromArgb(16, 24, 40);
    public static readonly Color InkSoft = Color.FromArgb(52, 64, 84);
    public static readonly Color Muted = Color.FromArgb(102, 112, 133);
    public static readonly Color Muted2 = Color.FromArgb(152, 162, 179);
    public static readonly Color Line = Color.FromArgb(228, 231, 236);
    public static readonly Color LineStrong = Color.FromArgb(208, 213, 221);
    public static readonly Color Primary = Color.FromArgb(67, 56, 202);
    public static readonly Color PrimaryBright = Color.FromArgb(79, 70, 229);
    public static readonly Color PrimaryStrong = Color.FromArgb(55, 48, 163);
    public static readonly Color PrimarySoft = Color.FromArgb(238, 242, 255);
    public static readonly Color IndigoLine = Color.FromArgb(199, 210, 254);
    public static readonly Color IndigoRing = Color.FromArgb(129, 140, 248);
    public static readonly Color Success = Color.FromArgb(6, 118, 71);
    public static readonly Color SuccessSoft = Color.FromArgb(236, 253, 243);
    public static readonly Color Warning = Color.FromArgb(181, 71, 8);
    public static readonly Color WarningSoft = Color.FromArgb(255, 250, 235);
    public static readonly Color WarningLine = Color.FromArgb(254, 223, 137);
    public static readonly Color Danger = Color.FromArgb(180, 35, 24);
    public static readonly Color DangerSoft = Color.FromArgb(254, 243, 242);
    public static readonly Color DangerLine = Color.FromArgb(254, 205, 202);
    public static readonly Color HeaderStart = Color.FromArgb(238, 242, 255);
    public static readonly Color HeaderMid = Color.FromArgb(245, 243, 255);
    public static readonly Color HeaderEnd = Color.FromArgb(239, 248, 255);
}

internal static class DialogPaint
{
    /// <summary>按当前控件 DPI 缩放绘制尺寸（布局尺寸由 WinForms AutoScale 处理）。</summary>
    public static float Scale(Control control)
    {
        try
        {
            return Math.Max(1f, control.DeviceDpi / 96f);
        }
        catch
        {
            return 1f;
        }
    }

    public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(Math.Max(0f, radius * 2f), Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0.1f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180f, 90f);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270f, 90f);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0f, 90f);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    public static Color ParentBackground(Control control)
    {
        for (var parent = control.Parent; parent != null; parent = parent.Parent)
        {
            if (parent.BackColor.A == 255 && parent.BackColor != Color.Transparent)
            {
                return parent.BackColor;
            }
        }

        return DialogPalette.Background;
    }
}

/// <summary>白底圆角卡片；父容器需为不透明纯色背景。</summary>
internal sealed class RoundedPanel : Panel
{
    private int _cornerRadius = 16;
    private Color _fillColor = Color.White;
    private Color _borderColor = DialogPalette.Line;
    private float _borderWidth = 1f;

    public RoundedPanel()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = _fillColor;
        DoubleBuffered = true;
    }

    public int CornerRadius
    {
        get => _cornerRadius;
        set
        {
            _cornerRadius = value;
            Invalidate();
        }
    }

    public Color FillColor
    {
        get => _fillColor;
        set
        {
            _fillColor = value;
            BackColor = value;
            Invalidate();
        }
    }

    public Color BorderColor
    {
        get => _borderColor;
        set
        {
            _borderColor = value;
            Invalidate();
        }
    }

    public float BorderWidth
    {
        get => _borderWidth;
        set
        {
            _borderWidth = Math.Max(0f, value);
            Invalidate();
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(DialogPaint.ParentBackground(this));
        var scale = DialogPaint.Scale(this);
        var bounds = new RectangleF(0.5f, 0.5f, Math.Max(1f, ClientSize.Width - 1f), Math.Max(1f, ClientSize.Height - 1f));
        using var fill = DialogPaint.RoundedRect(bounds, CornerRadius * scale);
        using var brush = new SolidBrush(FillColor);
        g.FillPath(brush, fill);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (BorderWidth <= 0f)
        {
            return;
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var scale = DialogPaint.Scale(this);
        var inset = BorderWidth / 2f;
        var bounds = new RectangleF(inset, inset, Math.Max(1f, ClientSize.Width - BorderWidth), Math.Max(1f, ClientSize.Height - BorderWidth));
        using var path = DialogPaint.RoundedRect(bounds, CornerRadius * scale);
        using var pen = new Pen(BorderColor, BorderWidth);
        g.DrawPath(pen, path);
    }
}

/// <summary>对话框顶部品牌横幅：浅靛蓝渐变 + 柔和圆形装饰 + 图标/标题/说明。</summary>
internal sealed class DialogHeaderPanel : TableLayoutPanel
{
    public DialogHeaderPanel()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        DoubleBuffered = true;
        BackColor = DialogPalette.HeaderStart;
        ColumnCount = 2;
        RowCount = 1;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Top;
        Margin = new Padding(0);
        Padding = new Padding(28, 18, 28, 18);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        var bounds = ClientRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        // 填充渐变时必须关闭抗锯齿：旋转角度的 LinearGradientBrush 在 AntiAlias 下会把矩形最上/最左
        // 1px 画成半透明抗锯齿边，叠在黑色双缓冲底上呈深灰细线（即用户看到的「上面和左边的黑线」）。
        // 实测：AntiAlias 时首行/首列 ~ (125,126,134)，关闭后与第二行/列 (~238,242,255) 一致。
        g.SmoothingMode = SmoothingMode.None;
        using (var gradient = new LinearGradientBrush(
                   new Rectangle(0, 0, Math.Max(2, bounds.Width), Math.Max(2, bounds.Height)),
                   DialogPalette.HeaderStart,
                   DialogPalette.HeaderEnd,
                   18f))
        {
            var blend = new ColorBlend(3)
            {
                Colors = new[] { DialogPalette.HeaderStart, DialogPalette.HeaderMid, DialogPalette.HeaderEnd },
                Positions = new[] { 0f, 0.48f, 1f },
            };
            gradient.InterpolationColors = blend;
            g.FillRectangle(gradient, bounds);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        var scale = DialogPaint.Scale(this);
        using (var soft = new SolidBrush(Color.FromArgb(52, 199, 210, 254)))
        {
            g.FillEllipse(soft, bounds.Width - 250f * scale, -170f * scale, 360f * scale, 360f * scale);
        }

        using (var soft2 = new SolidBrush(Color.FromArgb(56, 224, 231, 255)))
        {
            g.FillEllipse(soft2, bounds.Width - 120f * scale, 38f * scale, 190f * scale, 190f * scale);
        }

        using var line = new Pen(Color.FromArgb(224, 231, 255), 1f);
        g.DrawLine(line, 0, bounds.Height - 1, bounds.Width, bounds.Height - 1);
    }
}

internal enum DialogButtonKind
{
    Primary,
    Secondary,
    Ghost,
}

/// <summary>圆角扁平按钮：主按钮为靛蓝渐变，次按钮白底描边，Ghost 无边框；保留 Button 的键盘语义。</summary>
internal sealed class RoundedButton : Button
{
    private bool _hover;
    private bool _pressed;

    public RoundedButton()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        AutoSize = false;
        Height = 40;
        Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point);
        TabStop = true;
    }

    public DialogButtonKind Kind { get; set; } = DialogButtonKind.Secondary;

    public int MinWidth { get; set; } = 92;

    public int HorizontalPadding { get; set; } = 22;

    public void FitWidth()
    {
        var measured = TextRenderer.MeasureText(Text ?? "", Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        Width = Math.Max(MinWidth, measured.Width + HorizontalPadding * 2);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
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
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(DialogPaint.ParentBackground(this));
        var scale = DialogPaint.Scale(this);
        var bounds = new RectangleF(0.5f, 0.5f, Math.Max(1f, ClientSize.Width - 1f), Math.Max(1f, ClientSize.Height - 1f));
        using var path = DialogPaint.RoundedRect(bounds, 10f * scale);
        var enabled = Enabled;
        Color textColor;
        var drawBorder = false;
        Color borderColor = Color.Transparent;

        switch (Kind)
        {
            case DialogButtonKind.Primary:
                if (!enabled)
                {
                    using (var fill = new SolidBrush(Color.FromArgb(228, 231, 236)))
                    {
                        g.FillPath(fill, path);
                    }

                    textColor = DialogPalette.Muted2;
                }
                else
                {
                    var top = _pressed ? Color.FromArgb(55, 48, 163) : _hover ? Color.FromArgb(67, 56, 202) : Color.FromArgb(79, 70, 229);
                    var bottom = _pressed ? Color.FromArgb(49, 46, 129) : _hover ? Color.FromArgb(55, 48, 163) : DialogPalette.Primary;
                    using (var fill = new LinearGradientBrush(bounds, top, bottom, 90f))
                    {
                        g.FillPath(fill, path);
                    }

                    using (var pen = new Pen(Color.FromArgb(67, 56, 202), 1f))
                    {
                        g.DrawPath(pen, path);
                    }

                    textColor = Color.White;
                }

                break;

            case DialogButtonKind.Secondary:
                drawBorder = true;
                if (!enabled)
                {
                    using (var fill = new SolidBrush(Color.FromArgb(249, 250, 251)))
                    {
                        g.FillPath(fill, path);
                    }

                    borderColor = DialogPalette.Line;
                    textColor = DialogPalette.Muted2;
                }
                else
                {
                    var fillColor = _pressed ? Color.FromArgb(242, 244, 247) : _hover ? Color.FromArgb(249, 250, 251) : Color.White;
                    using (var fill = new SolidBrush(fillColor))
                    {
                        g.FillPath(fill, path);
                    }

                    borderColor = _hover ? Color.FromArgb(152, 162, 179) : DialogPalette.LineStrong;
                    textColor = DialogPalette.InkSoft;
                }

                break;

            default:
                if (enabled && _hover)
                {
                    using var fill = new SolidBrush(_pressed ? Color.FromArgb(224, 231, 255) : DialogPalette.PrimarySoft);
                    g.FillPath(fill, path);
                }

                textColor = enabled ? DialogPalette.InkSoft : DialogPalette.Muted2;
                break;
        }

        if (drawBorder)
        {
            var inset = 0.5f;
            using var borderPath = DialogPaint.RoundedRect(
                new RectangleF(inset, inset, Math.Max(1f, ClientSize.Width - 1f), Math.Max(1f, ClientSize.Height - 1f)),
                10f * scale);
            using var pen = new Pen(borderColor, 1f);
            g.DrawPath(pen, borderPath);
        }

        if (Focused && ShowFocusCues && enabled)
        {
            var ringInset = 2.5f * scale;
            using var ringPath = DialogPaint.RoundedRect(
                new RectangleF(ringInset, ringInset, Math.Max(1f, ClientSize.Width - ringInset * 2f), Math.Max(1f, ClientSize.Height - ringInset * 2f)),
                8f * scale);
            using var ring = new Pen(Kind == DialogButtonKind.Primary ? Color.FromArgb(199, 210, 254) : DialogPalette.IndigoRing, 2f * scale);
            g.DrawPath(ring, ringPath);
        }

        TextRenderer.DrawText(
            g,
            Text ?? "",
            Font,
            ClientRectangle,
            textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

internal static class DialogScrollNative
{
    public const int EmGetLineCount = 0x00BA;
    public const int EmGetFirstVisibleLine = 0x00CE;
    public const int EmLineScroll = 0x00B6;
    public const int WmMouseWheel = 0x020A;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

/// <summary>自绘细滚动条的多行输入框；滚轮由控件自己转换成 EM_LINESCROLL，避免系统经典滚动条破坏圆角外观。</summary>
internal sealed class ScrollableTextBox : TextBox
{
    public int DisplayLineCount => IsHandleCreated
        ? (int)DialogScrollNative.SendMessageW(Handle, DialogScrollNative.EmGetLineCount, IntPtr.Zero, IntPtr.Zero)
        : 1;

    public int FirstVisibleLine => IsHandleCreated
        ? (int)DialogScrollNative.SendMessageW(Handle, DialogScrollNative.EmGetFirstVisibleLine, IntPtr.Zero, IntPtr.Zero)
        : 0;

    public void ScrollByLines(int lines)
    {
        if (lines == 0 || !IsHandleCreated)
        {
            return;
        }

        DialogScrollNative.SendMessageW(Handle, DialogScrollNative.EmLineScroll, IntPtr.Zero, (IntPtr)lines);
    }

    public void ScrollToLine(int line)
    {
        ScrollByLines(line - FirstVisibleLine);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == DialogScrollNative.WmMouseWheel && Multiline && IsHandleCreated)
        {
            var delta = (short)((long)m.WParam >> 16);
            if (delta != 0)
            {
                var configured = SystemInformation.MouseWheelScrollLines;
                var linesPerNotch = configured > 0
                    ? configured
                    : Math.Max(1, ClientSize.Height / Math.Max(1, Font.Height) - 1);
                var notches = Math.Max(1, Math.Abs(delta) / 120);
                ScrollByLines(-Math.Sign(delta) * linesPerNotch * notches);
            }

            m.Result = IntPtr.Zero;
            return;
        }

        base.WndProc(ref m);
    }
}

/// <summary>贴近输入框右缘的细滚动条：显示位置、可拖动、可点击轨道，不抢键盘焦点。</summary>
internal sealed class SlimScrollBar : Control
{
    private readonly ScrollableTextBox _box;
    private readonly System.Windows.Forms.Timer _timer;
    private bool _dragging;
    private bool _hover;
    private int _dragOffset;
    private bool _overflow;
    private int _first;
    private int _maxFirst;
    private float _trackTop;
    private float _trackHeight = 1f;
    private float _thumbTop;
    private float _thumbHeight = 1f;

    public SlimScrollBar(ScrollableTextBox box)
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        DoubleBuffered = true;
        TabStop = false;
        BackColor = Color.Transparent;
        AccessibleName = "垂直滚动条";
        AccessibleRole = AccessibleRole.ScrollBar;
        _box = box;
        _timer = new System.Windows.Forms.Timer { Interval = 90 };
        _timer.Tick += (_, _) => RefreshFromBox();
        _timer.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshFromBox();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RefreshFromBox();
        Invalidate();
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

    private bool Compute()
    {
        if (_box.IsDisposed || !_box.IsHandleCreated || _box.ClientSize.Height <= 0 || ClientSize.Height <= 0)
        {
            return false;
        }

        var scale = DialogPaint.Scale(this);
        var trackTop = 2f * scale;
        var trackHeight = Math.Max(1f, ClientSize.Height - 4f * scale);
        var lineCount = Math.Max(1, _box.DisplayLineCount);
        var lineHeight = Math.Max(1, _box.Font.Height);
        var visibleLines = Math.Max(1, _box.ClientSize.Height / lineHeight);
        var overflow = lineCount > visibleLines;
        var maxFirst = Math.Max(0, lineCount - visibleLines);
        var first = Math.Clamp(_box.FirstVisibleLine, 0, maxFirst);
        var thumbHeight = overflow
            ? Math.Min(trackHeight, Math.Max(32f * scale, trackHeight * visibleLines / lineCount))
            : trackHeight;
        var travel = Math.Max(0f, trackHeight - thumbHeight);
        var thumbTop = trackTop + (maxFirst <= 0 ? 0f : travel * first / maxFirst);

        var changed = overflow != _overflow
                      || first != _first
                      || maxFirst != _maxFirst
                      || Math.Abs(thumbTop - _thumbTop) > 0.25f
                      || Math.Abs(thumbHeight - _thumbHeight) > 0.25f
                      || Math.Abs(trackHeight - _trackHeight) > 0.25f;
        _overflow = overflow;
        _first = first;
        _maxFirst = maxFirst;
        _trackTop = trackTop;
        _trackHeight = trackHeight;
        _thumbTop = thumbTop;
        _thumbHeight = thumbHeight;
        return changed;
    }

    private void RefreshFromBox()
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        if (Compute())
        {
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        Compute();
        if (!_overflow)
        {
            return;
        }

        _dragging = true;
        if (e.Y >= _thumbTop && e.Y <= _thumbTop + _thumbHeight)
        {
            _dragOffset = (int)(e.Y - _thumbTop);
        }
        else
        {
            _dragOffset = (int)(_thumbHeight / 2f);
            DragTo(e.Y);
        }

        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            DragTo(e.Y);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            RefreshFromBox();
            Invalidate();
        }
    }

    private void DragTo(int y)
    {
        var travel = Math.Max(0f, _trackHeight - _thumbHeight);
        if (travel <= 0f || _maxFirst <= 0)
        {
            return;
        }

        var position = Math.Clamp(y - _dragOffset - _trackTop, 0f, travel);
        var targetFirst = (int)Math.Round(_maxFirst * position / travel);
        _box.ScrollToLine(targetFirst);
        RefreshFromBox();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(DialogPaint.ParentBackground(this));
        Compute();
        if (!_overflow)
        {
            return;
        }

        var scale = DialogPaint.Scale(this);
        var trackWidth = 5f * scale;
        var trackX = (ClientSize.Width - trackWidth) / 2f;
        using (var trackPath = DialogPaint.RoundedRect(new RectangleF(trackX, _trackTop, trackWidth, _trackHeight), trackWidth / 2f))
        using (var trackBrush = new SolidBrush(Color.FromArgb(235, 240, 246)))
        {
            g.FillPath(trackBrush, trackPath);
        }

        var thumbWidth = _dragging ? 6.5f * scale : 6f * scale;
        var thumbX = (ClientSize.Width - thumbWidth) / 2f;
        var thumbColor = _dragging
            ? Color.FromArgb(129, 140, 248)
            : _hover
                ? Color.FromArgb(148, 163, 184)
                : Color.FromArgb(203, 213, 225);
        using var thumbPath = DialogPaint.RoundedRect(
            new RectangleF(thumbX, _thumbTop, thumbWidth, Math.Max(1f, _thumbHeight)),
            thumbWidth / 2f);
        using var thumbBrush = new SolidBrush(thumbColor);
        g.FillPath(thumbBrush, thumbPath);
    }
}

/// <summary>包装原生 TextBox 的圆角输入框外壳；内部控件保持原名与键盘/滚动行为。</summary>
internal sealed class InputShell : Panel
{
    private readonly TextBox _inner;
    private readonly SlimScrollBar? _scrollBar;
    private bool _focused;

    public InputShell(TextBox inner, Color fillColor)
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        DoubleBuffered = true;
        _inner = inner;
        FillColor = fillColor;
        FocusBorderColor = Color.FromArgb(99, 102, 241);
        BorderColor = DialogPalette.LineStrong;
        BackColor = fillColor;
        Padding = new Padding(12, 0, 10, 0);
        TabStop = false;
        Margin = new Padding(0);

        inner.BorderStyle = BorderStyle.None;
        inner.BackColor = fillColor;
        inner.ForeColor = DialogPalette.Ink;
        inner.Margin = new Padding(0);
        if (inner is ScrollableTextBox scrollable)
        {
            inner.Dock = DockStyle.None;
            inner.ScrollBars = ScrollBars.None;
            _scrollBar = new SlimScrollBar(scrollable) { Name = "dialogScrollBar" };
            Controls.Add(inner);
            Controls.Add(_scrollBar);
        }
        else
        {
            inner.Dock = DockStyle.Fill;
            Controls.Add(inner);
        }

        inner.GotFocus += (_, _) =>
        {
            _focused = true;
            Invalidate();
        };
        inner.LostFocus += (_, _) =>
        {
            _focused = false;
            Invalidate();
        };
        Click += (_, _) => inner.Focus();
    }

    public TextBox Inner => _inner;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_scrollBar == null)
        {
            return;
        }

        var scale = DialogPaint.Scale(this);
        var pad = Padding;
        var barWidth = (int)Math.Round(10f * scale);
        var gap = (int)Math.Round(2f * scale);
        var contentHeight = Math.Max(1, ClientSize.Height - pad.Top - pad.Bottom);
        var contentWidth = Math.Max(1, ClientSize.Width - pad.Left - pad.Right - barWidth - gap);
        _inner.SetBounds(pad.Left, pad.Top, contentWidth, contentHeight);
        _scrollBar.SetBounds(ClientSize.Width - pad.Right - barWidth, pad.Top, barWidth, contentHeight);
    }

    public Color FillColor { get; }

    public Color BorderColor { get; set; }

    public Color FocusBorderColor { get; set; }

    public int CornerRadius { get; set; } = 11;

    public float BorderWidth { get; set; } = 1f;

    public bool IsFocused => _focused;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(DialogPaint.ParentBackground(this));
        var scale = DialogPaint.Scale(this);
        var width = (_focused ? 1.8f : 1f) * Math.Max(1f, scale * 0.85f);
        var bounds = new RectangleF(width / 2f, width / 2f, Math.Max(1f, ClientSize.Width - width), Math.Max(1f, ClientSize.Height - width));
        using var path = DialogPaint.RoundedRect(bounds, CornerRadius * scale);
        using (var fill = new SolidBrush(FillColor))
        {
            g.FillPath(fill, path);
        }

        using var pen = new Pen(_focused ? FocusBorderColor : BorderColor, width);
        g.DrawPath(pen, path);

        if (_focused)
        {
            using var ring = new Pen(Color.FromArgb(55, 99, 102, 241), Math.Max(2f, 3f * scale));
            using var ringPath = DialogPaint.RoundedRect(
                new RectangleF(width + 1.5f * scale, width + 1.5f * scale, Math.Max(1f, ClientSize.Width - width * 2f - 3f * scale), Math.Max(1f, ClientSize.Height - width * 2f - 3f * scale)),
                Math.Max(1f, (CornerRadius - 2f) * scale));
            g.DrawPath(ring, ringPath);
        }
    }
}

/// <summary>圆角开关（CheckBox 子类，保留 .Checked / 无障碍语义 / 空格切换）。</summary>
internal sealed class ToggleSwitch : CheckBox
{
    private bool _hover;

    public ToggleSwitch()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        DoubleBuffered = true;
        AutoSize = false;
        Height = 38;
        Width = 420;
        BackColor = Color.Transparent;
        ForeColor = DialogPalette.Ink;
        Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point);
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        TabStop = true;
        CheckedChanged += (_, _) => Invalidate();
        TextChanged += (_, _) => Invalidate();
        GotFocus += (_, _) => Invalidate();
        LostFocus += (_, _) => Invalidate();
        EnabledChanged += (_, _) => Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(DialogPaint.ParentBackground(this));
        var scale = DialogPaint.Scale(this);
        var pillW = 48f * scale;
        var pillH = 28f * scale;
        var x = 1f * scale;
        var y = (ClientSize.Height - pillH) / 2f;
        var pill = new RectangleF(x, y, pillW, pillH);

        using (var pillPath = DialogPaint.RoundedRect(pill, pillH / 2f))
        {
            if (!Enabled)
            {
                using var fill = new SolidBrush(Color.FromArgb(226, 232, 240));
                g.FillPath(fill, pillPath);
            }
            else if (Checked)
            {
                using var fill = new SolidBrush(_hover ? DialogPalette.PrimaryBright : DialogPalette.Primary);
                g.FillPath(fill, pillPath);
            }
            else
            {
                using var fill = new SolidBrush(_hover ? Color.FromArgb(180, 190, 204) : Color.FromArgb(203, 213, 225));
                g.FillPath(fill, pillPath);
            }

            if (Focused && ShowFocusCues)
            {
                var ring = new RectangleF(x - 2f * scale, y - 2f * scale, pillW + 4f * scale, pillH + 4f * scale);
                using var ringPath = DialogPaint.RoundedRect(ring, ring.Height / 2f);
                using var pen = new Pen(DialogPalette.IndigoRing, 2f * scale);
                g.DrawPath(pen, ringPath);
            }
        }

        var knobSize = 22f * scale;
        var knobX = Checked ? x + pillW - knobSize - 3f * scale : x + 3f * scale;
        var knobY = y + (pillH - knobSize) / 2f;
        if (Enabled)
        {
            using var shadow = new SolidBrush(Color.FromArgb(28, 15, 23, 42));
            g.FillEllipse(shadow, knobX, knobY + 1f * scale, knobSize, knobSize);
        }

        using (var knob = new SolidBrush(Enabled ? Color.White : Color.FromArgb(248, 250, 252)))
        {
            g.FillEllipse(knob, knobX, knobY, knobSize, knobSize);
        }

        var textX = (int)Math.Round(pillW + 14f * scale);
        var textBounds = new Rectangle(textX, 0, Math.Max(1, ClientSize.Width - textX), ClientSize.Height);
        TextRenderer.DrawText(
            g,
            Text ?? "",
            Font,
            textBounds,
            Enabled ? ForeColor : DialogPalette.Muted2,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

internal static class DialogUi
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static readonly Font BodyFont = new("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font BodySmallFont = new("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font StrongFont = new("Microsoft YaHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font SectionFont = new("Microsoft YaHei UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point);

    public static Label Label(string text, Font? font = null, Color? color = null, int marginBottom = 0)
    {
        return new Label
        {
            AutoSize = true,
            Text = text,
            Font = font ?? BodyFont,
            ForeColor = color ?? DialogPalette.Ink,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, marginBottom),
        };
    }

    public static Label Muted(string text, int maxWidth = 880)
    {
        return new Label
        {
            AutoSize = true,
            MaximumSize = new Size(maxWidth, 0),
            Text = text,
            Font = BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
        };
    }

    public static RoundedButton Button(string text, DialogButtonKind kind, string name, int minWidth = 92)
    {
        var button = new RoundedButton
        {
            Name = name,
            Text = text,
            Kind = kind,
            MinWidth = minWidth,
        };
        button.FitWidth();
        return button;
    }

    public static PictureBox AppIcon(int size)
    {
        var icon = TrayIconFactory.Create(size);
        var bitmap = icon.ToBitmap();
        icon.Dispose();
        var picture = new PictureBox
        {
            Name = "dialogAppIcon",
            Image = bitmap,
            Size = new Size(size, size),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 18, 0),
            TabStop = false,
            AccessibleName = "Fushi Study Bridge 图标",
        };
        picture.Disposed += (_, _) => bitmap.Dispose();
        return picture;
    }

    /// <summary>让对话框原生标题栏/任务栏与托盘图标保持一致，并在关闭时释放图标句柄。</summary>
    public static void ApplyWindowIcon(Form form)
    {
        var icon = TrayIconFactory.Create(32);
        form.Icon = icon;
        form.FormClosed += (_, _) => icon.Dispose();
    }

    /// <summary>
    /// Windows 11：保留原生标题栏、圆角与窗口阴影；把 DWM 在窗口四周绘制的 1px 边框颜色设置为
    /// 与对话框底色一致，使边框与内容背景融为一体。不能用 DWMWA_COLOR_NONE：那会抑制绘制后
    /// 留下 1px 透明边，深色桌面/窗口从后面透出来时看起来仍是一条黑线（0.4.1–0.4.3 的误判）。
    /// 旧版 Windows 忽略该属性，退回系统默认边框。
    /// </summary>
    public static void ApplyWindowChrome(Form form)
    {
        void Apply()
        {
            try
            {
                if (form.IsDisposed || !form.IsHandleCreated)
                {
                    return;
                }

                var corner = DwmwcpRound;
                _ = DwmSetWindowAttribute(form.Handle, DwmwaWindowCornerPreference, ref corner, sizeof(int));

                // COLORREF = 0x00BBGGRR；跟随对话框自身不透明底色，三个二级窗口当前都是 DialogPalette.Background。
                var border = ToColorRef(form.BackColor);
                _ = DwmSetWindowAttribute(form.Handle, DwmwaBorderColor, ref border, sizeof(int));
            }
            catch
            {
                // 旧版 Windows 没有该 DWM 属性：保留默认边框。
            }
        }

        form.HandleCreated += (_, _) => Apply();
        form.Shown += (_, _) => Apply();
    }

    /// <summary>把不透明背景色转成 Win32 COLORREF（0x00BBGGRR）；透明/异常输入回退 DialogPalette.Background。</summary>
    public static int ToColorRef(Color color)
    {
        var opaque = color.A == 255 ? color : DialogPalette.Background;
        return opaque.R | (opaque.G << 8) | (opaque.B << 16);
    }

    /// <summary>品牌横幅：左侧应用图标，右侧为眉题、页面标题与一句说明。</summary>
    public static DialogHeaderPanel Header(string title, string subtitle, int iconSize = 58)
    {
        var header = new DialogHeaderPanel();
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, iconSize + 18));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        header.Controls.Add(AppIcon(iconSize), 0, 0);

        var text = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        text.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        text.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        text.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        text.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var eyebrow = new Label
        {
            AutoSize = true,
            Text = "FUSHI STUDY BRIDGE",
            Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = DialogPalette.PrimaryBright,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 2),
            Dock = DockStyle.Fill,
        };
        var heading = new Label
        {
            AutoSize = true,
            Text = title,
            Font = new Font("Microsoft YaHei UI", 19F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = DialogPalette.Ink,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4),
            Dock = DockStyle.Fill,
        };
        var sub = new Label
        {
            AutoSize = true,
            Text = subtitle,
            Font = new Font("Microsoft YaHei UI", 9.3F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = DialogPalette.InkSoft,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Dock = DockStyle.Fill,
        };
        text.Controls.Add(eyebrow, 0, 0);
        text.Controls.Add(heading, 0, 1);
        text.Controls.Add(sub, 0, 2);
        header.Controls.Add(text, 1, 0);
        return header;
    }

    public static RoundedPanel Card(string name)
    {
        return new RoundedPanel
        {
            Name = name,
            Dock = DockStyle.Fill,
            FillColor = DialogPalette.Surface,
            BorderColor = DialogPalette.Line,
            BorderWidth = 1f,
            CornerRadius = 16,
            Padding = new Padding(20, 16, 20, 16),
            Margin = new Padding(0),
        };
    }

    public static FlowLayoutPanel Footer(params Control[] controlsRightToLeft)
    {
        var footer = new FlowLayoutPanel
        {
            Name = "dialogFooter",
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = DialogPalette.Background,
            Margin = new Padding(0, 14, 0, 0),
            Padding = new Padding(0),
        };
        foreach (var control in controlsRightToLeft)
        {
            footer.Controls.Add(control);
        }

        return footer;
    }
}
