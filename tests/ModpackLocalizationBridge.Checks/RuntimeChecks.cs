using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Common;
using VscnLanguagePack;

internal static class RuntimeChecks
{
    private const string Vessel = "bricklayers:block-storagevesselcolored-raw-fire";
    private const string Water = "game:worldconfig-category-realisticwater";

    public static void Run()
    {
        var survival = Assembly.Load("VSSurvivalMod");
        string version = (string)typeof(GameVersion).GetField("ShortGameVersion")!.GetRawConstantValue()!;
        // Skip creation of the game's mod compiler, which expects the full client installation beside the executable.
        var loader = (ModLoader)RuntimeHelpers.GetUninitializedObject(typeof(ModLoader));
        var mods = new Dictionary<string, ModContainer>();
        AccessTools.Field(typeof(ModLoader), "loadedMods").SetValue(loader, mods);
        AddMod("game", version);
        AddMod("vscnlangpack", "27.1.9");
        AddMod("bricklayers", "3.3.4");
        AddMod("realisticwater", "0.4.0");
        AddMod("vsdirector", "1.0.4-pre.10");
        var cache = new Dictionary<string, object>();
        var assets = (AssetManager)RuntimeHelpers.GetUninitializedObject(typeof(AssetManager));
        assets.Origins = [];
        var api = Stub.For<ICoreClientAPI>((name, _) => name switch
        {
            "get_ModLoader" => loader,
            "get_ObjectCache" => cache,
            "get_IsSinglePlayer" => false,
            "get_Assets" => assets,
            "get_Event" or "get_Logger" => null,
            _ => throw new Exception(name)
        });
        var service = new TranslationService("zh-cn", null!, assets);
        Lang.AvailableLanguages["zh-cn"] = service;
        var root = Directory.CreateTempSubdirectory();
        var system = new ModpackLocalization();
        try
        {
            var folder = root.CreateSubdirectory("assets/game/lang");
            var path = Path.Combine(root.FullName, "assets");
            CheckOrigins(api, loader, assets, root);
            assets.Origins.Clear();
            File.WriteAllText(Path.Combine(folder.FullName, "zh-cn.json"),
                """{"worldconfig-category-realisticwater":"Realistic Water","worldattribute-RWEnableRivulets":"自定义"}""");
            service.PreLoad(path);
            system.StartPre(api);
            Check(service.GetUnformatted(Water) == "真实水体", "Initial override");
            Check(service.GetUnformatted("worldattribute-RWEnableRivulets") == "自定义", "Existing translations");

            // A failed load must release the gate for the next worker.
            try { service.PreLoad(Path.Combine(path, "missing")); }
            catch (DirectoryNotFoundException) { }
            var reloads = Task.Run(() => Parallel.For(0, 500, i =>
            {
                if (i % 2 == 0) Lang.LoadLanguage(null!, assets, "zh-cn");
                else service.PreLoad(path);
            }));
            Check(reloads.Wait(TimeSpan.FromSeconds(20)), "Concurrent reload timeout");
            Check(service.GetUnformatted(Vessel) == "未烧制的储物缸（耐火黏土）", "Concurrent reload");
            if (version == "1.22.8") CheckHandbook(survival);
            Check(service.HasTranslation("mechanical-speed-rps", false) == (version == "1.22.8"), "Runtime version selection");
            service.PreLoad(path, lazyLoad: true);
            service.Invalidate();
            Check(service.GetUnformatted(Water) == "真实水体", "Lazy reload");
            File.WriteAllText(Path.Combine(folder.FullName, "worldconfig-zh-cn.json"),
                """{"worldattribute-RWFlowSearchDistance-unit":"{0} blocks"}""");
            service.PreLoadModWorldConfig(root.FullName, "realisticwater");
            Check(service.Get("worldattribute-RWFlowSearchDistance-unit", 5) == "5 格", "World config");
            var english = new TranslationService("en", null!, assets);
            english.Load();
            Check(!english.HasTranslation(Vessel, false), "Other locales");
        }
        finally
        {
            system.Dispose();
            root.Delete(recursive: true);
        }
        Check(!service.HasTranslation(Vessel, false) && service.GetUnformatted(Water) == "Realistic Water", "Unload");
        Check(service.Get("worldattribute-RWFlowSearchDistance-unit", 5) == "5 blocks", "Restore merged keys");
        Console.WriteLine($"PASS: {version} runtime checks, 500 overlapping reloads and unload.");

        void AddMod(string id, string modVersion)
        {
            var mod = (ModContainer)RuntimeHelpers.GetUninitializedObject(typeof(ModContainer));
            mod.Status = ModStatus.Enabled;
            typeof(Mod).GetProperty("FileName")!.SetValue(mod, id + ".zip");
            typeof(Mod).GetProperty("Info")!.SetValue(mod, new ModInfo { ModID = id, Version = modVersion });
            mods[id] = mod;
        }
    }

