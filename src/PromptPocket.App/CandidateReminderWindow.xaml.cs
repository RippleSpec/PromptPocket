using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace PromptPocket;

public partial class CandidateReminderWindow : Window
{
    private readonly DispatcherTimer _dismissTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly Action _onReview;
    private readonly System.Drawing.Point _screenPoint;

    public CandidateReminderWindow(Action onReview, System.Drawing.Point screenPoint)
    {
        InitializeComponent();
        _onReview = onReview;
        _screenPoint = screenPoint;
        SourceInitialized += (_, _) => PositionAtScreenCorner();
        Loaded += (_, _) => _dismissTimer.Start();
        Closed += (_, _) => _dismissTimer.Stop();
        _dismissTimer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _dismissTimer.Stop();
        MouseLeave += (_, _) => _dismissTimer.Start();
    }

    private void PositionAtScreenCorner()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var bounds))
        {
            return;
        }

        var area = Forms.Screen.FromPoint(_screenPoint).WorkingArea;
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var x = Math.Max(area.Left, area.Right - width - 18);
        var y = Math.Max(area.Top, area.Bottom - height - 18);
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0,
            0x0001 | 0x0004 | 0x0010); // SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE
    }

    private void Ignore_Click(object sender, RoutedEventArgs e) => Close();

    private void Review_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _onReview();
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
    private static extern bool GetWindowRect(IntPtr handle, out WindowRect bounds);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y,
        int width, int height, uint flags);
}
