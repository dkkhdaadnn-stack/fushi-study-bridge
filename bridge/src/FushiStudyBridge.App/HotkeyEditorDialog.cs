using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“自定义快捷键”打开的编辑器：点击两个“录制”按钮后直接按组合键。
/// 仅负责采集与校验；保存与重新注册由 TrayApplicationContext 完成。
/// </summary>
internal sealed class HotkeyEditorDialog : Form
{
    private const string RecordingHint = "请按下新的组合键…（Esc 取消）";
    private const string TipsText =
        "录制时按 Esc 取消，单独按 Backspace / Delete 可清空输入框；支持 Ctrl+A / Ctrl+C / Ctrl+V 等编辑快捷键、字母、数字、F1 至 F24、Space、方向键和常用符号键，以及鼠标侧键 Mouse4（后退侧键）/ Mouse5（前进侧键）——侧键可单独使用，也可搭配 Ctrl / Alt / Shift。两个动作不能共用同一个快捷键；若快捷键已被其他程序占用，保存后会给出警告。Win 组合可在 settings.json 中手写。";

    private readonly HotkeyCaptureBox _contextBox;
    private readonly HotkeyCaptureBox _currentBox;
    private readonly RoundedButton _contextRecordButton;
    private readonly RoundedButton _currentRecordButton;
    private readonly RoundedButton _contextClearButton;
    private readonly RoundedButton _currentClearButton;
    private readonly Label _statusLabel;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _cancelButton;
    private readonly RoundedButton _resetButton;
    private readonly HotkeyManager? _hotkeys;

    private int _recordingTarget; // 0 = none, 1 = context, 2 = current
    private string _beforeRecordingText = "";

    public HotkeyEditorDialog(string contextHotkey, string currentHotkey)
        : this(contextHotkey, currentHotkey, null)
    {
    }

