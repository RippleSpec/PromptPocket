using Microsoft.Win32;

namespace PromptPocket.Services;

/// <summary>Registers PP for the current Windows user's logon only.</summary>
public static class StartupRegistrationService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PromptPocket";

    public static string CurrentCommand => $"\"{Environment.ProcessPath ??
        throw new InvalidOperationException("无法确定当前程序路径。点开机自启前请直接运行 PP.exe。")}\" --startup";

    public static string? GetRegisteredCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
        return key?.GetValue(ValueName) as string;
    }

    public static bool IsEnabledForCurrentExecutable() =>
        string.Equals(GetRegisteredCommand(), CurrentCommand, StringComparison.OrdinalIgnoreCase);

    public static void SetEnabled(bool enabled) => RestoreCommand(enabled ? CurrentCommand : null);

    public static void RestoreCommand(string? command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("无法打开当前用户的开机启动项。");
        if (command is null)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
    }
}
