using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PromptPocket.Core.Services;

namespace PromptPocket.Services;

public sealed record AppSettings
{
    public PromptRecognitionOptions Recognition { get; init; } = new();
    public string Hotkey { get; init; } = "Ctrl+Shift+F12";
    public string IgnoredApps { get; init; } = string.Empty;
    public double ManagerFontSize { get; init; } = 13;
    public double QuickFontSize { get; init; } = 13;
    public bool DarkMode { get; init; }
    public bool ReminderSound { get; init; } = true;

    public bool IgnoresProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var normalized = Path.GetFileNameWithoutExtension(processName);
        return IgnoredApps.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Any(value => string.Equals(
                Path.GetFileNameWithoutExtension(value.Trim()), normalized,
                StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly string _filePath;

    public AppSettingsStore()
    {
        var directory = Environment.GetEnvironmentVariable("PROMPTPOCKET_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PromptPocket");
        _filePath = Path.Combine(directory, "settings.json");
    }

    public AppSettings Load()
    {
        if (!File.Exists(_filePath))
        {
            return new AppSettings
            {
                Recognition = new RecognitionSettingsStore().Load()
            };
        }

        var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath), JsonOptions)
            ?? throw new InvalidDataException("设置文件为空。");
        if (!Enum.IsDefined(settings.Recognition.Mode) ||
            !GlobalHotkeyService.SupportedLabels.Contains(settings.Hotkey) ||
            settings.ManagerFontSize is < 11 or > 16 ||
            settings.QuickFontSize is < 11 or > 16)
        {
            throw new InvalidDataException("设置文件包含无效选项。");
        }

        return settings;
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(_filePath)
            ?? throw new InvalidOperationException("无法确定设置目录。");
        Directory.CreateDirectory(directory);
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(tempPath, _filePath, overwrite: true);
    }
}
