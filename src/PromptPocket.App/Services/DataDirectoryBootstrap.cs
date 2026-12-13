using System.IO;

namespace PromptPocket.Services;

public static class DataDirectoryBootstrap
{
    public static void Configure()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROMPTPOCKET_DATA_DIR")))
        {
            return;
        }

        var locationFile = Path.Combine(AppContext.BaseDirectory, "data-path.txt");
        if (!File.Exists(locationFile))
        {
            return;
        }

        var configuredPath = File.ReadAllText(locationFile).Trim();
        if (string.IsNullOrWhiteSpace(configuredPath) || !Path.IsPathFullyQualified(configuredPath) ||
            !Directory.Exists(configuredPath))
        {
            throw new InvalidDataException(
                $"数据目录配置无效：{locationFile}。请检查 data-path.txt 指向现有文件夹。");
        }

        Environment.SetEnvironmentVariable("PROMPTPOCKET_DATA_DIR", Path.GetFullPath(configuredPath));
    }
}
