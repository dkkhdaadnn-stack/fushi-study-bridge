using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“弹窗设置”打开的窗口：总开关 + 按通知类型开关。
/// 只负责编辑与取值；持久化、实时生效由 TrayApplicationContext 完成。
/// </summary>
internal sealed class TraySettingsDialog : Form
{
    private readonly ToggleSwitch _notifyCheck;
    private readonly ToggleSwitch _sendStatusCheck;
    private readonly ToggleSwitch _actionsCheck;
    private readonly ToggleSwitch _warningsCheck;
    private readonly ToggleSwitch _errorsCheck;
    private readonly ToggleSwitch _startupCheck;
    private readonly Label _sendStatusDescription;
    private readonly Label _actionsDescription;
    private readonly Label _warningsDescription;
    private readonly Label _errorsDescription;
    private readonly Label _startupDescription;
    private readonly Label _stateLabel;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _cancelButton;
    private readonly List<(ToggleSwitch Toggle, Label Description)> _categoryControls = new();
    private TableLayoutPanel _root = null!;
    private DialogHeaderPanel _headerPanel = null!;
    private TableLayoutPanel _bodyPanel = null!;
    private RoundedPanel _masterCard = null!;
    private RoundedPanel _categoriesCard = null!;
    private TableLayoutPanel _footerPanel = null!;

    public TraySettingsDialog(BridgeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Name = "traySettingsDialog";
        Text = "Fushi Study Bridge";
        AccessibleName = "弹窗设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(900, 716);
        Font = DialogUi.BodyFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = DialogPalette.Background;
        DoubleBuffered = true;
        KeyPreview = true;

        _notifyCheck = new ToggleSwitch
        {
            Name = "showBalloonNotificationsCheck",
            AccessibleName = "右下角弹窗通知",
            AccessibleDescription = "总开关。关闭后不再弹出任何右下角气泡；日志、托盘菜单状态以及扩展的「最近错误」仍会保留。",
            Text = "右下角弹窗通知",
            Checked = settings.ShowBalloonNotifications,
            Dock = DockStyle.Fill,
            Height = 38,
            Margin = new Padding(0),
        };
        _stateLabel = new Label
        {
            Name = "notifyStateLabel",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = DialogPalette.Success,
            BackColor = Color.White,
            Text = "● 已开启",
            TextAlign = ContentAlignment.MiddleRight,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(12, 0, 0, 0),
        };

        (_sendStatusCheck, _sendStatusDescription) = CreateCategoryToggle(
            "showBalloonSendStatusCheck",
            "发送结果",
            settings.ShowBalloonSendStatus,
            "已发送到 DeepSeek、正忙已排队、扩展已处理，以及未连接时「提示词已复制」。");
        (_actionsCheck, _actionsDescription) = CreateCategoryToggle(
            "showBalloonActionsCheck",
            "操作成功提示",
            settings.ShowBalloonActions,
            "提示词 / 快捷键 / 弹窗设置已保存、配对地址已复制、设置已重新加载。");
        (_warningsCheck, _warningsDescription) = CreateCategoryToggle(
            "showBalloonWarningsCheck",
            "提醒与警告",
            settings.ShowBalloonWarnings,
            "当前没有字幕、Fushi 未运行或未就绪、读取超时、快捷键部分未生效、服务未启动，以及启动/重载时的提醒。");
        (_errorsCheck, _errorsDescription) = CreateCategoryToggle(
            "showBalloonErrorsCheck",
            "失败与错误",
            settings.ShowBalloonErrors,
            "发送失败、剪贴板 / 读取 / 保存失败、服务启动失败、意外错误以及启动/重载时的错误。");
        (_startupCheck, _startupDescription) = CreateCategoryToggle(
            "showBalloonStartupCheck",
            "启动提示",
            settings.ShowBalloonStartup,
            "首次启动的配对与使用引导；启动检查中的警告、错误分别归入上面两类。");

        _saveButton = DialogUi.Button("保存", DialogButtonKind.Primary, "saveTraySettingsButton");
        _cancelButton = DialogUi.Button("取消", DialogButtonKind.Secondary, "cancelTraySettingsButton");
        _saveButton.Margin = new Padding(10, 0, 0, 0);
        _cancelButton.Margin = new Padding(10, 0, 0, 0);

        BuildLayout();
        DialogUi.ApplyWindowIcon(this);
        DialogUi.ApplyWindowChrome(this);

        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        _notifyCheck.CheckedChanged += (_, _) =>
        {
            UpdateState();
            UpdateCategoryAvailability();
        };
        _saveButton.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        _cancelButton.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        Shown += (_, _) => _notifyCheck.Focus();
        UpdateState();
        UpdateCategoryAvailability();
    }

    /// <summary>总开关。</summary>
    public bool ShowBalloonNotificationsValue => _notifyCheck.Checked;

    public bool ShowBalloonSendStatusValue => _sendStatusCheck.Checked;

    public bool ShowBalloonActionsValue => _actionsCheck.Checked;

