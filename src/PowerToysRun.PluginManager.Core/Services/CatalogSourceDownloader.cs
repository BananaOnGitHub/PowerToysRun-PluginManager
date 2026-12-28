using System.Net;

namespace PowerToysRun.PluginManager.Core.Services;

public sealed class CatalogSourceDownloader(
    HttpClient httpClient,
    Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
{
    private const int MaxRetries = 3;

    public async Task<string> GetStringAsync(
        string url,
        Action<int, TimeSpan, Exception>? onRetry = null,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await httpClient.GetStringAsync(url, cancellationToken);
            }
            catch (Exception exception) when (attempt < MaxRetries &&
                !cancellationToken.IsCancellationRequested && IsTransient(exception))
            {
                var delay = TimeSpan.FromSeconds(2 << attempt);
                onRetry?.Invoke(attempt + 1, delay, exception);
                await (delayAsync?.Invoke(delay, cancellationToken) ?? Task.Delay(delay, cancellationToken));
            }
        }
    }

    private static bool IsTransient(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } => true,
        HttpRequestException { StatusCode: { } statusCode } => (int)statusCode is >= 500 and <= 599,
        OperationCanceledException { InnerException: TimeoutException } => true,
        _ => false,
    };
}
