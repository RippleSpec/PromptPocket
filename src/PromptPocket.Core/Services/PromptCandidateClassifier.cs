using System.Text;
using System.Text.RegularExpressions;

namespace PromptPocket.Core.Services;

public sealed record PromptClassificationResult(
    bool IsCandidate,
    bool IsDuplicate,
    int Score,
    IReadOnlyList<string> Reasons);

public enum PromptRecognitionMode
{
    Broad,
    Balanced,
    RoleOnly
}

public sealed record PromptRecognitionOptions
{
    public PromptRecognitionMode Mode { get; init; } = PromptRecognitionMode.Balanced;
    public int? MinimumScore { get; init; }

    public int EffectiveMinimumScore => Math.Clamp(
        MinimumScore ?? (Mode switch
        {
            PromptRecognitionMode.Broad => 4,
            PromptRecognitionMode.RoleOnly => 5,
            _ => PromptCandidateClassifier.CandidateThreshold
        }), 1, 12);
}

public sealed class PromptCandidateClassifier
{
    public const int CandidateThreshold = 6;
    private const int MinimumLength = 16;
    private const int BroadMinimumLength = 4;
    private const int MaximumLength = 100_000;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline;

    private static readonly Regex RequestCue = new(
        @"^\s*(?:请(?:你|帮我|根据|按照|将|以)?|帮我|给我|我希望你|我需要你|你需要|你的任务|任务\s*[:：]|please\b|act as\b|i want you to\b|you are\b)",
        Options, RegexTimeout);
    private static readonly Regex RoleCue = new(
        @"^\s*(?:(?:角色\s*[:：]\s*)?(?:你(?:现在)?是|扮演|作为一.{0,12}(?:专家|顾问|编辑|老师|经理)|act as\b|you are\b)|请(?:你)?扮演)",
        Options, RegexTimeout);
    private static readonly Regex PromptWrapper = new(
        @"^\s*(?:提示词|prompt)\s*[:：]",
        Options, RegexTimeout);
    private static readonly Regex ConversationalRequest = new(
        @"(?:^|[，。！？!?])\s*(?:你(?:先)?看(?:一下|看)|帮我(?:看|检查)|你觉得|你认为|能否帮我|可以帮我)",
        Options, RegexTimeout);
    private static readonly Regex ImperativeCue = new(
        @"^\s*(?:总结|分析|撰写|写一|生成|提取|解释|输出|改写|翻译|列出|规划|设计|比较|审查|润色|整理|回答|制定|模拟|summarize\b|analy[sz]e\b|write\b|draft\b|translate\b|extract\b|explain\b|compare\b|design\b|list\b|create\b)",
        Options, RegexTimeout);
    private static readonly Regex TaskVerb = new(
        @"总结|分析|撰写|写一|生成|提取|解释|输出|改写|翻译|列出|规划|设计|比较|审查|润色|整理|回答|制定|模拟|检查|评价|区别|对不对|是否正确|核对|校对|纠正|看一下|看看|\b(?:summarize|analyse|analyze|write|draft|translate|extract|explain|compare|design|list|create)\b",
        Options, RegexTimeout);
    private static readonly Regex StructureCue = new(
        @"^\s*(?:背景|目标|任务|要求|输出格式|输出|输入|限制|角色)\s*[:：]",
        Options, RegexTimeout);
    private static readonly Regex OutputCue = new(
        @"输出格式|按.{0,18}(?:格式|表格|步骤)|表格|分点|列表|提纲|邮件|报告|markdown|json|\b(?:table|bullets|format)\b",
        Options, RegexTimeout);
    private static readonly Regex ConstraintCue = new(
        @"必须|不要|不得|避免|仅限|只需|控制在|不超过|至少|保留原文|\b(?:must|do not|only|within)\b",
        Options, RegexTimeout);
    private static readonly Regex SensitiveOnly = new(
        @"^\s*(?:(?:密码|验证码|口令|otp|api[_-]?key|token|secret)\s*[:=：]\s*\S+|https?://\S+|\S+@\S+\.\S+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
    private static readonly Regex ContainsCredentialLine = new(
        @"^\s*(?:密码|验证码|口令|otp|api[_-]?key|token|secret)\s*[:=：]\s*\S+",
        Options, RegexTimeout);
    private static readonly Regex CodeOrLogStart = new(
        @"^\s*(?:Traceback\b|Exception\s*[:：]|diff --git\b|git diff\b|(?:public|private|class|function|def|import|using)\s+\w+)",
        Options, RegexTimeout);

    public PromptClassificationResult Evaluate(
        string? text,
        IEnumerable<string>? existingBodies = null,
        PromptRecognitionOptions? options = null)
    {
        options ??= new PromptRecognitionOptions();
        var source = text?.Trim() ?? string.Empty;
        var reasons = new List<string>();
        var minimumLength = options.Mode == PromptRecognitionMode.Broad ? BroadMinimumLength : MinimumLength;
        if (source.Length < minimumLength || source.Length > MaximumLength)
        {
            reasons.Add("长度不在候选范围内");
            return new(false, false, 0, reasons);
        }

        if (existingBodies is not null)
        {
            var fingerprint = NormalizeForDuplicate(source);
            if (existingBodies.Any(body => NormalizeForDuplicate(body) == fingerprint))
            {
                reasons.Add("正文与已有提示词重复");
                return new(false, true, 0, reasons);
            }
        }

        try
        {
            if (SensitiveOnly.IsMatch(source) || ContainsCredentialLine.IsMatch(source))
            {
                reasons.Add("链接、地址或疑似凭据");
                return new(false, false, 0, reasons);
            }

            var hasRequest = RequestCue.IsMatch(source);
            var hasRole = RoleCue.IsMatch(source);
            var hasWrapper = PromptWrapper.IsMatch(source);
            var hasConversation = ConversationalRequest.IsMatch(source);
            var hasImperative = ImperativeCue.IsMatch(source);
            var hasTask = TaskVerb.IsMatch(source);
            var hasStructure = StructureCue.IsMatch(source);
            if (CodeOrLogStart.IsMatch(source) && !hasRequest && !hasImperative && !hasWrapper && !hasRole)
            {
                reasons.Add("更像代码或日志");
                return new(false, false, 0, reasons);
            }

            var score = 0;
            AddScore(hasRequest, 2, "明确请求", reasons, ref score);
            AddScore(hasWrapper, 2, "标注为提示词", reasons, ref score);
            AddScore(hasConversation, 2, "会话式请求", reasons, ref score);
            AddScore(hasImperative, 2, "祈使句开头", reasons, ref score);
            AddScore(hasTask, 2, "有具体任务", reasons, ref score);
            AddScore(hasRole, 2, "指定角色", reasons, ref score);
            AddScore(hasStructure, 1, "分段结构", reasons, ref score);
            AddScore(OutputCue.IsMatch(source), 2, "指定输出形式", reasons, ref score);
            AddScore(ConstraintCue.IsMatch(source), 1, "附带限制", reasons, ref score);
            AddScore(source.Length >= 40, 1, "有足够上下文", reasons, ref score);
            AddScore(source.Length >= 120, 1, "包含较多细节", reasons, ref score);

            var hasDirection = options.Mode switch
            {
                PromptRecognitionMode.Broad => hasRequest || hasImperative || hasRole || hasWrapper || hasConversation,
                PromptRecognitionMode.RoleOnly => hasRole,
                _ => hasRequest || hasRole || hasWrapper
            };
            if (!hasDirection)
            {
                reasons.Add(options.Mode == PromptRecognitionMode.RoleOnly
                    ? "严格模式要求指定角色"
                    : "缺少符合当前模式的指令");
            }

            return new(score >= options.EffectiveMinimumScore && hasTask && hasDirection,
                false, score, reasons);
        }
        catch (RegexMatchTimeoutException)
        {
            reasons.Add("文本过于复杂，规则检查超时");
            return new(false, false, 0, reasons);
        }
    }

    public static string NormalizeForDuplicate(string? text)
    {
        var original = text ?? string.Empty;
        string source;
        try
        {
            source = original.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            // Malformed clipboard Unicode should not terminate candidate analysis.
            source = original;
        }
        var builder = new StringBuilder(source.Length);
        var pendingSpace = false;
        foreach (var character in source)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
            }
            else
            {
                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    private static void AddScore(bool condition, int points, string reason, List<string> reasons, ref int score)
    {
        if (condition)
        {
            score += points;
            reasons.Add($"+{points} {reason}");
        }
    }
}