    private static void CheckOrigins(ICoreClientAPI api, ModLoader loader, AssetManager assets, DirectoryInfo root)
    {
        var archives = new Vintagestory.API.Datastructures.OrderedDictionary<string, IAssetOrigin>();
        var themes = new Vintagestory.API.Datastructures.OrderedDictionary<string, IAssetOrigin>();
        AccessTools.Field(typeof(ModLoader), "contentAssetOrigins").SetValue(loader, archives);
        AccessTools.Field(typeof(ModLoader), "themeAssetOrigins").SetValue(loader, themes);
        var theme = new FolderOrigin(root.CreateSubdirectory("theme").FullName);
        themes.Add("theme.zip", theme);
        archives.Add("vscnlangpack.zip", Origin("pack", "原味烟熏红肉"));
        archives.Add("butchering.zip", Origin("mod", "烟熏平原红肉"));
        var installer = new InstallUpdaterModSystem();
        installer.StartPre(api);
        assets.Origins.AddRange(archives.Select(entry => entry.Value));
        Lang.LoadLanguage(null!, assets, "zh-cn");
        Lang.ChangeLanguage("zh-cn");
        Check(Lang.Get("butchering:item-smoked-none-redmeat") == "原味烟熏红肉", "Pack after built-in translations");

        // Simulate joining with only the updater and installing the pack after the world loaded.
        archives.Remove("vscnlangpack.zip");
        api.ObjectCache.Clear();
        assets.Origins = [archives["butchering.zip"], theme];
        var updates = typeof(InstallUpdaterModSystem).Assembly.GetType("VscnLanguagePackUpdater.ClientUpdates", true)!;
        using var instance = (IDisposable)Activator.CreateInstance(updates, api)!;
        var reload = AccessTools.DeclaredMethod(updates, "ReloadLanguage");
        var installed = Origin("installed", "原味烟熏红肉");
        reload.Invoke(instance, [installed, "installed.zip"]);
        Check(Lang.Get("butchering:item-smoked-none-redmeat") == "原味烟熏红肉", "First install");
        var refreshed = Origin("refreshed", "更新后的译文");
        reload.Invoke(instance, [refreshed, "new.zip"]);
        Check(assets.Origins.SequenceEqual([archives["butchering.zip"], refreshed, theme]), "Origin priority and replacement");
        assets.Origins = [.. archives.ValuesOrdered, .. themes.ValuesOrdered];
        Lang.LoadLanguage(null!, assets, "zh-cn");
        Check(Lang.Get("butchering:item-smoked-none-redmeat") == "更新后的译文", "Persistence after external reload");
        installer.Dispose();
        Console.WriteLine("PASS: language priority, first install, refresh and external asset reload.");

        FolderOrigin Origin(string name, string value)
        {
            var directory = root.CreateSubdirectory(name);
            var lang = directory.CreateSubdirectory("assets/butchering/lang");
            File.WriteAllText(Path.Combine(lang.FullName, "zh-cn.json"), $$"""{"item-smoked-none-redmeat":"{{value}}"}""");
            return new FolderOrigin(directory.FullName);
        }
    }

    private static void CheckHandbook(Assembly survival)
    {
        var type = survival.GetType("Vintagestory.GameContent.GuiDialogHandbook", true)!;
        var dialog = RuntimeHelpers.GetUninitializedObject(type);
        var field = AccessTools.Field(type, "browseHistory");
        var stack = Activator.CreateInstance(field.FieldType)!;
        field.SetValue(dialog, stack);
        var page = Activator.CreateInstance(field.FieldType.GenericTypeArguments.Single())!;
        field.FieldType.GetMethod("Push")!.Invoke(stack, [page]);

        RuntimeEnv.GUIScale = 1;
        var callback = AccessTools.DeclaredMethod(type, "OnNewScrollbarvalueDetailPage").CreateDelegate<Action<float>>(dialog);
        var bar = new GuiElementScrollbar(null!, callback, ElementBounds.FixedSize(20, 300));
        var text = new GuiElementRichtext(null!, [], ElementBounds.FixedSize(300, 900));
        var composer = (GuiComposer)AccessTools.Constructor(typeof(GuiComposer), [typeof(ICoreClientAPI), typeof(ElementBounds), typeof(string)])
            .Invoke([null, ElementBounds.FixedSize(360, 300), "handbook-detail"]);
        composer.AddInteractiveElement(text, "richtext").AddInteractiveElement(bar, "scrollbar");
        AccessTools.Field(type, "detailViewGui").SetValue(dialog, composer);
        bar.Bounds.CalcWorldBounds();
        AccessTools.Field(typeof(GuiElementScrollbar), "totalHeight").SetValue(bar, 900f);
        var wheel = new MouseWheelEventArgs();
        AccessTools.Field(typeof(MouseWheelEventArgs), "deltaPrecise").SetValue(wheel, -1f);
        bar.OnMouseWheel(null!, wheel);
        var position = (float)page.GetType().GetField("PosY")!.GetValue(page)!;
        Check(position > 0 && position == bar.CurrentYPosition, "Active page scroll position");
        AccessTools.DeclaredMethod(type, "OnButtonOverview").Invoke(dialog, null);
        wheel.SetHandled(false);
        bar.OnMouseWheel(null!, wheel);
        Check(text.Bounds.fixedY == 3f - position, "Stale detail scroll after returning to overview");
        Console.WriteLine("PASS: handbook scroll, overview, and wheel event before the next render.");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
    }

    public class Stub : DispatchProxy
    {
        private System.Func<string, object?[], object?> invoke = null!;
        public static T For<T>(System.Func<string, object?[], object?> handler) where T : class
        {
            T proxy = Create<T, Stub>();
            ((Stub)(object)proxy).invoke = handler;
            return proxy;
        }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => invoke(targetMethod!.Name, args!);
    }
}
