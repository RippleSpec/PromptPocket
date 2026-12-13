using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PromptPocket.Core.Services;

namespace PromptPocket.Services;

public sealed class RecognitionSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;

    public RecognitionSettingsStore()
    {
        var dataDirectory = Environment.GetEnvironmentVariable("PROMPTPOCKET_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PromptPocket");
        _filePath = Path.Combine(dataDirectory, "recognition-settings.json");
    }

    public PromptRecognitionOptions Load()
    {
        if (!File.Exists(_filePath))
        {
            return new PromptRecognitionOptions();
        }

        var settings = JsonSerializer.Deserialize<StoredOptions>(File.ReadAllText(_filePath), JsonOptions)
            ?? throw new InvalidDataException("识别设置文件为空。");
        if (!Enum.IsDefined(settings.Mode))
        {
            throw new InvalidDataException("识别模式无效。");
        }

        return new PromptRecognitionOptions
        {
            Mode = settings.Mode,
            MinimumScore = settings.MinimumScore
        };
    }

    public void Save(PromptRecognitionOptions options)
    {
        var directory = Path.GetDirectoryName(_filePath)
            ?? throw new InvalidOperationException("无法确定设置目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = _filePath + ".tmp";
        var contents = JsonSerializer.Serialize(
            new StoredOptions(options.Mode, options.EffectiveMinimumScore), JsonOptions);
        File.WriteAllText(temporaryPath, contents);
        File.Move(temporaryPath, _filePath, overwrite: true);
    }

    private sealed record StoredOptions(PromptRecognitionMode Mode, int? MinimumScore);
}
