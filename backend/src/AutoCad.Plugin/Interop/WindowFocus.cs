using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AutoCad.Plugin.Interop;

/// <summary>
/// Win32 helpers for the interactive pick: bring AutoCAD to the front so the user sees the prompt, and send Esc to
/// abandon a prompt nobody answered. All best effort: Windows may refuse to move focus between applications.
/// </summary>
internal static class WindowFocus
{
    private const int SwRestore = 9;
    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const int VkEscape = 0x1B;
    private const uint FlashwAll = 3;
    private const uint FlashwTimerNoFg = 12;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);

    private static IntPtr AutoCadWindow() => Process.GetCurrentProcess().MainWindowHandle;

    /// <summary>Raises the AutoCAD window; if Windows refuses, flashes its taskbar button instead.</summary>
    public static void BringAutoCadToFront()
    {
        try
        {
            var window = AutoCadWindow();
            if (window == IntPtr.Zero)
            {
                return;
            }

            if (IsIconic(window))
            {
                ShowWindow(window, SwRestore);
            }

            if (!SetForegroundWindow(window))
            {
                var info = new FlashInfo
                {
                    Size = (uint)Marshal.SizeOf<FlashInfo>(),
                    Window = window,
                    Flags = FlashwAll | FlashwTimerNoFg,
                    Count = 5,
                    Timeout = 0,
                };
                FlashWindowEx(ref info);
            }
        }
        catch
        {
            // Purely cosmetic: the terminal notice tells the user to look at AutoCAD anyway.
        }
    }

    /// <summary>Posts an Esc key press to AutoCAD's main window. Thread-safe. Unverified against a live prompt.</summary>
    public static void SendEscape()
    {
        try
        {
            var window = AutoCadWindow();
            if (window == IntPtr.Zero)
            {
                return;
            }

            PostMessage(window, WmKeyDown, (IntPtr)VkEscape, IntPtr.Zero);
            PostMessage(window, WmKeyUp, (IntPtr)VkEscape, IntPtr.Zero);
        }
        catch
        {
            // Best effort.
        }
    }
}
