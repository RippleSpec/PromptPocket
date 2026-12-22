using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using PromptPocket.Core.Services;
using PromptPocket.Services;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;

namespace PromptPocket;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\PromptPocket.SingleInstance";
    private const string ShowManagerMessageName = "PromptPocket.ShowManager.v1";
    private static readonly IntPtr BroadcastWindows = new(0xffff);
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private uint _showManagerMessage;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _appIcon;
    private GlobalHotkeyService? _hotkeyService;
    private TrayMenuWindow? _trayMenuWindow;
    private AppSettingsStore _settingsStore = null!;
    private readonly CancellationTokenSource _stopUpdateChecks = new();
    private ProcessStartInfo? _restartCommand;

    public bool IsExiting { get; private set; }
    public bool HotkeyRegistered { get; private set; }
    public string HotkeyLabel { get; private set; } = "Ctrl+Shift+F12";
    public string HotkeyRegistrationMethod { get; private set; } = "未注册";
    public int HotkeyErrorCode { get; private set; }
    public ClipboardMonitorService? ClipboardMonitor { get; private set; }
    public string? ClipboardMonitorError { get; private set; }
    public AppSettings Settings { get; private set; } = new();
    internal AppDiagnostics Diagnostics { get; private set; } = null!;
    internal ReleaseUpdateMonitor ReleaseUpdates { get; private set; } = null!;
    public PromptRecognitionOptions RecognitionOptions => Settings.Recognition;
    public string? RecognitionSettingsError { get; private set; }
    public string LastClipboardDecision { get; private set; } = "尚未处理复制内容。";
    public event Action<string>? ClipboardDecisionChanged;

    public void SetClipboardDecision(string message)
    {
        LastClipboardDecision = message;
        ClipboardDecisionChanged?.Invoke(message);
    }

    public MainWindow? ManagerWindow { get; private set; }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);
        var isStartupLaunch = e.Args.Contains("--startup", StringComparer.OrdinalIgnoreCase);

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var isFirstInstance);
        _ownsSingleInstanceMutex = isFirstInstance;
        _showManagerMessage = RegisterWindowMessage(ShowManagerMessageName);
        if (!isFirstInstance)
        {
            if (!isStartupLaunch && _showManagerMessage != 0)
            {
                PostMessage(BroadcastWindows, _showManagerMessage, IntPtr.Zero, IntPtr.Zero);
            }
            Shutdown();
            return;
        }

        try
        {
            DataDirectoryBootstrap.Configure();
        }
        catch (Exception exception)
        {
            System.Windows.MessageBox.Show(exception.Message, "PP 无法找到数据目录",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            Shutdown();
            return;
        }

        var dataDirectory = Environment.GetEnvironmentVariable("PROMPTPOCKET_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptPocket");
        Diagnostics = new AppDiagnostics(dataDirectory);
        ReleaseUpdates = new ReleaseUpdateMonitor(ReleaseUpdateChecker.Default, Diagnostics, _stopUpdateChecks.Token);
        AppDomain.CurrentDomain.UnhandledException += LogUnhandledException;
        _settingsStore = new AppSettingsStore();

        try
        {
            Settings = _settingsStore.Load();
        }
        catch (Exception exception)
        {
            Diagnostics.Record("读取设置", exception);
            RecognitionSettingsError = exception.Message;
        }

        if (!isStartupLaunch)
        {
            try
            {
                StartupRegistrationService.MigrateToCurrentBuild(dataDirectory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                             System.Security.SecurityException or ArgumentException or InvalidOperationException)
            {
                Diagnostics.Record("迁移开机启动项", exception);
            }
        }

        UiAppearanceService.ApplyTheme(Settings.DarkMode);
        ManagerWindow = new MainWindow();
        _appIcon = CreateAppIcon();
        ManagerWindow.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
            _appIcon.Handle, System.Windows.Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        var windowHandle = new WindowInteropHelper(ManagerWindow).EnsureHandle();
        HwndSource.FromHwnd(windowHandle)?.AddHook(HandleShowManagerMessage);
        try
        {
            ClipboardMonitor = new ClipboardMonitorService(windowHandle);
            ClipboardMonitor.StateChanged += (_, _) => ManagerWindow?.UpdateClipboardMonitoringUi();
            ClipboardMonitor.DecisionChanged += SetClipboardDecision;
            ClipboardMonitor.TextCaptured += text => ManagerWindow?.ConsiderClipboardText(text);
        }
        catch (Exception exception)
        {
            Diagnostics.Record("初始化剪贴板监听", exception);
            ClipboardMonitorError = exception.Message;
        }

        CreateTrayIcon();
        _hotkeyService = new GlobalHotkeyService(windowHandle,
            () => ShowQuickPopup(captureTarget: true), Settings.Hotkey);
        HotkeyRegistered = _hotkeyService.TryRegister(out var errorCode);
        if (!HotkeyRegistered)
        {
            Diagnostics.Record("注册全局快捷键", new Win32Exception(errorCode));
        }
        HotkeyErrorCode = errorCode;
        HotkeyLabel = _hotkeyService.HotkeyLabel;
        HotkeyRegistrationMethod = _hotkeyService.RegistrationMethod;
        if (isStartupLaunch)
        {
            ManagerWindow.ShowInTaskbar = false;
            ManagerWindow.ShowActivated = false;
            ManagerWindow.Opacity = 0;
            ManagerWindow.Show(); // Run the normal Loaded initialization before hiding.
            ManagerWindow.Hide();
            ManagerWindow.Opacity = 1;
        }
        else
        {
            ManagerWindow.Show();
        }

        _ = Dispatcher.InvokeAsync(() => ReleaseUpdates.CheckAsync(), DispatcherPriority.ApplicationIdle);
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        _stopUpdateChecks.Cancel();
        ReleaseBackgroundResources();
        _appIcon?.Dispose();
        _appIcon = null;
        AppDomain.CurrentDomain.UnhandledException -= LogUnhandledException;
        if (_singleInstanceMutex is not null)
        {
            if (_ownsSingleInstanceMutex)
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
        base.OnExit(e);

        if (_restartCommand is { } command)
        {
            try
            {
                // The previous instance no longer owns the hotkey or single-instance mutex.
                using var process = Process.Start(command)
                    ?? throw new InvalidOperationException("无法启动 PP 进程。");
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
            {
                Diagnostics.Record("重启 PP", exception);
                MessageBox.Show("未能重新打开 PP，请从原来的位置手动启动。",
                    "重启 PP 失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void LogUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            Diagnostics.Record(IsExiting ? "退出 PP 时发生未处理错误" : "未处理的程序错误", exception);
        }
    }

    private IntPtr HandleShowManagerMessage(IntPtr hwnd, int message, IntPtr wParam,
        IntPtr lParam, ref bool handled)
    {
        if (_showManagerMessage != 0 && (uint)message == _showManagerMessage)
        {
            handled = true;
            ShowManager();
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public void RestartApplication()
    {
        if (IsExiting) return;

        var owner = Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        if (ManagerWindow?.IsSavingOrTransferring == true)
        {
            ShowRestartMessage(owner, "请等当前操作完成后再重启 PP。", MessageBoxButton.OK);
            return;
        }

        if (ManagerWindow?.HasUnsavedChanges == true &&
            ShowRestartMessage(owner, "未保存的编辑会丢失。确定要重启 PP 吗？", MessageBoxButton.OKCancel)
                != MessageBoxResult.OK)
        {
            return;
        }

        if (Environment.ProcessPath is not { } path || !File.Exists(path))
        {
            ShowRestartMessage(owner, "找不到当前程序，请从原来的位置手动启动 PP。", MessageBoxButton.OK);
            return;
        }

        var command = new ProcessStartInfo(path);
        if (string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            command.ArgumentList.Add(typeof(App).Assembly.Location);
        }

        _restartCommand = command;
        ExitApplication();
    }

    private static MessageBoxResult ShowRestartMessage(Window? owner, string text, MessageBoxButton buttons)
    {
        var defaultResult = buttons == MessageBoxButton.OKCancel ? MessageBoxResult.Cancel : MessageBoxResult.OK;
        return owner is null
            ? MessageBox.Show(text, "重启 PP", buttons, MessageBoxImage.Information, defaultResult)
            : MessageBox.Show(owner, text, "重启 PP", buttons, MessageBoxImage.Information, defaultResult);
    }

    public void ExitApplication()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(ExitApplication));
            return;
        }

        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        _stopUpdateChecks.Cancel();
        // Unregister while the manager HWND still exists. WPF closes the windows during Shutdown.
        ReleaseBackgroundResources();
        Shutdown();
    }

    private void ReleaseBackgroundResources()
    {
        ClipboardMonitor?.Dispose();
        ClipboardMonitor = null;
        _hotkeyService?.Dispose();
        _hotkeyService = null;
        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    public void ShowTrayNotification(string title, string message)
    {
        _trayIcon?.ShowBalloonTip(1400, title, message, Forms.ToolTipIcon.Info);
    }

    public void ShowQuickPopup(bool captureTarget = false)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ShowQuickPopup(captureTarget)));
            return;
        }

        if (!IsExiting)
        {
            ManagerWindow?.ShowQuickPopup(captureTarget);
        }
    }

    public void WriteOwnClipboardText(string text)
    {
        if (ClipboardMonitor is { } monitor)
        {
            monitor.WriteOwnText(text);
        }
        else
        {
            System.Windows.Clipboard.SetText(text);
        }
    }

    public void ToggleClipboardMonitoring()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(ToggleClipboardMonitoring));
            return;
        }

        if (ClipboardMonitor is { } monitor)
        {
            monitor.SetEnabled(!monitor.IsEnabled);
        }
    }

    public void SaveRecognitionOptions(PromptRecognitionOptions options)
    {
        SaveSettings(Settings with { Recognition = options });
    }

    public void SaveSettings(AppSettings settings)
    {
        _settingsStore.Save(settings);
        Settings = settings;
        UiAppearanceService.ApplyTheme(settings.DarkMode);
        ManagerWindow?.ApplyAppearance();
        ClipboardMonitor?.ResetRecentTextHistory();
        RecognitionSettingsError = null;
    }

    private void CreateTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _appIcon ?? SystemIcons.Application,
            Text = "提示词口袋 · 双击打开，右键呼出菜单",
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowManager();
        _trayIcon.MouseUp += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Right)
            {
                _ = Dispatcher.BeginInvoke(new Action(ShowTrayMenu),
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
        };
    }

    private void ShowTrayMenu()
    {
        if (IsExiting)
        {
            return;
        }

        if (_trayMenuWindow is { IsVisible: true })
        {
            _trayMenuWindow.Activate();
            return;
        }

        _trayMenuWindow = new TrayMenuWindow(this, Forms.Cursor.Position);
        _trayMenuWindow.Closed += (_, _) => _trayMenuWindow = null;
        _trayMenuWindow.Show();
        _trayMenuWindow.Activate();
    }

    private static Icon CreateAppIcon()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("PromptPocket.AppIcon.ico")
            ?? throw new InvalidOperationException("未找到内置应用图标。");
        using var source = new Icon(stream);
        return (Icon)source.Clone();
    }

    public void ShowManager()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(ShowManager));
            return;
        }

        if (IsExiting || ManagerWindow is null)
        {
            return;
        }

        if (!ManagerWindow.IsVisible)
        {
            ManagerWindow.ShowInTaskbar = true;
            ManagerWindow.ShowActivated = true;
            ManagerWindow.Show();
        }

        if (ManagerWindow.WindowState == System.Windows.WindowState.Minimized)
        {
            ManagerWindow.WindowState = System.Windows.WindowState.Normal;
        }

        ManagerWindow.Activate();
    }
}
