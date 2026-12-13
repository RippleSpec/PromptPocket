namespace PromptPocket.Core.Services;

/// <summary>为新提示词提供可编辑的本地建议，不调用网络服务。</summary>
public static class PromptMetadataSuggester
{
    private const int MaxSuggestedTitleLength = 40;

    private static readonly (string Tag, string[] Keywords)[] TagRules =
    [
        ("学习", ["学习", "复习", "考试", "解题", "题目", "知识点", "讲解", "练习"]),
        ("编程", ["编程", "代码", "函数", "算法", "脚本", "报错", "python", "java", "c#", "sql", "api", "bug"]),
        ("工作", ["工作", "职场", "汇报", "会议", "项目", "绩效", "方案", "通知"]),
        ("邮件", ["邮件", "收件人", "发件人", "主题行", "email", "e-mail"])
    ];

    public static string SuggestTitle(string body)
    {
        var text = body.Trim();
        if (text.StartsWith("提示词：", StringComparison.Ordinal) ||
            text.StartsWith("提示词:", StringComparison.Ordinal))
        {
            text = text[4..].TrimStart();
        }

        if (text.Length == 0)
        {
            return string.Empty;
        }

        var end = text.IndexOfAny(['。', '！', '？', '.', '!', '?', '；', ';', '\n', '\r']);
        var sentence = (end >= 0 ? text[..end] : text).Trim();
        if (sentence.Length == 0)
        {
            return string.Empty;
        }

        return sentence.Length > MaxSuggestedTitleLength
            ? sentence[..MaxSuggestedTitleLength].TrimEnd() + "…"
            : sentence;
    }

    public static string SuggestTags(string body) => string.Join(", ", TagRules
        .Where(rule => rule.Keywords.Any(keyword =>
            body.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
        .Select(rule => rule.Tag));
}
