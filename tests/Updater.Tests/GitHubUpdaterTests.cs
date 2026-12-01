using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Vintagestory.API.Config;
using VscnLanguagePackUpdater;
using Xunit;

namespace Updater.Tests;

public sealed class GitHubUpdaterTests
{
    private const string Releases = "https://github.com/vscn-studio/VintageStory-Chinese-Language-Package/releases";
    private const string Assets = Releases + "/download/v26.11.10/";
    private const string Metadata = $$"""
        {"tag_name":"v26.11.10","assets":[
          {"name":"vscnlangpackupdater-26.11.10.zip","label":"中文社区汉化包更新器-26.11.10.zip",
           "browser_download_url":"{{Assets}}vscnlangpackupdater-26.11.10.zip"},
          {"name":"vscnlangpack-26.11.10.zip","label":"中文社区汉化包-26.11.10.zip",
           "browser_download_url":"{{Assets}}vscnlangpack-26.11.10.zip"}
        ]}
        """;

    private static GitHubRelease ReleaseFor(ManagedMod target)
    {
        using var json = JsonDocument.Parse(Metadata);
        return GitHubRelease.FromApi(json.RootElement, target);
    }

    [Theory]
    [InlineData(false, "vscnlangpack-26.11.10.zip")]
    [InlineData(true, "vscnlangpackupdater-26.11.10.zip")]
    public async Task QueriesLatestReleaseAndSelectsCompanionAsset(bool installUpdater, string assetName)
    {
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(uri =>
        {
            Assert.Equal("https://api.github.com/repos/vscn-studio/VintageStory-Chinese-Language-Package/releases/latest", uri.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Metadata) };
        }));
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        var release = await client.GetLatestReleaseAsync(target, default);
        Assert.Equal("26.11.10", release.Version.ToString());
        Assert.Equal(Assets + assetName, release.DownloadUri.AbsoluteUri);
    }

    [Theory]
    [InlineData(false, "VintageStory-Chinese-Language-Package-26.11.10.zip", null)]
    [InlineData(false, "26.11.10.zip", "中文社区汉化包-26.11.10.zip")]
    [InlineData(true, "26.11.10.zip", "中文社区汉化包自动更新器-26.11.10.zip")]
    public void UsesActualDownloadNameForHistoricalAssets(bool installUpdater, string name, string? label)
    {
        var metadata = JsonSerializer.SerializeToElement(new { tag_name = "v26.11.10", assets = new[] {
            new { name, label, browser_download_url = Assets + name } } });
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        Assert.Equal(Assets + name, GitHubRelease.FromApi(metadata, target).DownloadUri.AbsoluteUri);
    }

    [Theory]
    [InlineData("v26.11.10", "vscnlangpackupdater-26.11.10.zip", Assets)]
    [InlineData("v26.11.10", "vscnlangpack-26.11.9.zip", Assets)]
    [InlineData("v26.11.10", "vscnlangpack-26.11.10.zip", "https://github.com/another/repo/releases/download/v26.11.10/")]
    [InlineData("v26.11.10", "vscnlangpack-26.11.10.zip", Releases + "/download/v26.11.9/")]
    [InlineData("unknown", "vscnlangpack-26.11.10.zip", Assets)]
    public void RejectsMismatchedAssetsAndInvalidTags(string tag, string name, string urlPrefix)
    {
        var metadata = JsonSerializer.SerializeToElement(new { tag_name = tag, assets = new[] {
            new { name, browser_download_url = urlPrefix + name } } });
        Assert.Throws<InvalidDataException>(() => GitHubRelease.FromApi(metadata, ManagedMod.LanguagePack));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, false, "vscnlangpack-26.11.10.zip")]
    [InlineData(HttpStatusCode.TooManyRequests, true, "vscnlangpackupdater-26.11.10.zip")]
    public async Task RateLimitFallsBackToTaggedGitHubDownload(HttpStatusCode status, bool installUpdater, string name)
    {
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(uri =>
        {
            if (uri.Host == "api.github.com") return new HttpResponseMessage(status);
            Assert.Equal(Releases + "/latest", uri.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(Releases + "/tag/v26.11.10") } };
        }));
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        var release = await client.GetLatestReleaseAsync(target, default);
        Assert.Equal(Assets + name, release.DownloadUri.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com/storage.zip", true)]
    [InlineData("https://example.org/storage.zip", false)]
    [InlineData("http://release-assets.githubusercontent.com/storage.zip", false)]
    public async Task FollowsOnlyTrustedAssetRedirects(string location, bool trusted)
    {
        using var mods = new ModsDirectory();
        var release = ReleaseFor(ManagedMod.LanguagePack);
        var bytes = MakePack("26.11.10");
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(uri =>
        {
            if (uri == release.DownloadUri)
                return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(location) } };
            Assert.True(trusted);
            Assert.Equal(location, uri.AbsoluteUri);
            return Bytes(bytes);
        }));
        var path = Path.Combine(GamePaths.DataPathMods, "test.download");
        if (trusted)
        {
            await client.DownloadPackageAsync(release, path, default);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        else await Assert.ThrowsAsync<InvalidOperationException>(() => client.DownloadPackageAsync(release, path, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdatesRenamedPackagesInTheirRealDirectoryAndKeepsOtherIds(bool installUpdater)
    {
        using var mods = new ModsDirectory();
        var config = new UpdaterConfig { AssetFilePrefix = "VintageStory-Chinese-Language-Package-" };
        config.Normalize();
        Assert.Equal("中文社区汉化包-", config.AssetFilePrefix);
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        var other = installUpdater ? ManagedMod.LanguagePack : ManagedMod.Updater;
        var custom = Directory.CreateDirectory(Path.Combine(GamePaths.DataPath, "custom")).FullName;
        var previous = Path.Combine(custom, "任意名称.zip");
        File.WriteAllBytes(previous, MakePack("1.0.0", target));
        var unrelated = Path.Combine(custom, target.Name + "-0.0.1.zip");
        File.WriteAllBytes(unrelated, MakePack("0.0.1", other));
        var release = ReleaseFor(target);
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => Bytes(MakePack("26.11.10", target))));
        await CompanionUpdateModSystem.UpdatePackageAsync(client, release, config, [GamePaths.DataPathMods],
            previous, InstalledPackage.TryRead(previous, target)!.Version, Assert.Fail, default);
        Assert.False(File.Exists(previous));
        Assert.True(File.Exists(unrelated));
        Assert.Equal("26.11.10", InstalledPackage.TryRead(Path.Combine(custom, target.Name + "-26.11.10.zip"), target)?.Version.ToString());
    }

    [Theory]
    [InlineData(false, "中文社区汉化包-26.11.10.zip")]
    [InlineData(true, "中文社区汉化包更新器-26.11.10.zip")]
    public async Task InstallsMissingCompanionInDefaultMods(bool installUpdater, string fileName)
    {
        using var mods = new ModsDirectory();
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        var release = ReleaseFor(target);
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => Bytes(MakePack("26.11.10", target))));
        await CompanionUpdateModSystem.UpdatePackageAsync(client, release, new(), [GamePaths.DataPathMods], null, null, Assert.Fail, default);
        var installed = Assert.Single(InstalledPackage.Find(target, [GamePaths.DataPathMods]));
        Assert.Equal(fileName, Path.GetFileName(installed.Path));
        Assert.Equal("26.11.10", installed.Version.ToString());
    }

    private static HttpResponseMessage Bytes(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDownloadOrFilenameCollisionPreservesTheOldPackage(bool collision)
    {
        using var mods = new ModsDirectory();
        var target = ManagedMod.LanguagePack;
        var release = ReleaseFor(target);
        var oldFile = Path.Combine(GamePaths.DataPathMods, "my-pack.zip");
        var oldBytes = MakePack("1.0.0");
        File.WriteAllBytes(oldFile, oldBytes);
        var otherFile = Path.Combine(GamePaths.DataPathMods, target.Name + "-26.11.10.zip");
        if (collision) File.WriteAllBytes(otherFile, MakePack("1.2.3", ManagedMod.Updater));
        var payload = collision ? MakePack("26.11.10") : MakePack("26.11.10", ManagedMod.Updater);
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => Bytes(payload)));
        var error = await Record.ExceptionAsync(() => CompanionUpdateModSystem.UpdatePackageAsync(client, release, new(),
            [GamePaths.DataPathMods], oldFile, InstalledPackage.TryRead(oldFile, target)!.Version, Assert.Fail, default));
        Assert.NotNull(error);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldFile));
        if (collision) Assert.NotNull(InstalledPackage.TryRead(otherFile, ManagedMod.Updater));
        Assert.Empty(Directory.EnumerateFiles(GamePaths.DataPathMods, "*.download"));
    }

    [Fact]
    public async Task KeepsPendingNewerVersionAndRemovesLoadedOlderZipWithoutDownloading()
    {
        using var mods = new ModsDirectory();
        var target = ManagedMod.LanguagePack;
        var old = Path.Combine(GamePaths.DataPathMods, "old.zip");
        var pending = Path.Combine(GamePaths.DataPathMods, "renamed.zip");
        File.WriteAllBytes(old, MakePack("1.0.0"));
        File.WriteAllBytes(pending, MakePack("26.11.11"));
        var release = ReleaseFor(target);
        using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => throw new Exception("Unexpected download")));
        var status = await CompanionUpdateModSystem.UpdatePackageAsync(client, release, new(), [GamePaths.DataPathMods],
            old, InstalledPackage.TryRead(old, target)!.Version, Assert.Fail, default);
        Assert.Contains("26.11.11", status);
        Assert.True(File.Exists(pending));
        Assert.False(File.Exists(old));
    }

    private static byte[] MakePack(string version, ManagedMod? target = null)
    {
        target ??= ManagedMod.LanguagePack;
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("modicon.png");
            using (var executable = zip.CreateEntry(target.AssemblyName + ".dll").Open()) executable.WriteByte(1);
            using var info = zip.CreateEntry("modinfo.json").Open();
            JsonSerializer.Serialize(info, new { type = "code", modid = target.Id, version });
        }
        return stream.ToArray();
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request.RequestUri!));
    }

    private sealed class ModsDirectory : IDisposable
    {
        private readonly string original = GamePaths.DataPath;
        private readonly DirectoryInfo temporary = Directory.CreateTempSubdirectory("vscn-updater-tests-");

        public ModsDirectory()
        {
            GamePaths.DataPath = temporary.FullName;
            Directory.CreateDirectory(GamePaths.DataPathMods);
        }

        public void Dispose()
        {
            GamePaths.DataPath = original;
            temporary.Delete(recursive: true);
        }
    }
}
