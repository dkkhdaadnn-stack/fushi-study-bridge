using System.Drawing;
using System.Windows.Forms;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“托盘设置…”打开的设置窗口：目前包含“右下角弹窗通知”开关。
/// 只负责编辑与取值；持久化和立即生效由 TrayApplicationContext 完成。
/// </summary>
internal sealed class TraySettingsDialog : Form
{
    private readonly ToggleSwitch _notifyCheck;
    private readonly Label _stateLabel;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _cancelButton;

    public TraySettingsDialog(bool showBalloonNotifications)
    {
        Name = "traySettingsDialog";
        Text = "Fushi Study Bridge";
        AccessibleName = "托盘设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(700, 410);
        Font = DialogUi.BodyFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = DialogPalette.Background;
        DoubleBuffered = true;
        KeyPreview = true;

        _notifyCheck = new ToggleSwitch
        {
            Name = "showBalloonNotificationsCheck",
            AccessibleName = "显示右下角弹窗通知",
            AccessibleDescription = "开启后，托盘助手在发送成功、复制到剪贴板或出错时显示右下角气泡；关闭后只写日志和更新状态。",
            Text = "右下角弹窗通知",
            Checked = showBalloonNotifications,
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

        _saveButton = DialogUi.Button("保存", DialogButtonKind.Primary, "saveTraySettingsButton");
        _cancelButton = DialogUi.Button("取消", DialogButtonKind.Secondary, "cancelTraySettingsButton");
        _saveButton.Margin = new Padding(10, 0, 0, 0);
        _cancelButton.Margin = new Padding(10, 0, 0, 0);

        BuildLayout();
        DialogUi.ApplyWindowIcon(this);

        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        _notifyCheck.CheckedChanged += (_, _) => UpdateState();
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
    }

    /// <summary>对话框确认后的“右下角弹窗通知”开关值。</summary>
    public bool ShowBalloonNotificationsValue => _notifyCheck.Checked;

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Name = "traySettingsRoot",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = DialogUi.Header(
            "托盘设置",
            "管理托盘助手的本机设置，保存后立即生效；不会修改 Fushi 本体、书库或字幕文件。",
            56);
        header.Name = "traySettingsHeader";

        var body = new TableLayoutPanel
        {
            Name = "traySettingsBody",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(24, 16, 24, 4),
            Margin = new Padding(0),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.Controls.Add(BuildNotificationCard(), 0, 0);
        body.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 1);

        var buttonRow = DialogUi.Footer(_saveButton, _cancelButton);
        buttonRow.Name = "traySettingsButtons";

        var footer = new TableLayoutPanel
        {
            Name = "traySettingsFooter",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(26, 10, 24, 18),
            Margin = new Padding(0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var footerNote = DialogUi.Muted("提示词与快捷键仍可在托盘菜单「自定义提示词…」「自定义快捷键…」中修改。");
        footerNote.Anchor = AnchorStyles.Left;
        footerNote.BackColor = DialogPalette.Background;
        footer.Controls.Add(footerNote, 0, 0);
        footer.Controls.Add(buttonRow, 1, 0);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(body, 0, 1);
        root.Controls.Add(footer, 0, 2);
        Controls.Add(root);
    }

    private RoundedPanel BuildNotificationCard()
    {
        var card = DialogUi.Card("notificationCard");
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.Padding = new Padding(20, 16, 20, 17);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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
            MaximumSize = new Size(560, 0),
            Font = DialogUi.BodyFont,
            ForeColor = DialogPalette.InkSoft,
            BackColor = DialogPalette.Surface,
            Margin = new Padding(0, 8, 0, 0),
            Text = "开启后，发送成功、复制到剪贴板或出错时，托盘助手会在屏幕右下角弹出气泡提醒。关闭后不再弹出这些气泡；日志、托盘菜单状态以及扩展的「最近错误」仍会保留。",
            Dock = DockStyle.Fill,
        };

        var info = new RoundedPanel
        {
            Name = "notificationInfo",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FillColor = DialogPalette.PrimarySoft,
            BorderColor = DialogPalette.IndigoLine,
            CornerRadius = 12,
            BorderWidth = 1f,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 12, 0, 0),
        };
        var infoLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.PrimaryStrong,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Text = "保存后立即生效，无需重启或重新配对。该开关只保存在本机 settings.json，不写入浏览器扩展，也不会发送到任何服务器。",
            Dock = DockStyle.Fill,
        };
        info.Controls.Add(infoLabel);

        inner.Controls.Add(toggleRow, 0, 0);
        inner.Controls.Add(description, 0, 1);
        inner.Controls.Add(info, 0, 2);
        card.Controls.Add(inner);
        return card;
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
}
