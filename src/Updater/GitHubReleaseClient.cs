using System.Net;
using System.Text.Json;

namespace VscnLanguagePackUpdater;

internal sealed class GitHubReleaseClient : IDisposable
{
    private const int MaxMetadataBytes = 4 * 1024 * 1024;
    private const int MaxDownloadBytes = 128 * 1024 * 1024;
    private const int MaxRedirects = 5;
    private readonly HttpClient httpClient;
    private readonly TimeSpan timeout;

    public GitHubReleaseClient(TimeSpan timeout, HttpMessageHandler? handler = null)
    {
        this.timeout = timeout;
        httpClient = new HttpClient(handler ?? new SocketsHttpHandler
        {
            ConnectCallback = UpdateConnection.ConnectAsync,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = Timeout.InfiniteTimeSpan };
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UpdaterConstants.UserAgent);
    }

    public async Task<GitHubRelease> GetLatestReleaseAsync(ManagedMod target, CancellationToken cancellationToken)
    {
        var operation = $"查询 {target.Id} 版本";
        using var buffer = new MemoryStream();
        try
        {
            await CopyResponseAsync(UpdaterConstants.LatestReleaseApi, buffer, MaxMetadataBytes, operation, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            // GitHub's latest page redirects to the published tag even when the anonymous API quota is exhausted.
            var page = UpdaterConstants.LatestReleasePage;
            using var response = await SendAsync(page, operation, cancellationToken);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                return GitHubRelease.FromTagPage(new Uri(page, location), target);
            response.EnsureSuccessStatusCode();
            throw new InvalidDataException("GitHub 最新发布页未返回版本标签。");
        }

        buffer.Position = 0;
        using var json = JsonDocument.Parse(buffer);
        return GitHubRelease.FromApi(json.RootElement, target);
    }

    public async Task DownloadPackageAsync(GitHubRelease release, string path, CancellationToken cancellationToken)
    {
        await using (var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await CopyResponseAsync(release.DownloadUri, destination, MaxDownloadBytes,
                $"下载 {release.Mod.Id} {release.Version}", cancellationToken);
            destination.Flush(flushToDisk: true);
        }

        PackageInstaller.ValidatePackageZip(path, release.Mod, release.Version);
    }

    private async Task<HttpResponseMessage> SendAsync(Uri url, string operation, CancellationToken token)
    {
        if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
            url.IdnHost is not ("api.github.com" or "github.com" or "release-assets.githubusercontent.com"
                or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
            throw new InvalidOperationException($"更新地址不受信任：{url.Authority}");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try
        {
            return await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new TimeoutException($"{operation}超时（{url.Authority}，等待响应头超过 {timeout.TotalSeconds:g} 秒）。", ex);
        }
    }

    private async Task<HttpResponseMessage> GetAsync(Uri url, string operation, CancellationToken token)
    {
        for (var redirects = 0; ; redirects++)
        {
            var response = await SendAsync(url, operation, token);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                if ((int)response.StatusCode is < 300 or >= 400) response.EnsureSuccessStatusCode();
                if (redirects >= MaxRedirects || response.Headers.Location is null)
                {
                    throw new HttpRequestException("更新地址重定向次数过多或缺少目标地址。");
                }
                url = new Uri(url, response.Headers.Location);
            }
        }
    }

    private async Task CopyResponseAsync(Uri url, Stream destination, long limit, string operation, CancellationToken token)
    {
        using var response = await GetAsync(url, operation, token);
        var host = (response.RequestMessage?.RequestUri ?? url).Authority;
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("下载响应超过允许的大小限制。");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        long total = 0;
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(deadline.Token);
            var buffer = new byte[81920];
            while (true)
            {
                var read = await source.ReadAsync(buffer, deadline.Token);
                if (read == 0) break;
                deadline.CancelAfter(timeout);
                total += read;
                if (total > limit) throw new InvalidDataException("下载响应超过允许的大小限制。");
                await destination.WriteAsync(buffer.AsMemory(0, read), deadline.Token);
            }
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !token.IsCancellationRequested)
        {
            throw new TimeoutException($"{operation}超时（{host}，已收到 {total} 字节，连续 {timeout.TotalSeconds:g} 秒未收到数据）。", ex);
        }
    }

    public void Dispose() => httpClient.Dispose();
}
