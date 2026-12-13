using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace PromptPocket.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x5050;
    private const int WmHotkey = 0x0312;
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const int VirtualKeyF12 = 0x7B;
    private const int VirtualKeyF11 = 0x7A;
    private const int VirtualKeyControl = 0x11;
    private const int VirtualKeyLeftControl = 0xA2;
    private const int VirtualKeyRightControl = 0xA3;
    private const int VirtualKeyShift = 0x10;
    private const int VirtualKeyLeftShift = 0xA0;
    private const int VirtualKeyRightShift = 0xA1;
    private const int VirtualKeyAlt = 0x12;
    private const int VirtualKeyLeftAlt = 0xA4;
    private const int VirtualKeyRightAlt = 0xA5;
    private static readonly (uint Modifiers, uint VirtualKey, string Label)[] HotkeyChoices =
    [
        (ModControl | 0x0004 | ModNoRepeat, 0x7B, "Ctrl+Shift+F12"),
        (ModControl | ModAlt | ModNoRepeat, 0x7B, "Ctrl+Alt+F12"),
        (ModControl | 0x0004 | ModNoRepeat, 0x7A, "Ctrl+Shift+F11")
    ];
    public static IReadOnlyList<string> SupportedLabels { get; } =
        HotkeyChoices.Select(choice => choice.Label).ToArray();

    private readonly Action _onPressed;
    private readonly string _preferredLabel;
    private readonly HwndSource _source;
    private readonly KeyboardHookCallback _keyboardHookCallback;
    private IntPtr _keyboardHook;
    private bool _registered;
    private bool _controlDown;
    private bool _shiftDown;
    private bool _altDown;
    private bool _isShortcutDown;

    public string HotkeyLabel { get; private set; } = "Ctrl+Shift+F12";
    public string RegistrationMethod { get; private set; } = "未注册";

    public GlobalHotkeyService(IntPtr windowHandle, Action onPressed,
        string preferredLabel = "Ctrl+Shift+F12")
    {
        _onPressed = onPressed;
        _preferredLabel = preferredLabel;
        _source = HwndSource.FromHwnd(windowHandle)
            ?? throw new InvalidOperationException("无法获取快捷键消息窗口。");
        _source.AddHook(WindowProcedure);
        _keyboardHookCallback = KeyboardHookProcedure;
    }

    public bool TryRegister(out int errorCode)
    {
        errorCode = 0;
        foreach (var choice in HotkeyChoices.OrderBy(choice => choice.Label == _preferredLabel ? 0 : 1))
        {
            if (RegisterHotKey(_source.Handle, HotkeyId, choice.Modifiers, choice.VirtualKey))
            {
                _registered = true;
                HotkeyLabel = choice.Label;
                RegistrationMethod = "系统注册";
                return true;
            }

            errorCode = Marshal.GetLastWin32Error();
        }

        // The hook observes the selected shortcut and passes every key through.
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardHookCallback, IntPtr.Zero, 0);
        if (_keyboardHook != IntPtr.Zero)
        {
            HotkeyLabel = _preferredLabel;
            RegistrationMethod = "键盘监听";
            errorCode = 0;
            return true;
        }

        errorCode = Marshal.GetLastWin32Error();
        return false;
    }

    public void Dispose()
    {
        if (_registered)
        {
            UnregisterHotKey(_source.Handle, HotkeyId);
        }
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        _source.RemoveHook(WindowProcedure);
    }

    private IntPtr WindowProcedure(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _source.Dispatcher.BeginInvoke(_onPressed);
        }

        return IntPtr.Zero;
    }

    private IntPtr KeyboardHookProcedure(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var message = wParam.ToInt32();
            var key = Marshal.PtrToStructure<KeyboardHookData>(lParam).VirtualKey;
            var pressed = message is WmKeyDown or WmSysKeyDown;
            var released = message is WmKeyUp or WmSysKeyUp;
            if (key is VirtualKeyControl or VirtualKeyLeftControl or VirtualKeyRightControl)
            {
                _controlDown = pressed;
            }
            else if (key is VirtualKeyShift or VirtualKeyLeftShift or VirtualKeyRightShift)
            {
                _shiftDown = pressed;
            }
            else if (key is VirtualKeyAlt or VirtualKeyLeftAlt or VirtualKeyRightAlt)
            {
                _altDown = pressed;
            }
            else if (key == (_preferredLabel == "Ctrl+Shift+F11" ? VirtualKeyF11 : VirtualKeyF12))
            {
                if (released)
                {
                    _isShortcutDown = false;
                }
                else if (pressed && !_isShortcutDown && _controlDown &&
                    (_preferredLabel == "Ctrl+Alt+F12" ? _altDown : _shiftDown))
                {
                    _isShortcutDown = true;
                    _source.Dispatcher.BeginInvoke(_onPressed);
                }
            }
        }

        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookData
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private delegate IntPtr KeyboardHookCallback(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int hookType, KeyboardHookCallback callback, IntPtr moduleHandle, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hookHandle);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hookHandle, int code, IntPtr wParam, IntPtr lParam);

}
