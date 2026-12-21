using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

internal enum TrayConnectionState
{
    Waiting,
    Connected,
    ServerError,
}

internal static class TrayMenuPalette
{
    public static readonly Color Surface = Color.FromArgb(250, 251, 253);
    public static readonly Color Border = Color.FromArgb(219, 226, 236);
    public static readonly Color TextPrimary = Color.FromArgb(28, 40, 54);
    public static readonly Color TextSelected = Color.FromArgb(26, 70, 112);
    public static readonly Color Icon = Color.FromArgb(48, 84, 126);
    public static readonly Color Hover = Color.FromArgb(235, 243, 252);
    public static readonly Color Separator = Color.FromArgb(228, 234, 242);
    public static readonly Color Muted = Color.FromArgb(122, 136, 152);
    public static readonly Color ChipBackground = Color.FromArgb(240, 244, 249);
    public static readonly Color ChipBorder = Color.FromArgb(224, 231, 240);
    public static readonly Color ChipText = Color.FromArgb(88, 104, 123);
    public static readonly Color DangerText = Color.FromArgb(158, 58, 58);
    public static readonly Color DangerSelectedText = Color.FromArgb(148, 40, 40);
    public static readonly Color DangerHover = Color.FromArgb(253, 238, 238);
    public static readonly Color Connected = Color.FromArgb(24, 150, 100);
    public static readonly Color Waiting = Color.FromArgb(190, 133, 28);
    public static readonly Color Error = Color.FromArgb(198, 68, 68);
}

internal static class TrayMenuGeometry
{
    public static GraphicsPath CreateRoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0)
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
}

internal static class TrayMenuGlyphs
{
    private static readonly string IconFontFamily = PickIconFont();