    public bool ShowBalloonWarningsValue => _warningsCheck.Checked;

    public bool ShowBalloonErrorsValue => _errorsCheck.Checked;

    public bool ShowBalloonStartupValue => _startupCheck.Checked;

    private static (ToggleSwitch Toggle, Label Description) CreateCategoryToggle(string name, string title, bool initial, string description)
    {
        var toggle = new ToggleSwitch
        {
            Name = name,
            AccessibleName = title,
            AccessibleDescription = description,
            Text = title,
            Checked = initial,
            Dock = DockStyle.Fill,
            Height = 32,
            Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point),
            Margin = new Padding(0),
        };
        var descriptionLabel = new Label
        {
            Name = name + "Description",
            Text = description,
            AutoSize = true,
            MaximumSize = new Size(338, 0),
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 6),
        };
        return (toggle, descriptionLabel);
    }

    private void BuildLayout()
    {
        _root = new TableLayoutPanel
        {
            Name = "traySettingsRoot",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _headerPanel = DialogUi.Header(
            "弹窗设置",
            "选择右下角气泡要显示哪些提醒：先开启总开关，再按通知类型细化。设置只保存在本机 settings.json，保存后立即生效。",
            56);
        _headerPanel.Name = "traySettingsHeader";

        _bodyPanel = new TableLayoutPanel
        {
            Name = "traySettingsBody",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24, 14, 24, 4),
            Margin = new Padding(0),
        };
        _bodyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _bodyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _bodyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _bodyPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _masterCard = BuildMasterCard();
        _masterCard.Margin = new Padding(0, 0, 0, 12);
        _categoriesCard = BuildCategoriesCard();
        _categoriesCard.Margin = new Padding(0);

        _bodyPanel.Controls.Add(_masterCard, 0, 0);
        _bodyPanel.Controls.Add(_categoriesCard, 0, 1);
        _bodyPanel.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0) }, 0, 2);

        var buttonRow = DialogUi.Footer(_saveButton, _cancelButton);
        buttonRow.Name = "traySettingsButtons";

        _footerPanel = new TableLayoutPanel
        {
            Name = "traySettingsFooter",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(26, 8, 24, 16),
            Margin = new Padding(0),
        };
        _footerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _footerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _footerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footerNote = DialogUi.Muted("仅保存在本机 settings.json，不写入浏览器扩展；不会上传到任何服务器。");
        footerNote.Anchor = AnchorStyles.Left;
        footerNote.BackColor = DialogPalette.Background;
        _footerPanel.Controls.Add(footerNote, 0, 0);
        _footerPanel.Controls.Add(buttonRow, 1, 0);

        _root.Controls.Add(_headerPanel, 0, 0);
        _root.Controls.Add(_bodyPanel, 0, 1);
        _root.Controls.Add(_footerPanel, 0, 2);
        Controls.Add(_root);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FitHeightToContent();
    }

    /// <summary>按实际内容收缩窗口高度，避免高 DPI 下自动缩放后留出大片空白；同时限制在工作区高度内。</summary>
    private void FitHeightToContent()
    {
        if (IsDisposed)
        {
            return;
        }

        SuspendLayout();
        try
        {
            _root.PerformLayout();
            _bodyPanel.PerformLayout();
            _masterCard.PerformLayout();
            _categoriesCard.PerformLayout();
            _footerPanel.PerformLayout();

            var contentHeight = _headerPanel.Height
                                + _bodyPanel.Padding.Top
                                + _masterCard.Height
                                + _masterCard.Margin.Bottom
                                + _categoriesCard.Height
                                + _bodyPanel.Padding.Bottom
                                + _footerPanel.Height;
            var workingArea = Screen.FromControl(this).WorkingArea;
            var targetClientHeight = Math.Min(contentHeight, Math.Max(400, workingArea.Height - 24));
            if (ClientSize.Height != targetClientHeight)
            {
                ClientSize = new Size(ClientSize.Width, targetClientHeight);
                Location = new Point(
                    workingArea.Left + Math.Max(0, (workingArea.Width - Width) / 2),
                    workingArea.Top + Math.Max(0, (workingArea.Height - Height) / 2));
            }
        }
        finally
        {
            ResumeLayout(true);
        }
    }

    private RoundedPanel BuildMasterCard()
    {
        var card = DialogUi.Card("notificationMasterCard");
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.Padding = new Padding(20, 13, 20, 13);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var toggleRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        toggleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toggleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toggleRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        toggleRow.Controls.Add(_notifyCheck, 0, 0);
        toggleRow.Controls.Add(_stateLabel, 1, 0);

        var description = new Label
        {
            Name = "notificationDescription",
            AutoSize = true,
            MaximumSize = new Size(800, 0),
            Font = DialogUi.BodyFont,
            ForeColor = DialogPalette.InkSoft,
            BackColor = DialogPalette.Surface,
            Margin = new Padding(0, 7, 0, 0),
            Text = "总开关关闭后不再弹出任何右下角气泡；日志、托盘菜单状态、扩展 popup 与「最近错误」仍会保留。",
            Dock = DockStyle.Fill,
        };

        inner.Controls.Add(toggleRow, 0, 0);
        inner.Controls.Add(description, 0, 1);
        card.Controls.Add(inner);
        return card;
    }

    private RoundedPanel BuildCategoriesCard()
    {
        var card = DialogUi.Card("balloonCategoriesCard");
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.Padding = new Padding(20, 14, 20, 14);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var headerRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 8),
        };
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var title = DialogUi.Label("按通知类型显示", DialogUi.SectionFont, DialogPalette.Ink);
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        var hint = new Label
        {
            AutoSize = true,
            Text = "总开关关闭时全部停用；关闭的类型仍会写日志",
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(12, 0, 0, 0),
        };
        headerRow.Controls.Add(title, 0, 0);
        headerRow.Controls.Add(hint, 1, 0);

        var grid = new TableLayoutPanel
        {
            Name = "balloonCategoryGrid",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var sendTile = BuildCategoryTile("sendStatusTile", _sendStatusCheck, _sendStatusDescription);
        var actionsTile = BuildCategoryTile("actionsTile", _actionsCheck, _actionsDescription);
        var warningsTile = BuildCategoryTile("warningsTile", _warningsCheck, _warningsDescription);
        var errorsTile = BuildCategoryTile("errorsTile", _errorsCheck, _errorsDescription);
        var startupTile = BuildCategoryTile("startupTile", _startupCheck, _startupDescription);
        var infoTile = BuildInfoTile();

        sendTile.Margin = new Padding(0, 0, 8, 10);
        actionsTile.Margin = new Padding(8, 0, 0, 10);
        warningsTile.Margin = new Padding(0, 0, 8, 10);
        errorsTile.Margin = new Padding(8, 0, 0, 10);
        startupTile.Margin = new Padding(0, 0, 8, 0);
        infoTile.Margin = new Padding(8, 0, 0, 0);

        grid.Controls.Add(sendTile, 0, 0);
        grid.Controls.Add(actionsTile, 1, 0);
        grid.Controls.Add(warningsTile, 0, 1);
        grid.Controls.Add(errorsTile, 1, 1);
        grid.Controls.Add(startupTile, 0, 2);
        grid.Controls.Add(infoTile, 1, 2);

        _categoryControls.Add((_sendStatusCheck, _sendStatusDescription));
        _categoryControls.Add((_actionsCheck, _actionsDescription));
        _categoryControls.Add((_warningsCheck, _warningsDescription));
        _categoryControls.Add((_errorsCheck, _errorsDescription));
        _categoryControls.Add((_startupCheck, _startupDescription));

        inner.Controls.Add(headerRow, 0, 0);
        inner.Controls.Add(grid, 0, 1);
        card.Controls.Add(inner);
        return card;
    }

    private static RoundedPanel BuildCategoryTile(string name, ToggleSwitch toggle, Label description)
    {
        var tile = new RoundedPanel
        {
            Name = name,
            FillColor = DialogPalette.SurfaceSoft,
            BorderColor = Color.FromArgb(234, 238, 244),
            CornerRadius = 12,
            BorderWidth = 1f,
            Padding = new Padding(14, 9, 14, 7),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 94),
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.SurfaceSoft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        toggle.BackColor = Color.Transparent;
        inner.Controls.Add(toggle, 0, 0);
        inner.Controls.Add(description, 0, 1);
        tile.Controls.Add(inner);
        return tile;
    }

    private RoundedPanel BuildInfoTile()
    {
        var tile = new RoundedPanel
        {
            Name = "popupSettingsInfoTile",
            FillColor = DialogPalette.PrimarySoft,
            BorderColor = DialogPalette.IndigoLine,
            CornerRadius = 12,
            BorderWidth = 1f,
            Padding = new Padding(14, 11, 14, 9),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 94),
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.PrimarySoft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title = new Label
        {
            AutoSize = true,
            Text = "关闭某类后仍会保留",
            Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = DialogPalette.PrimaryStrong,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 1, 0, 3),
        };
        var desc = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(338, 0),
            Text = "日志照常写入，托盘菜单状态与扩展「最近错误」也会保留；实际发送和配对不受影响。",
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.PrimaryStrong,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
        };
        inner.Controls.Add(title, 0, 0);
        inner.Controls.Add(desc, 0, 1);
        tile.Controls.Add(inner);
        return tile;
    }

    private void UpdateState()
    {
        if (_notifyCheck.Checked)
        {
            _stateLabel.Text = "● 已开启";
            _stateLabel.ForeColor = DialogPalette.Success;
        }
        else
        {
            _stateLabel.Text = "○ 已关闭";
            _stateLabel.ForeColor = DialogPalette.Muted;
        }
    }

    private void UpdateCategoryAvailability()
    {
        var enabled = _notifyCheck.Checked;
        foreach (var (toggle, description) in _categoryControls)
        {
            toggle.Enabled = enabled;
            description.ForeColor = enabled ? DialogPalette.Muted : DialogPalette.Muted2;
        }
    }
}
