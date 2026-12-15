using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PromptPocket.Services;

/// <summary>Registers PP for the current Windows user's logon only.</summary>
public static class StartupRegistrationService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PromptPocket";
    private static readonly Regex StartupCommand = new("\\A\"([^\"]+)\"\\s+--startup\\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string CurrentCommand => IsPromptPocketExecutable(Environment.ProcessPath)
        ? $"\"{Environment.ProcessPath}\" --startup"
        : throw new InvalidOperationException("无法确定 PP 的启动程序。请直接运行 PromptPocket.exe 后再启用自启。");

    public static string? GetRegisteredCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
        return key?.GetValue(ValueName) as string;
    }

    internal static string? ReadRegisteredExecutable(string? command)
    {
        var match = StartupCommand.Match(command ?? string.Empty);
        if (!match.Success) return null;

        var executable = match.Groups[1].Value;
        if (!Path.IsPathFullyQualified(executable) || !IsPromptPocketExecutable(executable))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(executable);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal static void MigrateToCurrentBuild(string dataDirectory)
    {
        var registeredCommand = GetRegisteredCommand();
        var registeredExe = ReadRegisteredExecutable(registeredCommand);
        var currentExe = Environment.ProcessPath;
        if (registeredExe is not null && currentExe is not null &&
            IsUpgrade(registeredExe, currentExe, AppDiagnostics.Version, dataDirectory) &&
            string.Equals(GetRegisteredCommand(), registeredCommand, StringComparison.Ordinal))
        {
            RestoreCommand(CurrentCommand);
        }
    }

    internal static bool IsUpgrade(string registeredExe, string currentExe, string currentVersion, string dataDirectory)
    {
        if (!IsPromptPocketExecutable(currentExe) || SamePath(registeredExe, currentExe) ||
            registeredExe.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var oldFolder = Path.GetDirectoryName(registeredExe)!;
        var newFolder = Path.GetDirectoryName(currentExe)!;
        var versionFromFolder = GetVersionFromFolder(oldFolder);
        string? oldVersion;
        if (File.Exists(registeredExe))
        {
            var file = FileVersionInfo.GetVersionInfo(registeredExe);
            if (file.ProductName != "PromptPocket") return false;
            oldVersion = file.ProductVersion;

            // Builds from the original V0.1 trial folders reported the SDK's default version 1.0.0.
            if (oldVersion?.Split('+', 2)[0] == "1.0.0" && versionFromFolder == "0.1")
            {
                oldVersion = versionFromFolder;
            }

            if (!UsesSameDataDirectory(oldFolder, dataDirectory)) return false;
        }
        else
        {
            // If the old binary is gone, migrate only between recognized versioned sibling folders.
            if (GetVersionFromFolder(newFolder) != currentVersion ||
                !SamePath(Path.GetDirectoryName(oldFolder) ?? string.Empty, Path.GetDirectoryName(newFolder) ?? string.Empty))
            {
                return false;
            }

            if (File.Exists(Path.Combine(oldFolder, "data-path.txt")) && !UsesSameDataDirectory(oldFolder, dataDirectory))
            {
                return false;
            }

            oldVersion = versionFromFolder;
        }

        return TryReadBuild(currentVersion, out var current) && TryReadBuild(oldVersion, out var previous) &&
            (current.Number > previous.Number || (current.Number == previous.Number && current.Preview > previous.Preview));
    }

    private static bool UsesSameDataDirectory(string folder, string currentDirectory)
    {
        var pointer = Path.Combine(folder, "data-path.txt");
        var directory = File.Exists(pointer)
            ? File.ReadAllText(pointer).Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PromptPocket");
        return Path.IsPathFullyQualified(directory) && SamePath(Path.GetFullPath(directory), Path.GetFullPath(currentDirectory));
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);

    private static bool IsPromptPocketExecutable(string? executable) =>
        string.Equals(Path.GetFileName(executable), "PromptPocket.exe", StringComparison.OrdinalIgnoreCase);

    private static string? GetVersionFromFolder(string folder)
    {
        const string prefix = "PromptPocket-v";
        var name = Path.GetFileName(folder);
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var version = name[prefix.Length..];
        return version is "0.1-keyboard" or "0.1-tray-fix" or "0.1-share" ? "0.1" : version;
    }

    private static bool TryReadBuild(string? value, out (Version Number, int Preview) build)
    {
        build = default;
        if (value is null) return false;
        var parts = value.Split('+', 2)[0].Split('-', 2);
        if (!Version.TryParse(parts[0], out var number) || number.Revision >= 0) return false;
        var preview = int.MaxValue; // A stable build is newer than any preview of the same version.
        if (parts.Length == 2 && (!parts[1].StartsWith("preview.", StringComparison.Ordinal) ||
                                  !int.TryParse(parts[1].AsSpan(8), out preview) || preview <= 0 || preview == int.MaxValue))
        {
            return false;
        }

        build = (new Version(number.Major, number.Minor, Math.Max(0, number.Build)), preview);
        return true;
    }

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