    public static Bitmap Render(int codePoint, Color color, int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using var font = new Font(IconFontFamily, size * 0.82f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        graphics.DrawString(char.ConvertFromUtf32(codePoint), font, brush, new RectangleF(0, 0, size, size), format);
        return bitmap;
    }

    private static string PickIconFont()
    {
        try
        {
            using var installed = new InstalledFontCollection();
            var names = installed.Families;
            foreach (var candidate in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets", "Segoe UI Symbol" })
            {
                foreach (var family in names)
                {
                    if (string.Equals(family.Name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }
            }
        }
        catch
        {
            // 字体枚举失败时退回 GDI+ 默认字体。
        }

        return "Segoe UI Symbol";
    }
}

/// <summary>
/// 托盘右键菜单：一个自绘的圆角浮层（WinForms 无边框 Form），包含应用状态头部、
/// 分组分隔线、矢量图标、右对齐热键徽标以及悬停/键盘高亮。相比默认 ContextMenuStrip
/// 可以完全控制排版；定位、点击外部关闭与键盘操作都由本类处理。
/// </summary>
internal sealed class TrayMenu : Form
{
    private const int LogicalWidth = 352;
    private const int LogicalPadding = 8;
    private const int LogicalHeaderHeight = 60;
    private const int LogicalItemHeight = 36;
    private const int LogicalSeparatorHeight = 9;
    private const int LogicalCornerRadius = 12;

    private sealed class MenuRow
    {
        public string Text { get; init; } = "";
        public int? GlyphCodePoint { get; init; }
        public Action Action { get; init; } = () => { };
        public bool IsDanger { get; init; }
        public int Top { get; init; }
        public int Height { get; init; }
        public string? HotkeyText { get; set; }
    }

    private readonly float _scale;
    private readonly List<MenuRow> _rows = new();
    private readonly List<int> _separatorCenters = new();
    private readonly Dictionary<int, Bitmap> _icons = new();
    private readonly Bitmap _headerIcon;
    private readonly Font _titleFont;
    private readonly Font _statusFont;
    private readonly Font _versionFont;
    private readonly Font _itemFont;
    private readonly Font _chipFont;
    private MenuRow? _sendContextRow;
    private MenuRow? _sendCurrentRow;
    private string _statusText = "等待扩展连接";
    private Color _statusColor = TrayMenuPalette.Waiting;
    private int _hoverIndex = -1;
    private int _pressedIndex = -1;

    public event EventHandler? Opening;

    public TrayMenu(
        Action sendContext,
        Action sendCurrent,
        Action copyPair,
        Action reload,
        Action promptEditor,
        Action hotkeyEditor,
        Action traySettings,
        Action exit)
    {
        _scale = DetectScale();

        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = TrayMenuPalette.Surface;
        Text = "Fushi Study Bridge";
        AccessibleName = "Fushi Study Bridge 托盘菜单";
        AccessibleRole = AccessibleRole.MenuPopup;

        _titleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point);
        _statusFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        _versionFont = new Font("Segoe UI", 8.25F, FontStyle.Regular, GraphicsUnit.Point);
        _itemFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        _chipFont = new Font("Segoe UI", 8.25F, FontStyle.Regular, GraphicsUnit.Point);
        using var headerIcon = TrayIconFactory.Create(S(40));
        _headerIcon = headerIcon.ToBitmap();

        var y = S(LogicalPadding) + S(LogicalHeaderHeight);
        AddSeparator(ref y);
        _sendContextRow = AddRow(ref y, "发送当前字幕（带上下文）", 0xE724, sendContext);
        _sendCurrentRow = AddRow(ref y, "仅当前句", 0xE8BD, sendCurrent);
        AddSeparator(ref y);
        AddRow(ref y, "复制配对地址", 0xE71B, copyPair);
        AddRow(ref y, "重新加载设置", 0xE72C, reload);
        AddRow(ref y, "自定义提示词", 0xE70F, promptEditor);
        AddRow(ref y, "自定义快捷键", 0xE765, hotkeyEditor);
        AddRow(ref y, "弹窗设置", 0xE713, traySettings);
        AddSeparator(ref y);
        AddRow(ref y, "退出", 0xE7E8, exit, isDanger: true);

        Width = S(LogicalWidth);
        Height = y + S(LogicalPadding);
        MinimumSize = Size;
        MaximumSize = Size;
    }

    public void SetConnectionState(TrayConnectionState state, int clientCount = 0, string? versionNotice = null)
    {
        var (text, color) = state switch
        {
            TrayConnectionState.Connected => (
                clientCount > 1 ? $"已连接扩展（{clientCount}）" : "已连接扩展",
                TrayMenuPalette.Connected),
            TrayConnectionState.ServerError => ("服务未启动 · 请查看日志", TrayMenuPalette.Error),
            _ => ("等待扩展连接", TrayMenuPalette.Waiting),
        };

        if (state == TrayConnectionState.Connected && !string.IsNullOrWhiteSpace(versionNotice))
        {
            text = versionNotice!;
            color = TrayMenuPalette.Waiting;
        }

        if (_statusText == text && _statusColor == color)
        {
            return;
        }

        _statusText = text;
        _statusColor = color;
        AccessibleDescription = "状态：" + text;
        if (Visible)
        {
            Invalidate();
        }
    }

    public void SetHotkeys(string? contextHotkey, string? currentHotkey)
    {
        if (_sendContextRow != null)
        {
            _sendContextRow.HotkeyText = FormatHotkey(contextHotkey);
        }

        if (_sendCurrentRow != null)
        {
            _sendCurrentRow.HotkeyText = FormatHotkey(currentHotkey);
        }

        if (Visible)
        {
            Invalidate();
        }
    }

    public void ShowMenuAtCursor()
    {
        ShowAt(Cursor.Position);
    }

    public void ShowAt(Point anchor)
    {
        if (Visible)
        {
            return;
        }

        Opening?.Invoke(this, EventArgs.Empty);
        PositionNear(anchor);
        _hoverIndex = -1;
        _pressedIndex = -1;
        Show();
        Activate();
        Focus();
        Invalidate();
    }

    public void HideMenu()
    {
        _hoverIndex = -1;
        _pressedIndex = -1;
        if (Visible)
        {
            Hide();
        }
    }

    private void PositionNear(Point anchor)
    {
        var workArea = Screen.FromPoint(anchor).WorkingArea;
        var gap = S(8);
        var x = anchor.X - Width + S(12);
        var y = anchor.Y - Height - gap;

        if (x + Width > workArea.Right - gap)
        {
            x = workArea.Right - gap - Width;
        }

        if (x < workArea.Left + gap)
        {
            x = workArea.Left + gap;
        }

        if (y < workArea.Top + gap)
        {
            y = anchor.Y + S(20);
        }

        if (y + Height > workArea.Bottom - gap)
        {
            y = workArea.Bottom - gap - Height;
        }

        if (y < workArea.Top + gap)
        {
            y = workArea.Top + gap;
        }

        Location = new Point(x, y);
    }

    private MenuRow AddRow(ref int y, string text, int? glyphCodePoint, Action action, bool isDanger = false)
    {
        var row = new MenuRow
        {
            Text = text,
            GlyphCodePoint = glyphCodePoint,
            Action = action,
            IsDanger = isDanger,
            Top = y,
            Height = S(LogicalItemHeight),
        };
        _rows.Add(row);

        if (glyphCodePoint != null)
        {
            var glyphColor = isDanger ? Color.FromArgb(170, 66, 66) : TrayMenuPalette.Icon;
            _icons[glyphCodePoint.Value] = TrayMenuGlyphs.Render(glyphCodePoint.Value, glyphColor, S(20));
        }

        y += S(LogicalItemHeight);
        return row;
    }

    private void AddSeparator(ref int y)
    {
        _separatorCenters.Add(y + S(LogicalSeparatorHeight) / 2);
        y += S(LogicalSeparatorHeight);
    }

    private static string FormatHotkey(string? hotkey)
        => string.IsNullOrWhiteSpace(hotkey) ? "未启用" : hotkey.Trim();

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
            parameters.ClassStyle |= 0x00020000; // CS_DROPSHADOW：轻量系统阴影
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRoundedRegion();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        if (IsDisposed || Disposing || Width <= 0 || Height <= 0)
        {
            return;
        }

        using var path = TrayMenuGeometry.CreateRoundedRectangle(
            new RectangleF(0, 0, Width, Height),
            S(LogicalCornerRadius));
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        Focus();
        Invalidate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HideMenu();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideMenu();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.Clear(TrayMenuPalette.Surface);

        using (var borderPath = TrayMenuGeometry.CreateRoundedRectangle(
                   new RectangleF(0.5f, 0.5f, Math.Max(1, Width - 1), Math.Max(1, Height - 1)),
                   S(LogicalCornerRadius)))
        using (var borderPen = new Pen(TrayMenuPalette.Border, 1f))
        {
            graphics.DrawPath(borderPen, borderPath);
        }

        DrawHeader(graphics);

        foreach (var centerY in _separatorCenters)
        {
            using var pen = new Pen(TrayMenuPalette.Separator, 1f);
            graphics.DrawLine(pen, S(18), centerY, Width - S(18), centerY);
        }

        for (var i = 0; i < _rows.Count; i++)
        {
            DrawRow(graphics, _rows[i], i);
        }
    }

    private void DrawHeader(Graphics graphics)
    {
        var top = S(LogicalPadding);
        var iconRect = new Rectangle(S(16), top + S(10), S(40), S(40));
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(_headerIcon, iconRect);
        graphics.InterpolationMode = InterpolationMode.Default;

        var titleRect = new Rectangle(S(68), top + S(6), Width - S(68) - S(80), S(26));
        TextRenderer.DrawText(
            graphics,
            "Fushi Study Bridge",
            _titleFont,
            titleRect,
            TrayMenuPalette.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        var version = "v" + BridgeInfo.Version;
        var versionSize = TextRenderer.MeasureText(
            graphics,
            version,
            _versionFont,
            new Size(1000, 100),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(
            graphics,
            version,
            _versionFont,
            new Point(Width - S(16) - versionSize.Width, top + S(12)),
            TrayMenuPalette.Muted,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        var dotSize = Math.Max(4, S(8));
        var dotRect = new Rectangle(S(68), top + S(42) - dotSize / 2, dotSize, dotSize);
        using (var dotBrush = new SolidBrush(_statusColor))
        {
            graphics.FillEllipse(dotBrush, dotRect);
        }

        var statusRect = new Rectangle(S(82), top + S(31), Width - S(82) - S(24), S(24));
        TextRenderer.DrawText(
            graphics,
            _statusText,
            _statusFont,
            statusRect,
            _statusColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    private void DrawRow(Graphics graphics, MenuRow row, int index)
    {
        var selected = index == _hoverIndex;
        if (selected)
        {
            var hoverBounds = new RectangleF(S(8), row.Top, Width - S(16), row.Height);
            using var hoverPath = TrayMenuGeometry.CreateRoundedRectangle(hoverBounds, S(8));
            using var hoverBrush = new SolidBrush(row.IsDanger ? TrayMenuPalette.DangerHover : TrayMenuPalette.Hover);
            graphics.FillPath(hoverBrush, hoverPath);
        }

        if (row.GlyphCodePoint != null && _icons.TryGetValue(row.GlyphCodePoint.Value, out var icon))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(
                icon,
                new Rectangle(S(20), row.Top + (row.Height - S(20)) / 2, S(20), S(20)));
            graphics.InterpolationMode = InterpolationMode.Default;
        }

        var chipBounds = MeasureHotkeyChip(graphics, row.HotkeyText);
        if (chipBounds.Width > 0)
        {
            chipBounds.Y = row.Top + (row.Height - chipBounds.Height) / 2;
        }

        var textRight = chipBounds.Width > 0 ? chipBounds.Left - S(10) : Width - S(20);
        var textRect = new Rectangle(S(50), row.Top, Math.Max(1, textRight - S(50)), row.Height);
        var textColor = row.IsDanger
            ? (selected ? TrayMenuPalette.DangerSelectedText : TrayMenuPalette.DangerText)
            : (selected ? TrayMenuPalette.TextSelected : TrayMenuPalette.TextPrimary);
        TextRenderer.DrawText(
            graphics,
            row.Text,
            _itemFont,
            textRect,
            textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        if (chipBounds.Width > 0)
        {
            DrawHotkeyChip(graphics, row.HotkeyText!, chipBounds);
        }
    }

    private Rectangle MeasureHotkeyChip(Graphics graphics, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Rectangle.Empty;
        }

        var textSize = TextRenderer.MeasureText(
            graphics,
            text,
            _chipFont,
            new Size(S(230), S(22)),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        var chipHeight = S(22);
        var chipWidth = textSize.Width + S(16);
        return new Rectangle(Width - S(18) - chipWidth, 0, chipWidth, chipHeight);
    }

    private void DrawHotkeyChip(Graphics graphics, string text, Rectangle chipBounds)
    {
        using var path = TrayMenuGeometry.CreateRoundedRectangle(chipBounds, S(6));
        using var background = new SolidBrush(TrayMenuPalette.ChipBackground);
        using var border = new Pen(TrayMenuPalette.ChipBorder, 1f);
        graphics.FillPath(background, path);
        graphics.DrawPath(border, path);

        TextRenderer.DrawText(
            graphics,
            text,
            _chipFont,
            chipBounds,
            TrayMenuPalette.ChipText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                HideMenu();
                return true;
            case Keys.Down:
                MoveHover(1);
                return true;
            case Keys.Up:
                MoveHover(-1);
                return true;
            case Keys.Enter:
                if (_hoverIndex >= 0 && _hoverIndex < _rows.Count)
                {
                    ActivateRow(_hoverIndex);
                }
                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = HitTest(e.Location);
        if (index != _hoverIndex)
        {
            _hoverIndex = index;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pressedIndex < 0 && _hoverIndex != -1)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        _pressedIndex = HitTest(e.Location);
        if (_pressedIndex >= 0)
        {
            _hoverIndex = _pressedIndex;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        var index = HitTest(e.Location);
        var pressed = _pressedIndex;
        _pressedIndex = -1;
        if (index >= 0 && index == pressed)
        {
            ActivateRow(index);
        }
    }

    internal void PreviewHover(int index)
    {
        _hoverIndex = index;
        Invalidate();
    }

    private void MoveHover(int step)
    {
        if (_rows.Count == 0)
        {
            return;
        }

        var index = _hoverIndex;
        if (index < 0)
        {
            index = step > 0 ? 0 : _rows.Count - 1;
        }
        else
        {
            index = (index + step + _rows.Count) % _rows.Count;
        }

        _hoverIndex = index;
        Invalidate();
    }

    private int HitTest(Point point)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (point.Y >= row.Top && point.Y < row.Top + row.Height)
            {
                return i;
            }
        }

        return -1;
    }

    private void ActivateRow(int index)
    {
        var action = _rows[index].Action;
        Hide();
        _hoverIndex = -1;
        _pressedIndex = -1;
        BeginInvoke(action);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var icon in _icons.Values)
            {
                icon.Dispose();
            }

            _icons.Clear();
            _headerIcon.Dispose();
            _titleFont.Dispose();
            _statusFont.Dispose();
            _versionFont.Dispose();
            _itemFont.Dispose();
            _chipFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private int S(int logicalPixels) => (int)Math.Round(logicalPixels * _scale);

    private static float DetectScale()
    {
        try
        {
            using var graphics = Graphics.FromHwnd(IntPtr.Zero);
            return Math.Clamp(graphics.DpiX / 96f, 1f, 3f);
        }
        catch
        {
            return 1f;
        }
    }
}
