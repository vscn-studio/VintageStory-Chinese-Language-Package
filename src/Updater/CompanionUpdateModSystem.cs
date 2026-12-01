using System.Text.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePackUpdater;

public abstract class CompanionUpdateModSystem : ModSystem
{
    private readonly ManagedMod target;
    private CancellationTokenSource? stopping;

    private protected CompanionUpdateModSystem(ManagedMod target) => this.target = target;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        UpdaterConfig config;
        try { config = api.LoadModConfig<UpdaterConfig>(UpdaterConstants.ConfigFileName) ?? new(); }
        catch { config = new(); }
        config.Normalize();
        api.StoreModConfig(config, UpdaterConstants.ConfigFileName);
        if (!config.Enabled) return;

        stopping = new CancellationTokenSource();
        var token = stopping.Token;
        api.Event.RegisterCallback(elapsed =>
        {
            if (token.IsCancellationRequested) return;
            var loaded = api.ModLoader.GetMod(target.Id);
            var roots = api.ModLoader.Mods.Select(mod => Path.GetDirectoryName(mod.SourcePath))
                .OfType<string>().Append(GamePaths.BinariesMods).Append(GamePaths.DataPathMods).Distinct(InstalledPackage.Paths).ToArray();
            var loadedSource = loaded?.SourcePath;
            PackageVersion.TryParse(loaded?.Info?.Version, out var loadedVersion);
            _ = Task.Run(async () =>
            {
                void Log(string message) => api.Logger.Warning("[VSCN] {0}", message);
                try
                {
                    using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(config.HttpTimeoutSeconds), config, warn: Log);
                    var release = await client.GetLatestReleaseAsync(target, token);
                    var status = await UpdatePackageAsync(client, release, config, roots, loadedSource, loadedVersion, Log, token);
                    if (status is not null)
                    {
                        api.Logger.Notification("[VSCN] {0}", status);
                        Notify(status);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    var message = $"{target.Name}更新检查失败：{ex.Message}";
                    api.Logger.Warning("[VSCN] {0}{1}{2}", message, Environment.NewLine, ex);
                    if (config.NotifyOnFailure) Notify(message);
                }

                void Notify(string message)
                {
                    if (token.IsCancellationRequested || api.IsShuttingDown) return;
                    api.Event.EnqueueMainThreadTask(() =>
                    {
                        if (!token.IsCancellationRequested && !api.IsShuttingDown) api.ShowChatMessage("[VSCN] " + message);
                    }, "vscn-update-" + target.Id);
                }
            }, token);
        }, config.CheckDelayMilliseconds, permittedWhilePaused: true);
    }

    internal static async Task<string?> UpdatePackageAsync(GitHubReleaseClient client, GitHubRelease release, UpdaterConfig config,
        IEnumerable<string> searchPaths, string? loadedPath, PackageVersion? loadedVersion, Action<string> warn, CancellationToken token)
    {
        var target = release.Mod;
        var loadedDirectory = string.IsNullOrEmpty(loadedPath) ? null : Path.GetDirectoryName(loadedPath);
        var packages = InstalledPackage.Find(target, loadedDirectory is null ? searchPaths : searchPaths.Append(loadedDirectory));
        if (InstalledPackage.FromLoadedFile(loadedPath, loadedVersion) is { } loose) packages.Add(loose);
        var candidates = packages.OrderByDescending(item => item.Version)
            .ThenByDescending(item => InstalledPackage.Paths.Equals(item.Path, loadedPath));
        foreach (var current in candidates.TakeWhile(item => item.Version.CompareTo(release.Version) >= 0))
        {
            if (current.LoadedFileTime is null && !Directory.Exists(current.Path))
            {
                try { PackageInstaller.ValidatePackageZip(current.Path, target, current.Version); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    warn($"本地模组校验失败 {current.Path}：{ex.Message}");
                    continue;
                }
            }
            if (config.DeleteOldPackages) InstalledPackage.RemoveOlder(target, packages, current, warn);
            if (loadedVersion is null || loadedVersion.CompareTo(current.Version) < 0)
                return $"已找到{target.Name} {current.Version}，请重启游戏生效。";
            return config.NotifyWhenUpToDate ? $"{target.Name}已是最新版本 {current.Version}。" : null;
        }
        if (loadedVersion is not null && loadedVersion.CompareTo(release.Version) > 0)
            return config.NotifyWhenUpToDate ? $"{target.Name}已是最新版本 {loadedVersion}。" : null;

        var directory = loadedDirectory ?? Path.GetDirectoryName(candidates.FirstOrDefault()?.Path) ?? GamePaths.DataPathMods;
        Directory.CreateDirectory(directory);
        var destination = PackageInstaller.ResolvePackagePath(directory, target.FileName(config, release.Version));
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            await client.DownloadPackageAsync(release, temporary, token);
            token.ThrowIfCancellationRequested();
            PackageInstaller.Install(temporary, destination, target, release.Version);
        }
        finally { File.Delete(temporary); }
        if (config.DeleteOldPackages)
            InstalledPackage.RemoveOlder(target, packages, new InstalledPackage(destination, release.Version), warn);
        return $"{target.Name} {release.Version} 已安装，请重启游戏生效。";
    }

    public override void Dispose()
    {
        stopping?.Cancel();
        stopping?.Dispose();
        base.Dispose();
    }
}
