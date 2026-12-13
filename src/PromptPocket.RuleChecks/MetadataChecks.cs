using PromptPocket.Core.Services;

internal static class MetadataChecks
{
    public static int Run()
    {
        var cases = new (string Body, string Title, string Tags)[]
        {
            ("请讲解这道题。再给两道练习题。", "请讲解这道题", "学习"),
            ("提示词：\n请用 Python 代码写一封工作邮件。", "请用 Python 代码写一封工作邮件", "编程, 工作, 邮件"),
            ("请概括这段文字。", "请概括这段文字", ""),
            ("请用清晰的步骤解释这个复杂的问题并提供每一步的推导过程以及所有需要注意的细节和例子。", "请用清晰的步骤解释这个复杂的问题并提供每一步的推导过程以及所有需要注意的细节和例…", "")
        };

        var failed = 0;
        foreach (var sample in cases)
        {
            var title = PromptMetadataSuggester.SuggestTitle(sample.Body);
            var tags = PromptMetadataSuggester.SuggestTags(sample.Body);
            if (title != sample.Title || tags != sample.Tags)
            {
                Console.Error.WriteLine($"失败：预期 [{sample.Title}] [{sample.Tags}]，实际 [{title}] [{tags}]");
                failed++;
            }
        }
        Console.WriteLine($"元数据建议：{cases.Length - failed}/{cases.Length} 通过。");
        return failed == 0 ? 0 : 1;
    }
}
