using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“自定义快捷键…”打开的编辑器：点击两个“录制”按钮后直接按组合键。
/// 仅负责采集与校验；保存与重新注册由 TrayApplicationContext 完成。
/// </summary>
internal sealed class HotkeyEditorDialog : Form
{
    private const string RecordingHint = "请按下新的组合键…（Esc 取消）";

    private readonly HotkeyCaptureBox _contextBox;
    private readonly HotkeyCaptureBox _currentBox;
    private readonly Button _contextRecordButton;
    private readonly Button _currentRecordButton;
    private readonly Button _contextClearButton;
    private readonly Button _currentClearButton;
    private readonly Label _statusLabel;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;
    private readonly Button _resetButton;

    private int _recordingTarget; // 0 = none, 1 = context, 2 = current
    private string _beforeRecordingText = "";

    public HotkeyEditorDialog(string contextHotkey, string currentHotkey)
    {
        Text = "Fushi Study Bridge — 自定义快捷键";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(760, 375);
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;

        _contextBox = CreateHotkeyBox("contextHotkeyBox", "带上下文的快捷键", contextHotkey);
        _currentBox = CreateHotkeyBox("currentHotkeyBox", "仅当前句的快捷键", currentHotkey);
        _contextRecordButton = new Button { Text = "录制…", AutoSize = true, MinimumSize = new Size(78, 28), Name = "recordContextButton" };
        _currentRecordButton = new Button { Text = "录制…", AutoSize = true, MinimumSize = new Size(78, 28), Name = "recordCurrentButton" };
        _contextClearButton = new Button { Text = "清除（禁用）", AutoSize = true, MinimumSize = new Size(100, 28), Name = "clearContextButton" };
        _currentClearButton = new Button { Text = "清除（禁用）", AutoSize = true, MinimumSize = new Size(100, 28), Name = "clearCurrentButton" };
        _statusLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 8, 0, 0),
            Text = "点击“录制…”或输入框后按下新组合键。录制支持 Ctrl / Alt / Shift 修饰键（Win 组合可在 settings.json 手写）。",
        };
        _saveButton = new Button { Text = "保存", AutoSize = true, MinimumSize = new Size(88, 30), Name = "saveHotkeyButton" };
        _cancelButton = new Button { Text = "取消", AutoSize = true, MinimumSize = new Size(88, 30), Name = "cancelHotkeyButton" };
        _resetButton = new Button { Text = "恢复默认快捷键", AutoSize = true, MinimumSize = new Size(128, 30), Name = "resetHotkeyButton" };

        BuildLayout();

        _contextRecordButton.Click += (_, _) => BeginRecording(1);
        _currentRecordButton.Click += (_, _) => BeginRecording(2);
        _contextClearButton.Click += (_, _) => ClearField(1);
        _currentClearButton.Click += (_, _) => ClearField(2);
        _contextBox.Click += (_, _) => BeginRecording(1);
        _currentBox.Click += (_, _) => BeginRecording(2);
        _contextBox.LostFocus += (_, _) => CancelRecordingIfTarget(1);
        _currentBox.LostFocus += (_, _) => CancelRecordingIfTarget(2);
        _contextBox.Captured += keyData => OnBoxKeyCaptured(1, keyData);
        _currentBox.Captured += keyData => OnBoxKeyCaptured(2, keyData);
        _resetButton.Click += (_, _) => ResetDefaults();
        _saveButton.Click += OnSaveClick;
        _cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;
        AcceptButton = _saveButton;
        CancelButton = _cancelButton;

        Shown += (_, _) =>
        {
            _contextRecordButton.Focus();
        };
    }

    public string ContextHotkeyValue => _recordingTarget == 1 ? "" : _contextBox.Text.Trim();

    public string CurrentHotkeyValue => _recordingTarget == 2 ? "" : _currentBox.Text.Trim();

    private static HotkeyCaptureBox CreateHotkeyBox(string name, string accessibleName, string initial)
    {
        return new HotkeyCaptureBox
        {
            Name = name,
            AccessibleName = accessibleName,
            ReadOnly = true,
            Width = 280,
            Text = (initial ?? "").Trim(),
            PlaceholderText = "未启用（点击录制设置）",
            BackColor = SystemColors.Window,
            ShortcutsEnabled = false,
        };
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 12),
            ColumnCount = 1,
            RowCount = 8,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var intro = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 0, 0, 10),
            Text = "点击“录制…”后直接按下想要的组合键，例如 Ctrl+Alt+K。也可以点“清除（禁用）”留空。保存后会立即重新注册，不会修改 Fushi 本体。",
        };
        var contextLabel = new Label
        {
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 8, 0, 4),
            Text = "发送当前字幕（带上下文）",
        };
        var currentLabel = new Label
        {
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 8, 0, 4),
            Text = "仅当前句",
        };

        var contextRow = MakeRow(_contextBox, _contextRecordButton, _contextClearButton);
        var currentRow = MakeRow(_currentBox, _currentRecordButton, _currentClearButton);
        var help = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 8, 0, 0),
            Text = "录制时按 Esc 取消，单独按 Backspace / Delete 可清空输入框。支持 Ctrl+A / Ctrl+C / Ctrl+V 等编辑快捷键，以及字母、数字、F1 至 F24、Space、方向键和常用符号键；两个动作不能使用同一个快捷键。如果组合键已被其他程序占用，保存后会给出警告。",
        };

        var buttonBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0),
        };
        buttonBar.Controls.Add(_saveButton);
        buttonBar.Controls.Add(_cancelButton);
        buttonBar.Controls.Add(_resetButton);

        root.Controls.Add(intro, 0, 0);
        root.Controls.Add(contextLabel, 0, 1);
        root.Controls.Add(contextRow, 0, 2);
        root.Controls.Add(currentLabel, 0, 3);
        root.Controls.Add(currentRow, 0, 4);
        root.Controls.Add(help, 0, 5);
        root.Controls.Add(_statusLabel, 0, 6);
        root.Controls.Add(buttonBar, 0, 7);

        Controls.Add(root);
    }

    private static FlowLayoutPanel MakeRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 2),
        };
        foreach (var control in controls)
        {
            row.Controls.Add(control);
        }

        return row;
    }

    private HotkeyCaptureBox ActiveBox => _recordingTarget == 2 ? _currentBox : _contextBox;

    private Button ActiveRecordButton => _recordingTarget == 2 ? _currentRecordButton : _contextRecordButton;

    private void BeginRecording(int target)
    {
        if (_recordingTarget == target)
        {
            CancelRecording();
            return;
        }

        if (_recordingTarget != 0)
        {
            CancelRecording();
        }

        _recordingTarget = target;
        var box = target == 2 ? _currentBox : _contextBox;
        _beforeRecordingText = box.Text;
        box.Recording = true;
        box.Text = RecordingHint;
        (target == 2 ? _currentRecordButton : _contextRecordButton).Text = "按下按键…";
        SetStatus("正在录制：请按下新的组合键（至少一个 Ctrl / Alt / Shift 修饰键）。", SystemColors.ControlText);
        box.Focus();
    }

    private void CancelRecordingIfTarget(int target)
    {
        if (_recordingTarget == target)
        {
            CancelRecording();
        }
    }

    private void CancelRecording()
    {
        if (_recordingTarget == 0)
        {
            return;
        }

        var box = ActiveBox;
        var button = ActiveRecordButton;
        box.Recording = false;
        box.Text = _beforeRecordingText;
        button.Text = "录制…";
        _recordingTarget = 0;
        SetStatus("已取消录制。", SystemColors.GrayText);
    }

    private void ClearField(int target)
    {
        if (_recordingTarget != 0)
        {
            CancelRecording();
        }

        (target == 2 ? _currentBox : _contextBox).Text = "";
        (target == 2 ? _currentBox : _contextBox).Recording = false;
        SetStatus(target == 2 ? "仅当前句快捷键已清空（禁用）。" : "带上下文快捷键已清空（禁用）。", SystemColors.GrayText);
    }

    private void ResetDefaults()
    {
        if (_recordingTarget != 0)
        {
            CancelRecording();
        }

        _contextBox.Text = BridgeInfo.DefaultHotkey;
        _currentBox.Text = BridgeInfo.DefaultHotkeyCurrent;
        _contextBox.Recording = false;
        _currentBox.Recording = false;
        SetStatus("已填入默认快捷键，点击“保存”后生效。", SystemColors.GrayText);
    }

    /// <summary>
    /// 处理录制到的按键。注意 Ctrl+A/C/V/X/Z、Ctrl+Backspace 等编辑快捷键
    /// 会先被 TextBox 的 ProcessCmdKey 处理，必须由 HotkeyCaptureBox 在更早阶段截获。
    /// </summary>
    private void OnBoxKeyCaptured(int target, Keys keyData)
    {
        if (_recordingTarget != target)
        {
            return;
        }

        var keyCode = keyData & Keys.KeyCode;
        var keyModifiers = keyData & Keys.Modifiers;
        if (keyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey
            or Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey
            or Keys.Menu or Keys.LMenu or Keys.RMenu
            or Keys.LWin or Keys.RWin)
        {
            return; // modifier only: wait for the non-modifier key
        }

        if (keyCode == Keys.Escape && keyModifiers == Keys.None)
        {
            CancelRecording();
            return;
        }

        if ((keyCode is Keys.Back or Keys.Delete) && keyModifiers == Keys.None)
        {
            var box = ActiveBox;
            var button = ActiveRecordButton;
            box.Recording = false;
            box.Text = "";
            button.Text = "录制…";
            _recordingTarget = 0;
            SetStatus("快捷键已清空（禁用），点击“保存”后生效。", SystemColors.GrayText);
            return;
        }

        var modifiers = ToHotkeyModifiers(keyModifiers);
        if (!HotkeyParser.TryFromKeyCode(modifiers, (uint)keyCode, out var spec, out var error))
        {
            SetStatus(error, Color.Firebrick);
            return;
        }

        var targetBox = ActiveBox;
        var targetButton = ActiveRecordButton;
        targetBox.Recording = false;
        targetBox.Text = spec!.CanonicalText;
        targetButton.Text = "录制…";
        _recordingTarget = 0;
        SetStatus($"已录制：{spec.CanonicalText}。点击“保存”后生效。", Color.DarkGreen);
    }

    private static HotkeyModifiers ToHotkeyModifiers(Keys modifiers)
    {
        var result = HotkeyModifiers.None;
        if ((modifiers & Keys.Control) != 0)
        {
            result |= HotkeyModifiers.Control;
        }

        if ((modifiers & Keys.Alt) != 0)
        {
            result |= HotkeyModifiers.Alt;
        }

        if ((modifiers & Keys.Shift) != 0)
        {
            result |= HotkeyModifiers.Shift;
        }

        return result;
    }

    private void SetStatus(string text, Color color)
    {
        _statusLabel.Text = text;
        _statusLabel.ForeColor = color;
    }

    private void OnSaveClick(object? sender, EventArgs e)
    {
        if (_recordingTarget != 0)
        {
            CancelRecording();
        }

        if (!HotkeySettingsValidator.TryValidatePair(
                _contextBox.Text,
                _currentBox.Text,
                out var contextCanonical,
                out var currentCanonical,
                out var error))
        {
            SetStatus(error, Color.Firebrick);
            return;
        }

        _contextBox.Text = contextCanonical;
        _currentBox.Text = currentCanonical;
        DialogResult = DialogResult.OK;
        Close();
    }
}
