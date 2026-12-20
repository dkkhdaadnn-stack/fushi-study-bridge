using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“自定义提示词…”打开的编辑器。只负责编辑与校验，
/// 持久化由 TrayApplicationContext 在 DialogResult.OK 后通过 SettingsStore 完成。
/// </summary>
internal sealed class PromptEditorDialog : Form
{
    private readonly TextBox _templateBox;
    private readonly TextBox _previewBox;
    private readonly Label _countLabel;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;
    private readonly Button _resetButton;
    private readonly System.Windows.Forms.Timer _previewTimer;

    public PromptEditorDialog(string promptTemplate)
    {
        Text = "Fushi Study Bridge — 自定义提示词";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        MinimumSize = new Size(880, 700);
        ClientSize = new Size(1000, 780);
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;

        _templateBox = new TextBox
        {
            Name = "promptTemplateBox",
            AccessibleName = "提示词模板",
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Dock = DockStyle.Fill,
            MaxLength = 200000,
            Text = ToUiNewlines(promptTemplate),
        };
        _previewBox = new TextBox
        {
            Name = "promptPreviewBox",
            AccessibleName = "提示词预览",
            Multiline = true,
            ReadOnly = true,
            TabStop = false,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(246, 248, 252),
        };
        _countLabel = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 4, 0, 8),
        };
        _saveButton = new Button { Text = "保存", AutoSize = true, MinimumSize = new Size(88, 30), Name = "savePromptButton" };
        _cancelButton = new Button { Text = "取消", AutoSize = true, MinimumSize = new Size(88, 30), Name = "cancelPromptButton" };
        _resetButton = new Button { Text = "恢复默认模板", AutoSize = true, MinimumSize = new Size(120, 30), Name = "resetPromptButton" };
        _previewTimer = new System.Windows.Forms.Timer { Interval = 120 };

        BuildLayout();

        _templateBox.TextChanged += OnEditorTextChanged;
        _resetButton.Click += OnResetClick;
        _saveButton.Click += OnSaveClick;
        _cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };
        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        Shown += (_, _) =>
        {
            _templateBox.Focus();
            _templateBox.SelectionStart = 0;
            _templateBox.SelectionLength = 0;
        };
        FormClosed += (_, _) => _previewTimer.Dispose();

        UpdatePreview();
    }

    /// <summary>对话框确认后的提示词模板（统一为 \n 换行，去首尾空白）。</summary>
    public string PromptTemplateValue => NormalizeForSave(_templateBox.Text);

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 12),
            ColumnCount = 1,
            RowCount = 7,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // intro
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // template label
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 58)); // template editor
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // template help
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // count
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 42)); // preview
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // buttons

        var intro = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(900, 0),
            Margin = new Padding(0, 0, 0, 10),
            Text = "这里修改每次按热键发送给 DeepSeek 的完整提示词。保存后立即生效；不会修改 Fushi 本体、书库或数据库。",
        };
        var templateLabel = new Label
        {
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 4),
            Text = "提示词模板",
        };
        var templateHelp = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(900, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 4, 0, 8),
            Text = "可用占位符：{{title}} 作品名 · {{cue}} 当前字幕 · {{context}} 前后文块 · {{position}} 时间。其他文字原样发送。",
        };
        var previewLabel = new Label
        {
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 6, 0, 4),
            Text = "预览（示例数据）",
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

        var previewPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 6, 0, 0),
        };
        previewPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        previewPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        previewPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previewPanel.Controls.Add(previewLabel, 0, 0);
        previewPanel.Controls.Add(_previewBox, 0, 1);

        root.Controls.Add(intro, 0, 0);
        root.Controls.Add(templateLabel, 0, 1);
        root.Controls.Add(_templateBox, 0, 2);
        root.Controls.Add(templateHelp, 0, 3);
        root.Controls.Add(_countLabel, 0, 4);
        root.Controls.Add(previewPanel, 0, 5);
        root.Controls.Add(buttonBar, 0, 6);

        Controls.Add(root);
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void OnResetClick(object? sender, EventArgs e)
    {
        _templateBox.Text = ToUiNewlines(DefaultPromptTemplate.Text);
        UpdatePreview();
    }

    private void OnSaveClick(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_templateBox.Text))
        {
            MessageBox.Show(
                this,
                "提示词模板不能为空。可以点击“恢复默认模板”后再保存。",
                "自定义提示词",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            _templateBox.Focus();
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private void UpdatePreview()
    {
        if (IsDisposed)
        {
            return;
        }

        var template = _templateBox.Text;
        var result = PromptBuilder.Build(new PromptRequest
        {
            Template = template,
            Title = "示例作品 S01E02",
            Cue = "これは テストの字幕です。",
            PositionMs = 42000,
            DurationMs = 1440000,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = true,
            Context = new SubtitleContextSelection
            {
                Index = 1,
                Current = "これは テストの字幕です。",
                Before = new[] { "前の文です。" },
                After = new[] { "次の文です。" },
                MatchKind = "time",
            },
        });
        _previewBox.Text = ToUiNewlines(result.Text);
        _countLabel.Text = $"模板 {template.Length} 字符 · 预览 {result.Text.Length} 字符（上限 {PromptBuilder.MaxPromptChars}）";
    }

    private static string NormalizeForSave(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    private static string ToUiNewlines(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n");
}
