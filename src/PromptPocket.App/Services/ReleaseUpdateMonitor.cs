using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace PromptPocket.Services;

// Called from the UI dispatcher, which also receives change notifications.
internal sealed class ReleaseUpdateMonitor(
    ReleaseUpdateChecker checker, AppDiagnostics diagnostics, CancellationToken shutdownToken)
{
    private bool _showFailure;

    public bool IsChecking { get; private set; }
    public ReleaseUpdateResult? LatestResult { get; private set; }
    public string? FailureMessage { get; private set; }
    public event Action? Changed;

    public async Task CheckAsync(bool userRequested = false)
    {
        if (shutdownToken.IsCancellationRequested) return;
        if (IsChecking)
        {
            _showFailure |= userRequested;
            return;
        }

        IsChecking = true;
        _showFailure = userRequested;
        FailureMessage = null;
        Changed?.Invoke();
        try
        {
            var result = await checker.CheckAsync(AppDiagnostics.Version, shutdownToken);
            if (!shutdownToken.IsCancellationRequested) LatestResult = result;
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
            // PP is exiting.
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or
                                          JsonException or InvalidDataException)
        {
            if (_showFailure)
            {
                diagnostics.Record("检查更新", exception);
                FailureMessage = exception switch
                {
                    HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }
                        => "GitHub 暂时无法处理检查，请稍后重试。",
                    JsonException or InvalidDataException => "无法识别 GitHub 的发布信息，请稍后重试。",
                    _ => "暂时无法连接 GitHub，请检查网络后重试。"
                };
            }
        }
        finally
        {
            IsChecking = false;
            if (!shutdownToken.IsCancellationRequested) Changed?.Invoke();
        }
    }
}
