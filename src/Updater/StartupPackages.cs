using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Server;

namespace VscnLanguagePackUpdater;

// StartPre runs after VS has loaded the assemblies, but before it indexes mod assets.
internal sealed class StartupPackages : IDisposable
{
    private const string SinglePlayerKey = "VSCN.SinglePlayerStartup";
    internal const string ClientOriginKey = "VSCN.LanguagePackOrigin";
    internal readonly Dictionary<string, (string Path, PackageVersion? Version)> Loaded = new();
    internal readonly ConcurrentQueue<PendingPackage> Packages = new();
    internal readonly ConcurrentQueue<string> Messages = new();
    internal bool NotifyOnFailure { get; set; } = true;
    private DirectoryInfo? assets;
    private Action<ICoreClientAPI>? finish;

    internal void Prepare(ICoreServerAPI api)
    {
        try
        {
            var loader = (ModLoader)api.ModLoader;
            foreach (var target in ServerUpdates.Targets)
            {
                if (loader.GetMod(target.Id) is not { } mod) continue;
                PackageVersion.TryParse(mod.Info?.Version, out var version);
                Loaded.Add(target.Id, (mod.SourcePath, version));
                if (api.Server.IsDedicated) ServerUpdates.SuppressLegacyChecks(api, mod);
            }
            var world = ((ServerConfig)api.Server.Config).WorldConfig;
            // VS 1.22 and 1.23 keep this field internal, including --withconfig overrides.
            var field = typeof(StartServerArgs).GetField("DisabledMods", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?? throw new MissingFieldException(nameof(StartServerArgs), "DisabledMods");
            var disabled = (IEnumerable<string>?)field.GetValue(world);
            ServerUpdates.Run(api, loader, disabled, this);
            if (api.Server.IsDedicated)
            {
                Install(api);
                return;
            }

            // Single player scans the same ZIPs again for the client. Keep the original DLLs in
            // place until that scan finishes, or .NET may reject a second assembly with the same name.
            foreach (var package in Packages)
            {
                api.Logger.Notification("[VSCN] {0} {1} 已下载并校验，等待单人客户端完成模组扫描。", package.Target.Name, package.Version);
                if (package.Target == ManagedMod.LanguagePack) LoadAssets(api, package, package.Temporary);
            }
        }
        catch (Exception ex)
        {
            api.Logger.Warning("[VSCN] 开服前更新失败，继续加载本地模组：{0}", ex.Message);
        }
        if (!api.Server.IsDedicated)
        {
            finish = Install;
            AppContext.SetData(SinglePlayerKey, finish);
        }
    }

    // Share the same callback contract with ZIPs that already handle single-player StartPre.
    internal static void MarkSinglePlayerChecked() => AppContext.SetData(SinglePlayerKey,
        (Action<ICoreClientAPI>)(api => api.ObjectCache[UpdaterConstants.ServerStartupSwitch] = new ConcurrentQueue<string>()));

    internal static void PrepareClient(ICoreClientAPI api)
    {
        // VS reads language files in origin order, with the last value winning. Move the
        // enabled pack behind the content mods, before VS appends the player's themes.
        if (!api.ObjectCache.ContainsKey(ClientOriginKey) && api.ModLoader is ModLoader loader &&
            loader.GetMod(ManagedMod.LanguagePack.Id) is { } pack)
        {
            var archives = loader.GetContentArchives();
            if (archives.TryGetValue(pack.FileName, out var origin))
            {
                archives.Remove(pack.FileName);
                archives.Add(pack.FileName, origin);
                api.ObjectCache[ClientOriginKey] = origin;
            }
        }

        if (!api.IsSinglePlayer) return;
        if (AppContext.GetData(SinglePlayerKey) is not Action<ICoreClientAPI> install) return;
        AppContext.SetData(SinglePlayerKey, null);
        foreach (var target in ServerUpdates.Targets)
        {
            if (api.ModLoader.GetMod(target.Id) is { } mod) ServerUpdates.SuppressLegacyChecks(api, mod);
        }
        install(api);
    }

    internal static bool ShowSinglePlayerResults(ICoreClientAPI api)
    {
        if (api.ObjectCache.GetValueOrDefault(UpdaterConstants.ServerStartupSwitch) is not ConcurrentQueue<string> messages)
            return false;
        while (messages.TryDequeue(out var message)) api.ShowChatMessage("[VSCN] " + message);
        return true;
    }

    private void Install(ICoreAPI api)
    {
        if (api is ICoreClientAPI) api.ObjectCache[UpdaterConstants.ServerStartupSwitch] = Messages;
        while (Packages.TryDequeue(out var package))
        {
            try
            {
                using (package)
                {
                    package.Install(message => api.Logger.Warning("[VSCN] {0}", message));
                    var message = $"{package.Target.Name} {package.Version} 已安装。";
                    api.Logger.Notification("[VSCN] {0}", message);
                    if (package.Target == ManagedMod.LanguagePack) LoadAssets(api, package, package.Destination);
                    Messages.Enqueue(message + (package.Target == ManagedMod.LanguagePack
                        ? "语言文件已生效，重启游戏后加载新版代码。" : "重启游戏后加载新版更新器。"));
                }
            }
            catch (Exception ex)
            {
                var message = $"无法应用{package.Target.Name} {package.Version}：{ex.Message}";
                api.Logger.Warning("[VSCN] {0}", message);
                if (NotifyOnFailure) Messages.Enqueue(message);
            }
        }
    }

    internal static DirectoryInfo ExtractAssets(string path)
    {
        var directory = Directory.CreateTempSubdirectory("vscn-lang-");
        try
        {
            ZipFile.ExtractToDirectory(path, directory.FullName);
            if (!Directory.Exists(Path.Combine(directory.FullName, "assets")))
                throw new InvalidDataException("汉化包缺少 assets 目录。");
            return directory;
        }
        catch
        {
            directory.Delete(recursive: true);
            throw;
        }
    }

    private void LoadAssets(ICoreAPI api, PendingPackage package, string path)
    {
        assets ??= ExtractAssets(path);
        var loader = (ModLoader)api.ModLoader;
        var origins = loader.GetContentArchives();
        var previous = loader.GetMod(package.Target.Id)?.FileName;
        var name = Path.GetFileName(package.Destination);
        var origin = new FolderOrigin(assets.FullName);
        // Keep the pack's position relative to other translations.
        if (previous is not null && previous != name && origins.ContainsKey(previous))
        {
            origins.InsertBefore(previous, name, origin);
            origins.Remove(previous);
        }
        else if (previous == name) origins[name] = origin;
        else origins.Add(name, origin);
        if (api is ICoreClientAPI) api.ObjectCache[ClientOriginKey] = origin;
        api.Logger.Notification("[VSCN] 本次启动已加载{0} {1} 的语言资源。", package.Target.Name, package.Version);
    }

    public void Dispose()
    {
        if (finish is not null && ReferenceEquals(AppContext.GetData(SinglePlayerKey), finish))
            AppContext.SetData(SinglePlayerKey, null);
        while (Packages.TryDequeue(out var package)) package.Dispose();
        assets?.Delete(recursive: true);
    }
}
