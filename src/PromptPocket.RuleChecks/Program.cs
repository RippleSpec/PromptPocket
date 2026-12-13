using System.Text.Json;
using System.Text.Json.Serialization;
using PromptPocket.Core.Services;

if (args.Length == 1 && args[0] == "--transfer")
{
    return await TransferChecks.RunAsync();
}

if (args.Length == 1 && args[0] == "--metadata")
{
    return MetadataChecks.Run();
}

if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("用法：dotnet run --project src/PromptPocket.RuleChecks -- samples/prompt-classification.json");
    return 2;
}

var samples = JsonSerializer.Deserialize<List<RuleSample>>(
    File.ReadAllText(args[0]), new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    });
if (samples is null || samples.Count == 0)
{
    Console.Error.WriteLine("样本文件为空。");
    return 2;
}

var classifier = new PromptCandidateClassifier();
var truePositive = 0;
var falsePositive = 0;
var falseNegative = 0;
var trueNegative = 0;
var duplicateFailures = 0;
foreach (var sample in samples)
{
    var options = new PromptRecognitionOptions
    {
        Mode = sample.Mode,
        MinimumScore = sample.MinimumScore
    };
    var result = classifier.Evaluate(sample.Text, sample.ExistingBodies, options);
    var passed = result.IsCandidate == sample.ExpectedCandidate
        && result.IsDuplicate == sample.ExpectedDuplicate;
    if (sample.ExpectedCandidate && result.IsCandidate) truePositive++;
    else if (!sample.ExpectedCandidate && result.IsCandidate) falsePositive++;
    else if (sample.ExpectedCandidate) falseNegative++;
    else trueNegative++;
    if (result.IsDuplicate != sample.ExpectedDuplicate) duplicateFailures++;

    Console.WriteLine($"{(passed ? "通过" : "失败")} | {sample.Name} | {options.Mode} 门槛={options.EffectiveMinimumScore} " +
        $"预期={sample.ExpectedCandidate} 实际={result.IsCandidate} 重复={result.IsDuplicate} 分数={result.Score} | " +
        string.Join("；", result.Reasons));
}

Console.WriteLine($"总计 {samples.Count} 条：命中 {truePositive}，误判 {falsePositive}，漏判 {falseNegative}，正确排除 {trueNegative}，重复判断错误 {duplicateFailures}。");
return falsePositive + falseNegative + duplicateFailures == 0 ? 0 : 1;

internal sealed record RuleSample(
    string Name,
    bool ExpectedCandidate,
    string Text,
    bool ExpectedDuplicate = false,
    string[]? ExistingBodies = null,
    PromptRecognitionMode Mode = PromptRecognitionMode.Balanced,
    int? MinimumScore = null);
