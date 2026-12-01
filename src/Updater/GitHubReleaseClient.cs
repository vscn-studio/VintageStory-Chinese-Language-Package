using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace VscnLanguagePackUpdater;

internal sealed class GitHubReleaseClient : IDisposable
{
    private const int MaxMetadataBytes = 4 * 1024 * 1024;
    private const int MaxDownloadBytes = 128 * 1024 * 1024;
    private const int MaxRedirects = 5;
    private readonly HttpClient httpClient;
    private readonly TimeSpan timeout;
    private readonly UpdaterConfig config;
    private readonly Action<string>? warn;

    public GitHubReleaseClient(TimeSpan timeout, UpdaterConfig config, HttpMessageHandler? handler = null, Action<string>? warn = null)
    {
        this.timeout = timeout;
        this.config = config;
        this.warn = warn;
        httpClient = new HttpClient(handler ?? new SocketsHttpHandler
        {
            ConnectCallback = UpdateConnection.ConnectAsync,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All
        }) { Timeout = Timeout.InfiniteTimeSpan };
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UpdaterConstants.UserAgent);
    }

    public Task<GitHubRelease> GetLatestReleaseAsync(ManagedMod target, CancellationToken token)
    {
        var urls = config.CreateGithubUrls(UpdaterConstants.LatestReleaseApi, UpdaterConstants.LatestReleasePage)
            .Append(UpdaterConstants.StudioLatestRelease);
        return TryChannelsAsync(urls, url => ReadReleaseAsync(url, target, token), token);
    }

    private Task<GitHubRelease> ReadReleaseAsync(Uri url, ManagedMod target, CancellationToken token)
    {
        var operation = $"查询 {target.Id} 版本";
        return ReadResponseAsync(url, operation, async (response, finalUrl) =>
        {
            using var buffer = new MemoryStream();
            await CopyResponseAsync(response, finalUrl, buffer, MaxMetadataBytes, operation, token);
            buffer.Position = 0;
            using var json = JsonDocument.Parse(buffer);
            var release = GitHubRelease.FromApi(json.RootElement, target);
            return UpdaterConstants.IsProxy(url) ? release with { Sha256 = null } : release;
        }, token, next => GitHubRelease.TryFromTagPage(next, target));
    }

    public async Task<Uri> DownloadPackageAsync(GitHubRelease release, string path, CancellationToken token)
    {
        var urls = config.CreateGithubUrls(release.DownloadUri).ToArray();
        if (release.Sha256 is null && urls.Any(UpdaterConstants.IsProxy))
        {
            // Both ZIPs contain executable code. Authenticate mirror bytes independently of the mirror that announced them.
            foreach (var publisher in new[] { UpdaterConstants.StudioLatestRelease, UpdaterConstants.LatestReleaseApi })
            {
                try
                {
                    var verified = await ReadReleaseAsync(publisher, release.Mod, token);
                    if (verified.DownloadUri != release.DownloadUri || verified.Sha256 is null) continue;
                    release = verified;
                    break;
                }
                catch (Exception ex) when (!token.IsCancellationRequested && IsChannelFailure(ex))
                {
                    warn?.Invoke($"无法从 {publisher.Host} 获取附件摘要：{ex.Message}");
                }
            }
            if (release.Sha256 is null) urls = [release.DownloadUri];
        }

        var operation = $"下载 {release.Mod.Id} {release.Version}";
        return await TryChannelsAsync(urls, url => ReadResponseAsync(url, operation, async (response, finalUrl) =>
        {
            var destination = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            try
            {
                await using (destination)
                {
                    await CopyResponseAsync(response, finalUrl, destination, MaxDownloadBytes, operation, token);
                    destination.Flush(flushToDisk: true);
                    if (release.Sha256 is not null)
                    {
                        destination.Position = 0;
                        var hash = Convert.ToHexString(await SHA256.HashDataAsync(destination, token));
                        if (!hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("下载文件 SHA-256 校验失败。");
                    }
                }
                PackageInstaller.ValidatePackageZip(path, release.Mod, release.Version);
                return url;
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }, token), token);
    }

    private async Task<T> TryChannelsAsync<T>(IEnumerable<Uri> urls, Func<Uri, Task<T>> attempt, CancellationToken token)
    {
        Exception? lastFailure = null;
        foreach (var url in urls)
        {
            token.ThrowIfCancellationRequested();
            try { return await attempt(url); }
            catch (Exception ex) when (!token.IsCancellationRequested && IsChannelFailure(ex))
            {
                warn?.Invoke($"更新通道 {url.Host} 失败：{ex.Message}");
                lastFailure = ex;
            }
        }
        throw lastFailure ?? new InvalidDataException("没有可用的 GitHub 更新通道。");
    }

    private static bool IsChannelFailure(Exception ex) => ex is HttpRequestException or TimeoutException or IOException
        or InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException;

    private async Task<HttpResponseMessage> SendAsync(Uri url, string operation, CancellationToken token)
    {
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

    private async Task<T> ReadResponseAsync<T>(Uri url, string operation, Func<HttpResponseMessage, Uri, Task<T>> read,
        CancellationToken token, Func<Uri, T?>? fromRedirect = null) where T : class
    {
        var allowProxies = UpdaterConstants.IsProxy(url);
        for (var redirects = 0; ; redirects++)
        {
            if (!UpdaterConstants.IsTrustedUri(url, allowProxies))
                throw new InvalidOperationException($"更新地址不受信任：{url.Authority}");
            if (redirects > 0 && fromRedirect?.Invoke(url) is { } result) return result;
            using var response = await SendAsync(url, operation, token);
            if (response.IsSuccessStatusCode) return await read(response, url);
            if ((int)response.StatusCode is < 300 or >= 400) response.EnsureSuccessStatusCode();
            if (redirects >= MaxRedirects || response.Headers.Location is null)
                throw new HttpRequestException("更新地址重定向次数过多或缺少目标地址。");
            url = new Uri(url, response.Headers.Location);
        }
    }

    private async Task CopyResponseAsync(HttpResponseMessage response, Uri url, Stream destination, long limit,
        string operation, CancellationToken token)
    {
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
            throw new TimeoutException($"{operation}超时（{url.Authority}，已收到 {total} 字节，连续 {timeout.TotalSeconds:g} 秒未收到数据）。", ex);
        }
    }

    public void Dispose() => httpClient.Dispose();
}
