using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace PromptPocket.Services;

internal sealed class AppDiagnostics
{
    private const int RecentErrorLimit = 12;
    private const int LogSizeLimit = 64 * 1024;
    private readonly object _gate = new();
    private readonly string _path;
    private List<ErrorEntry>? _entries;

    public static string Version { get; } = typeof(AppDiagnostics).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "未知";

    public AppDiagnostics(string directory)
    {
        _path = Path.Combine(directory, "diagnostics.json");
    }

    public void Record(string operation, Exception exception)
    {
        var origin = new StackTrace(exception, fNeedFileInfo: false).GetFrames()
            .Select(frame => frame.GetMethod())
            .FirstOrDefault(method => method?.DeclaringType?.Assembly == typeof(AppDiagnostics).Assembly);
        var error = exception is Win32Exception native
            ? $"{exception.GetType().Name} (Win32 {native.NativeErrorCode})"
            : $"{exception.GetType().Name} (0x{exception.HResult:X8})";
        if (origin?.DeclaringType is { } type)
        {
            error += $" · {type.Name}.{origin.Name}";
        }

        lock (_gate)
        {
            var entries = _entries ??= ReadEntries();
            entries.Add(new ErrorEntry(DateTimeOffset.UtcNow, Version, operation, error));
            if (entries.Count > RecentErrorLimit)
            {
                entries.RemoveAt(0);
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var temporaryPath = _path + ".tmp";
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entries));
                File.Move(temporaryPath, _path, overwrite: true);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // The current session can still report these entries when storage is unavailable.
            }
        }
    }

    public string GetSummary()
    {
        var summary = new StringBuilder();
        summary.AppendLine($"PromptPocket {Version}");
        lock (_gate)
        {
            var entries = _entries ??= ReadEntries();
            if (entries.Count == 0)
            {
                return summary.Append("暂无错误记录。").ToString();
            }

            foreach (var entry in Enumerable.Reverse(entries))
            {
                summary.AppendLine(
                    $"{entry.TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz} · {entry.Version} · {entry.Operation}");
                summary.AppendLine(entry.Error);
            }
        }

        return summary.ToString().TrimEnd();
    }

    private List<ErrorEntry> ReadEntries()
    {
        try
        {
            var file = new FileInfo(_path);
            if (file.Exists && file.Length <= LogSizeLimit)
            {
                var entries = JsonSerializer.Deserialize<List<ErrorEntry>>(File.ReadAllText(_path));
                if (entries is not null)
                {
                    return entries.TakeLast(RecentErrorLimit).ToList();
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable log must not affect the app or block new records.
        }

        return [];
    }

    private sealed record ErrorEntry(DateTimeOffset TimeUtc, string Version, string Operation, string Error);
}
