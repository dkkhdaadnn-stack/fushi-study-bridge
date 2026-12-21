using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘菜单“自定义提示词”打开的编辑器。只负责编辑与校验，
/// 持久化由 TrayApplicationContext 在 DialogResult.OK 后通过 SettingsStore 完成。
/// </summary>
internal sealed class PromptEditorDialog : Form
{
    private const string HelpText = "其他文字原样发送；留空无法保存，可点「恢复默认模板」。";

    private readonly TextBox _templateBox;
    private readonly TextBox _previewBox;
    private readonly Label _countLabel;
    private readonly Label _helpLabel;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _cancelButton;
    private readonly RoundedButton _resetButton;
    private readonly System.Windows.Forms.Timer _previewTimer;

    public PromptEditorDialog(string promptTemplate)
    {
        Text = "Fushi Study Bridge";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        BackColor = DialogPalette.Background;
        MinimumSize = new Size(900, 700);
        ClientSize = new Size(1020, 760);
        Font = DialogUi.BodyFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;
        DoubleBuffered = true;

        _templateBox = new ScrollableTextBox
        {
            Name = "promptTemplateBox",
            AccessibleName = "提示词模板",
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.None,
            WordWrap = true,
            BorderStyle = BorderStyle.None,
            MaxLength = 200000,
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = DialogPalette.Ink,
            BackColor = Color.White,
            Text = ToUiNewlines(promptTemplate),
        };
        _previewBox = new ScrollableTextBox
        {
            Name = "promptPreviewBox",
            AccessibleName = "提示词预览",
            Multiline = true,
            ReadOnly = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            TabStop = false,
            ScrollBars = ScrollBars.None,
            WordWrap = true,
            BorderStyle = BorderStyle.None,
            Font = new Font("Microsoft YaHei UI", 9.6F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = DialogPalette.InkSoft,
            BackColor = DialogPalette.SurfaceSoft,
        };
        _countLabel = new Label
        {
            Name = "promptCountLabel",
            AutoSize = true,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Font = DialogUi.BodySmallFont,
            Margin = new Padding(0),
        };
        _helpLabel = new Label
        {
            Name = "promptHelpLabel",
            AutoSize = true,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Font = DialogUi.BodySmallFont,
            Text = HelpText,
            Margin = new Padding(0, 6, 0, 0),
        };
        _saveButton = DialogUi.Button("保存", DialogButtonKind.Primary, "savePromptButton");
        _cancelButton = DialogUi.Button("取消", DialogButtonKind.Secondary, "cancelPromptButton");
        _resetButton = DialogUi.Button("恢复默认模板", DialogButtonKind.Ghost, "resetPromptButton", 130);
        _previewTimer = new System.Windows.Forms.Timer { Interval = 120 };

        BuildLayout();
        DialogUi.ApplyWindowIcon(this);
        DialogUi.ApplyWindowChrome(this);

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
            Name = "promptDialogRoot",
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
            "自定义提示词",
            "修改每次按热键发给 DeepSeek 的完整提示词。保存后立即生效；不会修改 Fushi 本体、书库或数据库。",
            58);
        header.Name = "promptDialogHeader";

        var body = new TableLayoutPanel
        {
            Name = "promptDialogBody",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(24, 16, 24, 4),
            Margin = new Padding(0),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 44));

        var templateCard = BuildTemplateCard();
        templateCard.Margin = new Padding(0, 0, 0, 14);
        var previewCard = BuildPreviewCard();
        body.Controls.Add(templateCard, 0, 0);
        body.Controls.Add(previewCard, 0, 1);

        _saveButton.Margin = new Padding(10, 0, 0, 0);
        _cancelButton.Margin = new Padding(10, 0, 0, 0);
        _resetButton.Margin = new Padding(0);
        var buttonRow = DialogUi.Footer(_saveButton, _cancelButton, _resetButton);
        buttonRow.Name = "promptDialogButtons";

