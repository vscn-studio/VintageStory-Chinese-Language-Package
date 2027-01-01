using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Common;
using Vintagestory.ModDb;

namespace VscnLanguagePackUpdater;

internal sealed class ClientUpdates(ICoreClientAPI api) : IDisposable
{
    private readonly CancellationTokenSource stopping = new();
    private readonly ILogger logger = api.Logger;
    private readonly IClientEventAPI events = api.Event;
    private DirectoryInfo? translations;
    private bool checking;
    private bool manualRequested;

    internal void Start(HashSet<string> automatic)
    {
        api.ChatCommands.Create("vscnupdate")
            .WithDescription("检查并更新本机的中文社区汉化包和更新器，刷新简体中文译文。")
            .HandleWith(_ =>
            {
                if (checking) return TextCommandResult.Success("[VSCN] 正在检查更新，请稍候再试。");
                var config = UpdaterConfig.Load(api);
                if (config is null) return TextCommandResult.Error("[VSCN] 无法读取更新配置，请查看客户端日志。");
                manualRequested = true;
                // The command always reports its result, independently of automatic notification settings.
                config.NotifyWhenUpToDate = true;
                config.NotifyOnFailure = true;
                Check(config, ServerUpdates.Targets, manual: true);
                return TextCommandResult.Success("[VSCN] 正在检查汉化包和更新器的最新正式版…");
            });

        if (api.IsSinglePlayer && StartupPackages.ShowSinglePlayerResults(api)) return;
        if (UpdaterConfig.Load(api) is not { Enabled: true } config) return;
        var token = stopping.Token;
        api.Event.RegisterCallback(_ =>
        {
            if (token.IsCancellationRequested || manualRequested) return;
            var targets = ServerUpdates.Targets.Where(target => automatic.Contains(target.Id)).ToArray();
            Check(config, targets, manual: false);
        }, config.CheckDelayMilliseconds, permittedWhilePaused: true);
    }

    private void Check(UpdaterConfig config, ManagedMod[] targets, bool manual)
    {
        var token = stopping.Token;
        var roots = api.ModLoader.Mods.Select(mod => Path.GetDirectoryName(mod.SourcePath))
            .OfType<string>().Append(GamePaths.BinariesMods).Append(GamePaths.DataPathMods).Distinct(InstalledPackage.Paths).ToArray();
        var disabled = new HashSet<string>(api.Settings.Strings.Get("disabledMods") ?? [], StringComparer.OrdinalIgnoreCase);
        if (ModDbUtil.ModBlockList is { } blocked) disabled.UnionWith(blocked.Keys);
        var hasTranslations = api.ObjectCache.GetValueOrDefault(StartupPackages.ClientOriginKey) is IAssetOrigin origin
            && api.Assets.Origins.Contains(origin);
        var loaded = targets.ToDictionary(target => target, target =>
        {
            var mod = api.ModLoader.GetMod(target.Id);
            PackageVersion.TryParse(mod?.Info?.Version, out var version);
            return (mod?.SourcePath, version);
        });

        checking = true;
        _ = Task.Run(async () =>
        {
            try
            {
                using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(config.HttpTimeoutSeconds), config, warn: Warn);
                var releases = await client.GetLatestReleasesAsync(targets, token);
                foreach (var missing in targets.Except(releases.Select(release => release.Mod)))
                    Failure($"发布中缺少可用的{missing.Name}附件。");
                await Task.WhenAll(releases.Select(release => InstallAsync(client, release)));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { Failure("检查更新失败：" + ex.Message); }
            finally { OnMainThread(() => checking = false); }
        }, token);

        async Task InstallAsync(GitHubReleaseClient client, GitHubRelease release)
        {
            var target = release.Mod;
            var (path, version) = loaded[target];
            try
            {
                InstalledPackage? language = null;
                var status = await PackageUpdate.ApplyAsync(client, release, config, roots, path, version, Warn, token,
                    disabledMods: disabled, onAvailable: target == ManagedMod.LanguagePack ? pack => language = pack : null);
                if (language is { LoadedFileTime: null } &&
                    (manual || !hasTranslations || version is null || language.Version.CompareTo(version) > 0))
                {
                    Refresh(language, version, token);
                    return;
                }
                if (status is null) return;
                logger.Notification("[VSCN] {0}", status);
                OnMainThread(() => api.ShowChatMessage("[VSCN] " + status));
            }
            catch (Exception ex) when (!token.IsCancellationRequested) { Failure($"{target.Name}更新失败：{ex.Message}"); }
        }

        void Failure(string message)
        {
            Warn(message);
            if (config.NotifyOnFailure) OnMainThread(() => api.ShowChatMessage("[VSCN] " + message));
        }
    }

