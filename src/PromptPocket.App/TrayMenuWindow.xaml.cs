using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace PromptPocket;

public partial class TrayMenuWindow : Window
{
    private readonly App _app;
    private readonly System.Drawing.Point _cursorPosition;

    public TrayMenuWindow(App app, System.Drawing.Point cursorPosition)
    {
        InitializeComponent();
        _app = app;
        _cursorPosition = cursorPosition;
        MonitorButton.Content = app.ClipboardMonitor?.IsEnabled == true
            ? "暂停剪贴板监听"
            : "开启剪贴板监听";
        MonitorButton.IsEnabled = app.ClipboardMonitor is not null;
        if (app.ClipboardMonitor is null)
        {
            MonitorButton.ToolTip = app.ClipboardMonitorError;
        }

        SourceInitialized += (_, _) => PositionNearCursor();
        Deactivated += (_, _) => Close();
    }

    private void PositionNearCursor()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var windowRect))
        {
            return;
        }

        var workArea = Forms.Screen.FromPoint(_cursorPosition).WorkingArea;
        var width = windowRect.Right - windowRect.Left;
        var height = windowRect.Bottom - windowRect.Top;
        var x = Math.Clamp(_cursorPosition.X - width + 24, workArea.Left,
            Math.Max(workArea.Left, workArea.Right - width));
        var y = Math.Clamp(_cursorPosition.Y - height - 8, workArea.Top,
            Math.Max(workArea.Top, workArea.Bottom - height));
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
    }

    private void OpenManager_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.ShowManager();
    }

    private void OpenQuickPopup_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.ShowQuickPopup();
    }

    private void ToggleMonitor_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.ToggleClipboardMonitoring();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.ExitApplication();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out WindowRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y,
        int width, int height, uint flags);
}
