using System.Net;
using System.Text;
using VscnLanguagePackUpdater;
using Xunit;

namespace Updater.Tests;

public sealed class GitHubNetworkTests
{
    private static readonly UpdaterConfig Direct = new() { GithubUrlTemplates = ["{url}"] };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StalledPreferredAddressDoesNotBlockOtherFamily(bool preferIpv6)
    {
        var first = preferIpv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback;
        var second = preferIpv6 ? IPAddress.Loopback : IPAddress.IPv6Loopback;
        using var connected = new MemoryStream();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        bool stalledAttemptCancelled = false;
        var stream = await UpdateConnection.ConnectFirstAsync([first, second], 443, Connect, deadline.Token);
        Assert.Same(connected, stream);
        Assert.True(stream.CanRead);
        Assert.True(stalledAttemptCancelled);

        async ValueTask<Stream> Connect(IPEndPoint endpoint, CancellationToken token)
        {
            if (endpoint.Address.Equals(second)) return connected;
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { stalledAttemptCancelled = token.IsCancellationRequested; }
            throw new InvalidOperationException("Expected the stalled connection to be cancelled");
        }
    }

    [Fact]
    public async Task HeaderTimeoutReportsTheOperationAndTheRedirectHost()
    {
        using var client = new GitHubReleaseClient(TimeSpan.FromMilliseconds(150), Direct, new Handler(async (uri, token) =>
        {
            if (uri.AbsolutePath != "/metadata")
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                    { Headers = { Location = new Uri("https://github.com/metadata") } };
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("Expected request deadline");
        }));
        var error = await Assert.ThrowsAsync<TimeoutException>(() => client.GetLatestReleaseAsync(ManagedMod.LanguagePack, default));
        Assert.Contains("查询 vscnlangpack 版本", error.Message);
        Assert.Contains("github.com", error.Message);
        Assert.Contains("响应头", error.Message);
    }

    [Fact]
    public async Task StalledDownloadReportsTheTransferAndProgress()
    {
        Assert.True(PackageVersion.TryParse("26.11.12", out var version));
        var release = new GitHubRelease(ManagedMod.LanguagePack, version,
            new Uri("https://release-assets.githubusercontent.com/storage.zip"));
        using var client = new GitHubReleaseClient(TimeSpan.FromMilliseconds(150), Direct,
            new Handler((_, _) => ResponseWithStream(new PacedStream([1, 2], 1, Timeout.InfiniteTimeSpan))));
        var path = Path.Combine(Path.GetTempPath(), $"vscn-{Guid.NewGuid():N}.download");
        try
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(() =>
                client.DownloadPackageAsync(release, path, default));
            Assert.Contains("下载 vscnlangpack 26.11.12", error.Message);
            Assert.Contains("release-assets.githubusercontent.com", error.Message);
            Assert.Contains("已收到 1 字节", error.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ProgressKeepsTransferAliveBeyondTheTimeout()
    {
        var metadata = Encoding.UTF8.GetBytes("""
            {"tag_name":"v26.11.12","assets":[{"name":"vscnlangpack-26.11.12.zip",
            "browser_download_url":"https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases/download/v26.11.12/vscnlangpack-26.11.12.zip"}]}
            """);
        using var client = new GitHubReleaseClient(TimeSpan.FromMilliseconds(500), Direct,
            new Handler((_, _) => ResponseWithStream(new PacedStream(metadata, 16, TimeSpan.FromMilliseconds(100)))));
        var release = await client.GetLatestReleaseAsync(ManagedMod.LanguagePack, default);
        Assert.Equal("26.11.12", release.Version.ToString());
    }

    [Fact]
    public async Task GameShutdownPropagatesCancellation()
    {
        using var stopping = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(10), Direct, new Handler(async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("Expected caller cancellation");
        }));
        var lookup = client.GetLatestReleaseAsync(ManagedMod.Updater, stopping.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stopping.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
    }

    private static Task<HttpResponseMessage> ResponseWithStream(Stream stream) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) });

    private sealed class Handler(Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            respond(request.RequestUri!, token);
    }

    private sealed class PacedStream(byte[] data, int chunkSize, TimeSpan pause) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position > 0 && Position < Length) await Task.Delay(pause, cancellationToken);
            return await base.ReadAsync(buffer[..Math.Min(chunkSize, buffer.Length)], cancellationToken);
        }
    }
}
