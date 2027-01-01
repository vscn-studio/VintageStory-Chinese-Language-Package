using System.Collections.Concurrent;
using System.Text.Json;
using Vintagestory.API.Config;

namespace VscnLanguagePackUpdater;

internal enum UpdateMode { Client, ServerStartup, BeforeAssets }

internal sealed record PendingPackage(string Temporary, string Destination, ManagedMod Target, PackageVersion Version,
    IReadOnlyList<InstalledPackage> Previous, bool DeleteOld) : IDisposable
{
    public void Install(Action<string> warn)
    {
        PackageInstaller.Install(Temporary, Destination, Target, Version);
        if (DeleteOld) InstalledPackage.RemoveOlder(Target, Previous, new InstalledPackage(Destination, Version), warn);
    }

    public void Dispose() => File.Delete(Temporary);
}

internal static class PackageUpdate
{
    internal static async Task<string?> ApplyAsync(GitHubReleaseClient client, GitHubRelease release, UpdaterConfig config,
        IReadOnlyCollection<string> searchPaths, string? loadedPath, PackageVersion? loadedVersion, Action<string> warn, CancellationToken token,
        UpdateMode mode = UpdateMode.Client, ISet<string>? disabledMods = null, ConcurrentQueue<PendingPackage>? stagedPackages = null,
        Action<InstalledPackage>? onAvailable = null)
    {
        var target = release.Mod;
        var server = mode != UpdateMode.Client;
        if (!server)
        {
            // VS adds ModsByServer/<host> only for this connection. A cached ZIP cannot
            // serve as the installed copy when the player joins another server or world.
            searchPaths = searchPaths.Where(path => !IsServerCache(path)).ToArray();
            if (loadedPath is not null && IsServerCache(loadedPath))
            {
                loadedPath = null;
                loadedVersion = null;
            }
        }
        var activation = mode switch
        {
            UpdateMode.ServerStartup => "本次启动将加载该版本。",
            UpdateMode.BeforeAssets => "新版代码将在下次启动时加载。",
            _ => "请重启游戏生效。"
        };
        var loadedDirectory = string.IsNullOrEmpty(loadedPath) ? null : Path.GetDirectoryName(loadedPath);
        var packages = InstalledPackage.Find(target, loadedDirectory is null ? searchPaths : searchPaths.Append(loadedDirectory));
        if (disabledMods is not null && (disabledMods.Contains(target.Id) ||
            disabledMods.Contains($"{target.Id}@{release.Version}") ||
            (packages.Count > 0 && disabledMods.Contains($"{target.Id}@{packages[0].Version}"))))
            return $"{target.Name}已在{(server ? "服务器" : "客户端")}配置中禁用，跳过更新。";
        if (InstalledPackage.FromLoadedFile(loadedPath, loadedVersion) is { } loose) packages.Add(loose);
        var candidates = packages.OrderByDescending(item => item.Version)
            .ThenByDescending(item => InstalledPackage.Paths.Equals(item.Path, loadedPath));
        foreach (var current in candidates.TakeWhile(item => item.Version.CompareTo(release.Version) >= 0))
        {
            if (server && current.ClientOnly) continue;
            if (current.LoadedFileTime is null && !Directory.Exists(current.Path))
            {
                try { PackageInstaller.ValidatePackageZip(current.Path, target, current.Version); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    warn($"本地模组校验失败 {current.Path}：{ex.Message}");
                    continue;
                }
            }
            token.ThrowIfCancellationRequested();
            if (config.DeleteOldPackages) InstalledPackage.RemoveOlder(target, packages, current, warn);
            onAvailable?.Invoke(current);
            if (mode != UpdateMode.ServerStartup && (loadedVersion is null || loadedVersion.CompareTo(current.Version) < 0))
                return $"已找到{target.Name} {current.Version}，{activation}";
            return config.NotifyWhenUpToDate ? $"{target.Name}已是最新版本 {current.Version}。" : null;
        }
        if (loadedVersion is not null && loadedVersion.CompareTo(release.Version) > 0)
            return config.NotifyWhenUpToDate ? $"{target.Name}已是最新版本 {loadedVersion}。" : null;

        var directory = loadedDirectory ?? Path.GetDirectoryName(candidates.FirstOrDefault()?.Path)
            ?? (server ? ServerModsDirectory(searchPaths) : GamePaths.DataPathMods);
        Directory.CreateDirectory(directory);
        var destination = PackageInstaller.ResolvePackagePath(directory, target.FileName(config, release.Version));
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".download";
        var pending = new PendingPackage(temporary, destination, target, release.Version, packages, config.DeleteOldPackages);
        var staged = false;
        try
        {
            await client.DownloadPackageAsync(release, temporary, token);
            if (server && InstalledPackage.ReadZip(temporary, target) is { ClientOnly: true })
                return $"{target.Name} {release.Version} 仅支持客户端，服务器已跳过该版本。";
            token.ThrowIfCancellationRequested();
            if (stagedPackages is not null)
            {
                stagedPackages.Enqueue(pending);
                staged = true;
                return null;
            }
            pending.Install(warn);
            onAvailable?.Invoke(new InstalledPackage(destination, release.Version));
        }
        finally
        {
            if (!staged) pending.Dispose();
        }
        return $"{target.Name} {release.Version} 已安装，{activation}";
    }

    private static bool IsServerCache(string path)
    {
        var relative = Path.GetRelativePath(GamePaths.DataPathServerMods, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string ServerModsDirectory(IEnumerable<string> searchPaths)
    {
        // A custom server ModPaths list may exclude the default data directory.
        var roots = searchPaths.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).ToArray();
        return roots.FirstOrDefault(path => InstalledPackage.Paths.Equals(path, GamePaths.DataPathMods))
            ?? roots.FirstOrDefault(path => !InstalledPackage.Paths.Equals(path, GamePaths.BinariesMods))
            ?? throw new InvalidOperationException("没有可供安装的服务器模组目录。");
    }
}
