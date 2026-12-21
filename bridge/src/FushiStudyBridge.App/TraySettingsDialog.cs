using System.Drawing;
using System.Windows.Forms;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“托盘设置…”打开的设置窗口：目前包含“右下角弹窗通知”开关。
/// 只负责编辑与取值；持久化和立即生效由 TrayApplicationContext 完成。
/// </summary>
internal sealed class TraySettingsDialog : Form
{
    private readonly CheckBox _notifyCheck;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;

    public TraySettingsDialog(bool showBalloonNotifications)
    {
        Name = "traySettingsDialog";
        Text = "Fushi Study Bridge — 托盘设置";
        AccessibleName = "托盘设置";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(247, 249, 252);
        ClientSize = new Size(620, 356);
        KeyPreview = true;

        _notifyCheck = new CheckBox
        {
            Name = "showBalloonNotificationsCheck",
            AccessibleName = "显示右下角弹窗通知",
            AccessibleDescription = "开启后，托盘助手在发送成功、复制到剪贴板或出错时显示右下角气泡；关闭后只写日志和更新状态。",
            Text = "显示右下角弹窗通知（推荐）",
            AutoSize = true,
            Checked = showBalloonNotifications,
            Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(28, 40, 54),
            BackColor = Color.White,
            UseVisualStyleBackColor = false,
            Margin = new Padding(0),
        };
        _saveButton = new Button
        {
            Name = "saveTraySettingsButton",
            Text = "保存",
            AutoSize = true,
            MinimumSize = new Size(92, 32),
            Margin = new Padding(6, 0, 0, 0),
        };
        _cancelButton = new Button
        {
            Name = "cancelTraySettingsButton",
            Text = "取消",
            AutoSize = true,
            MinimumSize = new Size(92, 32),
            Margin = new Padding(6, 0, 0, 0),
        };

        BuildLayout();

        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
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
    }

    /// <summary>对话框确认后的“右下角弹窗通知”开关值。</summary>
    public bool ShowBalloonNotificationsValue => _notifyCheck.Checked;

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Name = "traySettingsRoot",
            Dock = DockStyle.Fill,
            Padding = new Padding(24, 20, 24, 18),
            ColumnCount = 1,
            RowCount = 6,
            BackColor = BackColor,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 13.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(28, 40, 54),
            Margin = new Padding(0, 0, 0, 4),
            Text = "托盘设置",
        };
        var intro = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(572, 0),
            ForeColor = Color.FromArgb(77, 91, 108),
            Margin = new Padding(0, 0, 0, 14),
            Text = "管理桌面托盘助手自己的行为。设置保存在本机 settings.json，保存后立即生效；不会修改 Fushi 本体、书库或字幕文件。",
        };

        var card = BuildNotificationCard();

        var foot = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(572, 0),
            ForeColor = Color.FromArgb(120, 134, 151),
            Margin = new Padding(0, 12, 0, 0),
            Text = "提示词与快捷键仍可在托盘菜单的「自定义提示词…」「自定义快捷键…」里修改。关闭通知后，日志、托盘状态和扩展的「最近错误」仍可用于排查。",
        };

        var buttonBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 14, 0, 0),
        };
        buttonBar.Controls.Add(_saveButton);
        buttonBar.Controls.Add(_cancelButton);

        root.Controls.Add(title, 0, 0);
        root.Controls.Add(intro, 0, 1);
        root.Controls.Add(card, 0, 2);
        root.Controls.Add(foot, 0, 3);
        root.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 4);
        root.Controls.Add(buttonBar, 0, 5);
        Controls.Add(root);
    }

    private Panel BuildNotificationCard()
    {
        var card = new Panel
        {
            Name = "notificationCard",
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(18, 16, 18, 15),
            Margin = new Padding(0),
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.White,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var description = new Label
        {
            Name = "notificationDescription",
            AutoSize = true,
            MaximumSize = new Size(516, 0),
            ForeColor = Color.FromArgb(88, 102, 120),
            BackColor = Color.White,
            Margin = new Padding(0, 8, 0, 0),
            Text = "开启后，发送成功、复制到剪贴板或出错时，托盘助手会在屏幕右下角弹出气泡提醒。关闭后不再弹出这些气泡；日志、托盘菜单状态以及扩展的「最近错误」仍会保留。",
        };
        var effect = new Label
        {
            Name = "notificationEffect",
            AutoSize = true,
            MaximumSize = new Size(516, 0),
            ForeColor = Color.FromArgb(120, 134, 151),
            BackColor = Color.White,
            Margin = new Padding(0, 8, 0, 0),
            Text = "保存后立即生效，无需重启或重新配对。该开关只保存在本机，不会写入浏览器扩展或上传到任何服务器。",
        };
        layout.Controls.Add(_notifyCheck, 0, 0);
        layout.Controls.Add(description, 0, 1);
        layout.Controls.Add(effect, 0, 2);
        card.Controls.Add(layout);
        return card;
    }
}
