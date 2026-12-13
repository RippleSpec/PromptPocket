using Microsoft.Data.Sqlite;
using PromptPocket.Core.Models;
using PromptPocket.Storage.Repositories;
using PromptPocket.Storage.Transfer;

internal static class TransferChecks
{
    public static async Task<int> RunAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PromptPocket-transfer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new SqlitePromptRepository(directory);
            await repository.InitializeAsync();
            var original = new PromptEntry
            {
                Title = "中文原稿",
                Body = "第一行，含逗号\n第二行，含\"引号\"",
                Tags = "写作,测试"
            };
            await repository.SaveAsync(original);

            var transfer = new PromptTransferService();
            var templatePath = Path.Combine(Environment.CurrentDirectory, "samples", "prompt-import-template.json");
            if (File.Exists(templatePath))
            {
                var template = transfer.Preview(templatePath, []);
                Require(template.NewCount == 3 && template.ErrorCount == 0,
                    "交付的导入模板应能直接导入三条提示词");
            }
            var jsonPath = Path.Combine(directory, "roundtrip.json");
            var csvPath = Path.Combine(directory, "roundtrip.csv");
            transfer.Export(jsonPath, await repository.GetAllAsync());
            transfer.Export(csvPath, await repository.GetAllAsync());
            foreach (var path in new[] { jsonPath, csvPath })
            {
                var preview = transfer.Preview(path, []);
                Require(preview.NewCount == 1 && preview.Rows[0].Body == original.Body,
                    $"{Path.GetExtension(path)} 中文多行往返失败");
                var duplicate = transfer.Preview(path, [original.Body]);
                Require(duplicate.DuplicateCount == 1 && !duplicate.CanCommit,
                    "重复正文未被跳过");
            }

            var invalidPath = Path.Combine(directory, "invalid.json");
            await File.WriteAllTextAsync(invalidPath,
                "[{\"Title\":\"缺少正文\"},{\"Title\":\"正常\",\"Body\":\"仍不能部分导入\"}]");
            var invalid = transfer.Preview(invalidPath, [original.Body]);
            Require(invalid.ErrorCount == 1 && !invalid.CanCommit, "错误文件应阻止整个导入");
            Require((await repository.GetAllAsync()).Count == 1, "预览不应修改数据库");

            var additions = new[]
            {
                new PromptEntry { Title = "新提示词 A", Body = "请帮我总结这段文字。" },
                new PromptEntry { Title = "新提示词 B", Body = "你是一位写作助手。\n请拟一封邮件。" }
            };
            var backupPath = await repository.BackupAndImportAsync(additions);
            Require(File.Exists(backupPath), "导入前备份不存在");
            Require((await repository.GetAllAsync()).Count == 3, "合法导入未完整写入");
            await using (var backup = new SqliteConnection($"Data Source={backupPath};Mode=ReadOnly"))
            {
                await backup.OpenAsync();
                await using var count = backup.CreateCommand();
                count.CommandText = "SELECT COUNT(*) FROM Prompts";
                Require(Convert.ToInt32(await count.ExecuteScalarAsync()) == 1,
                    "备份应保留导入前的数据");
            }

            var repeatedId = Guid.NewGuid();
            var failed = false;
            try
            {
                await repository.BackupAndImportAsync([
                    new PromptEntry { Id = repeatedId, Title = "临时 A", Body = "临时 A" },
                    new PromptEntry { Id = repeatedId, Title = "临时 B", Body = "临时 B" }
                ]);
            }
            catch (SqliteException)
            {
                failed = true;
            }

            Require(failed && (await repository.GetAllAsync()).Count == 3,
                "写入中途出错时应回滚全部新记录");
            Console.WriteLine("导入导出检查通过：中文多行、CSV 引号、重复过滤、错误预览、导入前备份、事务回滚。\n");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("导入导出检查失败：" + exception);
            return 1;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            var fullPath = Path.GetFullPath(directory);
            var tempRoot = Path.GetFullPath(Path.GetTempPath());
            if (fullPath.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(fullPath).StartsWith("PromptPocket-transfer-", StringComparison.Ordinal))
            {
                foreach (var file in Directory.GetFiles(fullPath, "*", SearchOption.AllDirectories))
                {
                    File.Delete(file);
                }

                var backups = Path.Combine(fullPath, "backups");
                if (Directory.Exists(backups)) Directory.Delete(backups);
                Directory.Delete(fullPath);
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
