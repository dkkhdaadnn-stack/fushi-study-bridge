using System.Windows.Forms;

namespace FushiStudyBridge.App;

/// <summary>
/// 录制快捷键专用的只读文本框。录制期间在 ProcessCmdKey / ProcessDialogKey / WndProc
/// 层拦截按键，避免 TextBox 自带的 Ctrl+A/C/V/X/Z、Ctrl+Backspace 等编辑快捷键
/// 在 KeyDown 之前被吞掉，从而无法录制这类“单个 Ctrl + 其他键”的组合。
/// </summary>
internal sealed class HotkeyCaptureBox : TextBox
{
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmChar = 0x0102;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmSysChar = 0x0106;

    private bool _recording;

    /// <summary>录制中；为 true 时所有按键都由本控件先接管。</summary>
    public bool Recording
    {
        get => _recording;
        set => _recording = value;
    }

    /// <summary>捕获到一个完整按键（含修饰键）。触发后是否继续录制由对话框决定。</summary>
    public event Action<Keys>? Captured;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_recording && (msg.Msg == WmKeyDown || msg.Msg == WmSysKeyDown))
        {
            Captured?.Invoke(keyData);
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (_recording)
        {
            Captured?.Invoke(keyData);
            return true;
        }

        return base.ProcessDialogKey(keyData);
    }

    protected override void WndProc(ref Message m)
    {
        if (_recording)
        {
            if (m.Msg == WmKeyDown || m.Msg == WmSysKeyDown)
            {
                var keyData = (Keys)(int)m.WParam | ModifierKeys;
                Captured?.Invoke(keyData);
                return;
            }

            if (m.Msg == WmChar || m.Msg == WmSysChar)
            {
                return;
            }

            if (m.Msg == WmKeyUp || m.Msg == WmSysKeyUp)
            {
                // 录制的按键已经被吞掉，不要把它继续交给编辑控件。
                return;
            }
        }

        base.WndProc(ref m);
    }
}
