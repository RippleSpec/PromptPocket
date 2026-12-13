using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace PromptPocket.Services;

public readonly record struct TargetWindow(IntPtr Handle, uint ProcessId);

public static class WindowPasteService
{
    public static TargetWindow? CaptureTarget()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        GetWindowThreadProcessId(handle, out var processId);
        return processId == 0 || processId == Environment.ProcessId
            ? null
            : new TargetWindow(handle, processId);
    }

    public static async Task<bool> TryPasteAsync(TargetWindow? target)
    {
        if (target is not { } destination || !IsWindow(destination.Handle))
        {
            return false;
        }

        GetWindowThreadProcessId(destination.Handle, out var processId);
        if (processId != destination.ProcessId ||
            (!SetForegroundWindow(destination.Handle) && GetForegroundWindow() != destination.Handle))
        {
            return false;
        }

        // Wait until the target really owns focus before sending Ctrl+V.
        await Task.Delay(90);
        if (GetForegroundWindow() != destination.Handle)
        {
            return false;
        }

        try
        {
            Forms.SendKeys.SendWait("^v");
            return true;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr handle);
}
