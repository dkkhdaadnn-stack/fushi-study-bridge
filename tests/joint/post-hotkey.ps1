param(
    [Parameter(Mandatory = $true)]
    [ValidateSet(1, 2)]
    [int]$Id,
    [int]$ProcessId = 0
)

# Post WM_HOTKEY to FushiStudyBridge's hidden hotkey window.
# 1 = hotkey (with context by default), 2 = hotkeyCurrent (current sentence only).
# This exercises the same handler that RegisterHotKey calls, without synthesizing
# mouse / keyboard input.
$ErrorActionPreference = 'Stop'

Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class FsbJointNative {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowW(string lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static IntPtr FindHotkeyWindowForProcess(int wantedPid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr hWnd, IntPtr lParam) {
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (pid == (uint)wantedPid) {
                var text = new StringBuilder(256);
                GetWindowTextW(hWnd, text, text.Capacity);
                if (text.ToString() == "FushiStudyBridge.HotkeyWindow") {
                    found = hWnd;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
"@

$hwnd = if ($ProcessId -gt 0) {
    [FsbJointNative]::FindHotkeyWindowForProcess($ProcessId)
} else {
    [FsbJointNative]::FindWindowW($null, 'FushiStudyBridge.HotkeyWindow')
}
if ($hwnd -eq [IntPtr]::Zero) {
    Write-Error "FushiStudyBridge.HotkeyWindow was not found (process=$ProcessId)."
    exit 2
}

if (-not [FsbJointNative]::PostMessageW($hwnd, 0x0312, [IntPtr]$Id, [IntPtr]::Zero)) {
    Write-Error "PostMessageW(WM_HOTKEY, $Id) failed."
    exit 3
}

Write-Output "posted WM_HOTKEY id=$Id to $hwnd"
