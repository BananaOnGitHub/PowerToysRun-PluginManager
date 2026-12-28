using System.Net;
using PowerToysRun.PluginManager.Core.Services;

namespace PowerToysRun.PluginManager.Core.Tests;

public sealed class CatalogSourceDownloaderTests
{
    private const string SourceUrl = "https://example.com/catalog.md";

    [Fact]
    public async Task RecoversFromTemporaryFailuresWithExponentialBackoff()
    {
        using var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway, HttpStatusCode.OK);
        using var client = new HttpClient(handler);
        var delays = new List<TimeSpan>();
        var downloader = new CatalogSourceDownloader(client, (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });

        Assert.Equal("catalog", await downloader.GetStringAsync(SourceUrl));
        Assert.Equal(4, handler.Requests);
        Assert.Equal(new[] { 2d, 4d, 8d }, delays.Select(delay => delay.TotalSeconds));
    }

    [Fact]
    public async Task PersistentFailureStopsAfterThreeRetries()
    {
        using var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable);
        using var client = new HttpClient(handler);
        var downloader = new CatalogSourceDownloader(client, (_, _) => Task.CompletedTask);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => downloader.GetStringAsync(SourceUrl));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Equal(4, handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task PermanentFailureIsNotRetried(HttpStatusCode statusCode)
    {
        using var handler = new SequenceHandler(statusCode);
        using var client = new HttpClient(handler);
        var downloader = new CatalogSourceDownloader(client, (_, _) => Task.CompletedTask);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => downloader.GetStringAsync(SourceUrl));

        Assert.Equal(statusCode, error.StatusCode);
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task CancellationDuringBackoffStopsFurtherRequests()
    {
        using var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable);
        using var client = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        var downloader = new CatalogSourceDownloader(client, (_, token) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled(token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            downloader.GetStringAsync(SourceUrl, cancellationToken: cancellation.Token));

        Assert.Equal(1, handler.Requests);
    }

    private sealed class SequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var status = statuses[Math.Min(Requests++, statuses.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("catalog") });
        }
    }
}