    public HotkeyEditorDialog(string contextHotkey, string currentHotkey, HotkeyManager? hotkeys)
    {
        _hotkeys = hotkeys;
        Text = "Fushi Study Bridge";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        BackColor = DialogPalette.Background;
        ClientSize = new Size(920, 632);
        Font = DialogUi.BodyFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        KeyPreview = true;

        _contextBox = CreateHotkeyBox("contextHotkeyBox", "带上下文的快捷键", contextHotkey);
        _currentBox = CreateHotkeyBox("currentHotkeyBox", "仅当前句的快捷键", currentHotkey);
        _contextRecordButton = DialogUi.Button("录制…", DialogButtonKind.Secondary, "recordContextButton", 124);
        _currentRecordButton = DialogUi.Button("录制…", DialogButtonKind.Secondary, "recordCurrentButton", 124);
        _contextClearButton = DialogUi.Button("清除（禁用）", DialogButtonKind.Ghost, "clearContextButton", 128);
        _currentClearButton = DialogUi.Button("清除（禁用）", DialogButtonKind.Ghost, "clearCurrentButton", 128);
        _statusLabel = new Label
        {
            Name = "hotkeyStatusLabel",
            AutoSize = true,
            MaximumSize = new Size(860, 0),
            Font = DialogUi.BodyFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(4, 10, 0, 0),
            Text = "点击“录制…”或输入框后按下新组合键。支持 Ctrl / Alt / Shift 修饰键与鼠标侧键 Mouse4 / Mouse5（侧键可单独使用）。",
        };
        _saveButton = DialogUi.Button("保存", DialogButtonKind.Primary, "saveHotkeyButton");
        _cancelButton = DialogUi.Button("取消", DialogButtonKind.Secondary, "cancelHotkeyButton");
        _resetButton = DialogUi.Button("恢复默认快捷键", DialogButtonKind.Ghost, "resetHotkeyButton", 144);

        BuildLayout();
        DialogUi.ApplyWindowIcon(this);
        DialogUi.ApplyWindowChrome(this);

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
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            ForeColor = DialogPalette.Ink,
            Font = new Font("Consolas", 10.5F, FontStyle.Regular, GraphicsUnit.Point),
            Text = (initial ?? "").Trim(),
            PlaceholderText = "未启用（点击录制设置）",
            ShortcutsEnabled = false,
            Margin = new Padding(0),
        };
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Name = "hotkeyDialogRoot",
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
            "自定义快捷键",
            "点击「录制…」后直接按下组合键（例如 Ctrl+Alt+K）或鼠标侧键 Mouse4 / Mouse5；保存后立即重新注册，不会修改 Fushi 本体。",
            58);
        header.Name = "hotkeyDialogHeader";

        var body = new TableLayoutPanel
        {
            Name = "hotkeyDialogBody",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(24, 16, 24, 4),
            Margin = new Padding(0),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var contextCard = BuildHotkeyCard(
            "hotkeyContextCard",
            "发送当前字幕（带上下文）",
            "按热键发送当前字幕，并附带前后各 1 句上下文；默认 Ctrl+Alt+G。",
            _contextBox,
            _contextRecordButton,
            _contextClearButton);
        contextCard.Margin = new Padding(0, 0, 0, 12);

        var currentCard = BuildHotkeyCard(
            "hotkeyCurrentCard",
            "仅当前句",
            "只发送当前句，不读取上下文；默认 Ctrl+Alt+Shift+G。",
            _currentBox,
            _currentRecordButton,
            _currentClearButton);
        currentCard.Margin = new Padding(0, 0, 0, 12);

        var tipsCard = BuildTipsCard();
        tipsCard.Margin = new Padding(0);

        body.Controls.Add(contextCard, 0, 0);
        body.Controls.Add(currentCard, 0, 1);
        body.Controls.Add(tipsCard, 0, 2);
        body.Controls.Add(_statusLabel, 0, 3);
        body.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0) }, 0, 4);

        _saveButton.Margin = new Padding(10, 0, 0, 0);
        _cancelButton.Margin = new Padding(10, 0, 0, 0);
        _resetButton.Margin = new Padding(0);
        var buttonRow = DialogUi.Footer(_saveButton, _cancelButton, _resetButton);
        buttonRow.Name = "hotkeyDialogButtons";

        var footer = new TableLayoutPanel
        {
            Name = "hotkeyDialogFooter",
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
        var footerNote = DialogUi.Muted("修改只写入本机 settings.json；保存后立即重新注册热键。");
        footerNote.Anchor = AnchorStyles.Left;
        footer.Controls.Add(footerNote, 0, 0);
        footer.Controls.Add(buttonRow, 1, 0);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(body, 0, 1);
        root.Controls.Add(footer, 0, 2);
        Controls.Add(root);
    }

    private static RoundedPanel BuildHotkeyCard(string name, string title, string subtitle, TextBox box, RoundedButton recordButton, RoundedButton clearButton)
    {
        var card = DialogUi.Card(name);
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.Dock = DockStyle.Fill;
        card.Padding = new Padding(20, 15, 20, 16);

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

        var titleLabel = DialogUi.Label(title, DialogUi.SectionFont, DialogPalette.Ink);
        titleLabel.Dock = DockStyle.Fill;
        var subtitleLabel = new Label
        {
            AutoSize = true,
            Text = subtitle,
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 10),
            Dock = DockStyle.Fill,
        };

        if (box is HotkeyCaptureBox capture)
        {
            capture.Width = 360;
        }

        var shell = new InputShell(box, Color.White)
        {
            Name = name + "Shell",
            Width = 360,
            Height = 46,
            CornerRadius = 11,
            Padding = new Padding(13, 10, 10, 8),
            Margin = new Padding(0),
            BorderColor = DialogPalette.LineStrong,
        };

        recordButton.Margin = new Padding(12, 3, 0, 0);
        clearButton.Margin = new Padding(4, 3, 0, 0);
        recordButton.Height = 40;
        clearButton.Height = 40;

        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = DialogPalette.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        row.Controls.Add(shell);
        row.Controls.Add(recordButton);
        row.Controls.Add(clearButton);

        inner.Controls.Add(titleLabel, 0, 0);
        inner.Controls.Add(subtitleLabel, 0, 1);
        inner.Controls.Add(row, 0, 2);
        card.Controls.Add(inner);
        return card;
    }

    private RoundedPanel BuildTipsCard()
    {
        var card = DialogUi.Card("hotkeyTipsCard");
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.Dock = DockStyle.Fill;
        card.FillColor = DialogPalette.SurfaceSoft;
        card.BorderColor = DialogPalette.Line;
        card.Padding = new Padding(18, 13, 18, 13);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.SurfaceSoft,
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

        var tipsTitle = DialogUi.Label("录制小贴士", DialogUi.StrongFont, DialogPalette.InkSoft);
        tipsTitle.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point);
        tipsTitle.Dock = DockStyle.Fill;
        var tips = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(832, 0),
            Text = TipsText,
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 0),
        };
        inner.Controls.Add(tipsTitle, 0, 0);
        inner.Controls.Add(tips, 0, 1);
        card.Controls.Add(inner);
        return card;
    }

    private HotkeyCaptureBox ActiveBox => _recordingTarget == 2 ? _currentBox : _contextBox;

    private RoundedButton ActiveRecordButton => _recordingTarget == 2 ? _currentRecordButton : _contextRecordButton;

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
        var mouseNote = "";
        if (_hotkeys != null)
        {
            mouseNote = _hotkeys.TryBeginMouseCapture(OnMouseCaptured, out var captureError)
                ? "，或按鼠标侧键 Mouse4 / Mouse5（可单独按）"
                : $"（鼠标侧键录制不可用：{captureError}）";
        }

        SetStatus("正在录制：请按下新的组合键（至少一个 Ctrl / Alt / Shift 修饰键）" + mouseNote + "。", DialogPalette.Primary);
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
        _hotkeys?.EndMouseCapture();
        box.Recording = false;
        box.Text = _beforeRecordingText;
        button.Text = "录制…";
        _recordingTarget = 0;
        SetStatus("已取消录制。", DialogPalette.Muted);
    }

    private void ClearField(int target)
    {
        if (_recordingTarget != 0)
        {
            CancelRecording();
        }

        (target == 2 ? _currentBox : _contextBox).Text = "";
        (target == 2 ? _currentBox : _contextBox).Recording = false;
        SetStatus(target == 2 ? "仅当前句快捷键已清空（禁用）。" : "带上下文快捷键已清空（禁用）。", DialogPalette.Muted);
    }

    private void ResetDefaults()
    {
        if (_recordingTarget != 0)
        {
            CancelRecording();
        }

        _hotkeys?.EndMouseCapture();
        _contextBox.Text = BridgeInfo.DefaultHotkey;
        _currentBox.Text = BridgeInfo.DefaultHotkeyCurrent;
        _contextBox.Recording = false;
        _currentBox.Recording = false;
        SetStatus("已填入默认快捷键，点击“保存”后生效。", DialogPalette.Muted);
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
            _hotkeys?.EndMouseCapture();
            box.Recording = false;
            box.Text = "";
            button.Text = "录制…";
            _recordingTarget = 0;
            SetStatus("快捷键已清空（禁用），点击“保存”后生效。", DialogPalette.Muted);
            return;
        }

        var modifiers = ToHotkeyModifiers(keyModifiers);
        if (!HotkeyParser.TryFromKeyCode(modifiers, (uint)keyCode, out var spec, out var error))
        {
            SetStatus(error, DialogPalette.Danger);
            return;
        }

        FinishRecording(spec!);
    }

    /// <summary>鼠标侧键录制回调：由 HotkeyManager 的 WH_MOUSE_LL 钩子在 XBUTTON1/2 按下时调用。</summary>
    private void OnMouseCaptured(int button, HotkeyModifiers modifiers)
    {
        if (_recordingTarget == 0)
        {
            return;
        }

        if (!HotkeyParser.TryFromMouseButton(modifiers, button, out var spec, out var error) || spec == null)
        {
            SetStatus(error, DialogPalette.Danger);
            return;
        }

        FinishRecording(spec);
    }

    private void FinishRecording(HotkeySpec spec)
    {
        _hotkeys?.EndMouseCapture();
        var targetBox = ActiveBox;
        var targetButton = ActiveRecordButton;
        targetBox.Recording = false;
        targetBox.Text = spec.CanonicalText;
        targetButton.Text = "录制…";
        _recordingTarget = 0;
        var side = spec.IsMouse
            ? spec.MouseButton == HotkeyParser.MouseButtonBack ? "（后退侧键）" : "（前进侧键）"
            : "";
        SetStatus($"已录制：{spec.CanonicalText}{side}。点击“保存”后生效。", DialogPalette.Success);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _hotkeys?.EndMouseCapture();
        base.OnFormClosed(e);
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
            SetStatus(error, DialogPalette.Danger);
            return;
        }

        _contextBox.Text = contextCanonical;
        _currentBox.Text = currentCanonical;
        DialogResult = DialogResult.OK;
        Close();
    }
}