    private void Warn(string message) => logger.Warning("[VSCN] {0}", message);

    private void OnMainThread(Action action)
    {
        if (stopping.IsCancellationRequested) return;
        events.EnqueueMainThreadTask(() =>
        {
            if (!stopping.IsCancellationRequested && !api.IsShuttingDown) action();
        }, "vscn-update");
    }

    private void Refresh(InstalledPackage package, PackageVersion? loadedVersion, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DirectoryInfo? extracted = null;
        FolderOrigin origin;
        try
        {
            if (!Directory.Exists(package.Path)) extracted = StartupPackages.ExtractAssets(package.Path);
            origin = new FolderOrigin(extracted?.FullName ?? package.Path);
            if (!origin.GetAssets(AssetCategory.lang, false).Any(asset => asset.Name == "zh-cn.json"))
                throw new InvalidDataException("汉化包缺少简体中文语言文件。");
        }
        catch (Exception ex)
        {
            CleanUp(extracted);
            OnMainThread(() => RefreshFailed(ex));
            return;
        }

        // Until the main thread takes ownership, leaving the world must discard the extracted files.
        var cleanup = token.Register(() => CleanUp(extracted));
        OnMainThread(() =>
        {
            if (!cleanup.Unregister()) return;
            try { ReloadLanguage(origin, Path.GetFileName(package.Path)); }
            catch (Exception ex)
            {
                CleanUp(extracted);
                RefreshFailed(ex);
                return;
            }
            CleanUp(translations);
            translations = extracted;
            var message = $"已刷新中文社区汉化包 {package.Version} 的译文。";
            if (loadedVersion is null || loadedVersion.CompareTo(package.Version) < 0)
                message += "重启游戏后加载新版代码。";
            logger.Notification("[VSCN] {0}", message);
            api.ShowChatMessage("[VSCN] " + message);
        });

        void RefreshFailed(Exception ex)
        {
            var message = $"汉化包 {package.Version} 已在本机，刷新译文失败，请重启游戏：{ex.Message}";
            Warn(message);
            api.ShowChatMessage("[VSCN] " + message);
        }
    }

    private void ReloadLanguage(IAssetOrigin origin, string fileName)
    {
        var loader = (ModLoader)api.ModLoader;
        var archives = loader.GetContentArchives();
        var origins = api.Assets.Origins;
        var previous = api.ObjectCache.GetValueOrDefault(StartupPackages.ClientOriginKey) as IAssetOrigin;
        if (previous is null && loader.GetMod(ManagedMod.LanguagePack.Id) is { } mod)
            archives.TryGetValue(mod.FileName, out previous);
        var archiveName = archives.FirstOrDefault(pair => pair.Value == previous).Key ?? fileName;
        if (archives.TryGetValue(archiveName, out var existing) && existing != previous)
            throw new InvalidOperationException($"资源名 {archiveName} 已被其他模组占用。");
        var index = previous is null ? -1 : origins.IndexOf(previous);
        if (index < 0)
        {
            var themes = loader.GetThemeArchives();
            var firstTheme = origins.FindIndex(item => themes.Values.Contains(item));
            origins.Insert(firstTheme < 0 ? origins.Count : firstTheme, origin);
        }
        else origins[index] = origin;
        try
        {
            // The game's loader rebuilds exact, wildcard and regex entries in origin order.
            Lang.LoadLanguage(api.Logger, api.Assets, "zh-cn");
            // A later external asset reload rebuilds Origins from the loader's archives.
            archives[archiveName] = origin;
            api.ObjectCache[StartupPackages.ClientOriginKey] = origin;
        }
        catch
        {
            if (index < 0) origins.Remove(origin);
            else origins[index] = previous!;
            throw;
        }
    }

    private void CleanUp(DirectoryInfo? directory)
    {
        try { directory?.Delete(recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"无法清理临时语言目录 {directory}：{ex.Message}");
        }
    }

    public void Dispose()
    {
        stopping.Cancel();
        stopping.Dispose();
        CleanUp(translations);
    }
}