        var footer = new TableLayoutPanel
        {
            Name = "promptDialogFooter",
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Background,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(26, 12, 24, 18),
            Margin = new Padding(0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footer.Controls.Add(_countLabel, 0, 0);
        footer.Controls.Add(buttonRow, 1, 0);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(body, 0, 1);
        root.Controls.Add(footer, 0, 2);
        Controls.Add(root);
    }

    private RoundedPanel BuildTemplateCard()
    {
        var card = DialogUi.Card("promptTemplateCard");
        card.Padding = new Padding(20, 16, 20, 15);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var titleRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 10),
        };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var title = DialogUi.Label("提示词模板", DialogUi.SectionFont, DialogPalette.Ink);
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        var placeholders = new Label
        {
            AutoSize = true,
            Text = "占位符：{{title}} 作品名 · {{cue}} 当前字幕 · {{context}} 前后文 · {{position}} 时间",
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(12, 0, 0, 0),
        };
        titleRow.Controls.Add(title, 0, 0);
        titleRow.Controls.Add(placeholders, 1, 0);

        var shell = new InputShell(_templateBox, Color.White)
        {
            Name = "promptTemplateShell",
            Dock = DockStyle.Fill,
            CornerRadius = 11,
            Padding = new Padding(12, 10, 6, 10),
            Margin = new Padding(0),
        };

        inner.Controls.Add(titleRow, 0, 0);
        inner.Controls.Add(shell, 0, 1);
        inner.Controls.Add(_helpLabel, 0, 2);
        card.Controls.Add(inner);
        return card;
    }

    private RoundedPanel BuildPreviewCard()
    {
        var card = DialogUi.Card("promptPreviewCard");
        card.Padding = new Padding(20, 15, 20, 16);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var titleRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = DialogPalette.Surface,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 9),
        };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var title = DialogUi.Label("预览（示例数据）", DialogUi.SectionFont, DialogPalette.Ink);
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        var hint = new Label
        {
            AutoSize = true,
            Text = "示例作品 S01E02 · 随编辑实时更新",
            Font = DialogUi.BodySmallFont,
            ForeColor = DialogPalette.Muted,
            BackColor = Color.Transparent,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(12, 0, 0, 0),
        };
        titleRow.Controls.Add(title, 0, 0);
        titleRow.Controls.Add(hint, 1, 0);

        var shell = new InputShell(_previewBox, DialogPalette.SurfaceSoft)
        {
            Name = "promptPreviewShell",
            Dock = DockStyle.Fill,
            CornerRadius = 11,
            Padding = new Padding(12, 10, 6, 10),
            Margin = new Padding(0),
        };
        shell.BorderColor = Color.FromArgb(234, 238, 244);

        inner.Controls.Add(titleRow, 0, 0);
        inner.Controls.Add(shell, 0, 1);
        card.Controls.Add(inner);
        return card;
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        ResetHelp();
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void ResetHelp()
    {
        _helpLabel.Text = HelpText;
        _helpLabel.ForeColor = DialogPalette.Muted;
        _helpLabel.BackColor = Color.Transparent;
        _helpLabel.Padding = new Padding(0);
    }

    private void OnResetClick(object? sender, EventArgs e)
    {
        _templateBox.Text = ToUiNewlines(DefaultPromptTemplate.Text);
        ResetHelp();
        UpdatePreview();
        _templateBox.Focus();
    }

    private void OnSaveClick(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_templateBox.Text))
        {
            _helpLabel.Text = "提示词模板不能为空。可以点击「恢复默认模板」后再保存。";
            _helpLabel.ForeColor = DialogPalette.Danger;
            _helpLabel.BackColor = DialogPalette.DangerSoft;
            _helpLabel.Padding = new Padding(8, 4, 8, 4);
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
        _countLabel.Text = $"模板 {template.Length} 字符 · 预览 {result.Text.Length} 字符 · 上限 {PromptBuilder.MaxPromptChars}";
    }

    private static string NormalizeForSave(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    private static string ToUiNewlines(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n");
}
