using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using HarmonyLib;
using HansJack.ModpackLocalization;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

// Run against the installed versions' actual DLLs, without starting a game world.
string game = Path.GetFullPath(args[0]);
string root = Path.GetFullPath(args[1]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    foreach (var directory in new[] { game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods") })
    {
        string file = Path.Combine(directory, name.Name + ".dll");
        if (File.Exists(file)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(file);
    }
    return null;
};
if (args is [_, _, "--runtime"])
{
    RuntimeChecks.Run();
    return;
}
if (args is [_, _, "--vintagefireworks", var fireworks])
{
    var file = Path.Combine(root, "projects/assets/vintagefireworks/0.26.3/vintagefireworks/lang/zh-cn.json");
    var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
    SetChinese(entries.ToDictionary(p => p.Key.Contains(':') ? p.Key : "vintagefireworks:" + p.Key, p => p.Value));
    VintageFireworksChecks.Run(AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(fireworks)));
    return;
}
if (args is [_, _, "--astraterra", var astronomy])
{
    var file = Path.Combine(root, "projects/assets/astraterra/0.16.1/astraterra/lang/zh-cn.json");
    var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
    SetChinese(entries.ToDictionary(p => p.Key.Contains(':') ? p.Key : "astraterra:" + p.Key, p => p.Value));
    AstraTerraChecks.Run(AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(astronomy)));
    return;
}
if (args is [_, _, "--modularbeds", var beds, var arl])
{
    AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(arl));
    var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(beds));
    var translations = ModularBedsChecks.Translations(root);
    SetChinese(translations);
    ModularBedsChecks.Run(assembly, translations.Keys);
    return;
}
Run();

static void SetChinese(Dictionary<string, string> zh)
{
    var service = new TranslationService("zh-cn", null!);
    // Load the domain-qualified keys through the public API on both 1.22 and 1.23.
    var assets = Directory.CreateTempSubdirectory();
    try
    {
        var lang = assets.CreateSubdirectory("game/lang");
        File.WriteAllText(Path.Combine(lang.FullName, "zh-cn.json"), JsonSerializer.Serialize(zh));
        service.PreLoad(assets.FullName);
    }
    finally
    {
        assets.Delete(recursive: true);
    }
    Lang.AvailableLanguages["zh-cn"] = service;
    Lang.ChangeLanguage("zh-cn");
}

void Run()
{
    var catalog = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "src/ModpackLocalizationBridge/catalog.json")))!;
    var zh = new Dictionary<string, string>();
    foreach (var mid in new[] { "crawlanddive", "progressivebleeding" })
    {
        var project = Path.Combine(root, "projects", "assets", mid);
        var files = Directory.GetDirectories(project)
            .Select(version => Path.Combine(version, mid, "lang", "zh-cn.json"))
            .Where(File.Exists).ToArray();
        if (files.Length != 1) throw new InvalidOperationException($"Expected one translation version for {mid}; found {files.Length}.");
        foreach (var row in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(files[0]))!) zh[mid + ":" + row.Key] = row.Value;
    }
    SetChinese(zh);
    foreach (var (source, key) in catalog) Check(LocalizationBridge.Translate(source) == zh[key], "Catalog lookup: " + source);
    Check(LocalizationBridge.Translate("progressivebleeding:active") == "progressivebleeding:active", "Internal attribute unchanged");
    Check(LocalizationBridge.Translate("spear") == "spear", "Internal weapon identifier unchanged");
    Check(LocalizationBridge.Translate("spear buildup multiplier (0–5)") == "长矛蓄积倍率（0–5）", "Combined display label");
    string preview = "64" + LocalizationBridge.Translate(" max HP | ") + "3" + LocalizationBridge.Translate(" stacks | ") + "10" + LocalizationBridge.Translate(" seconds\n") + LocalizationBridge.Translate("First pulse (") + "1" + LocalizationBridge.Translate("s): ") + "0.64" + LocalizationBridge.Translate(" HP (") + "1" + LocalizationBridge.Translate("%)\n");
    Check(preview == "64 点最大生命值 | 3 层 | 10 秒\n首次结算（1 秒）：0.64 点生命值（1%）\n", "Dynamic numeric preview");
    var patcher = new Harmony("hansjack-localization-check");
    int methods = 0;
    foreach (var path in args.Skip(2))
    {
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
        int count = LocalizationBridge.ApplyPatches(patcher, assembly);
        Check(count > 0, "Applied patches to " + assembly.GetName().Name);
        methods += count;
        Console.WriteLine($"{assembly.GetName().Name}: {count} patched methods");
        if (assembly.GetName().Name == "CrawlandDive")
        {
            var guard = assembly.GetType("CrawlAndDive.EnvironmentGuard")!.GetMethod("IsBlockedByActivity")!;
            var entity = new EntityAgent();
            foreach (var (activity, code, warning) in new[]
            {
                (EnumEntityActivity.Fly, "flying", "飞行时无法匍匐。"),
                (EnumEntityActivity.Glide, "gliding", "滑翔时无法匍匐。"),
                (EnumEntityActivity.Swim, "swimming", "游泳时无法匍匐。"),
                (EnumEntityActivity.FloorSitting, "floorsit", "坐下时无法匍匐。"),
                (EnumEntityActivity.Mounted, "mounted", "骑乘时无法匍匐。"),
                (EnumEntityActivity.SneakMode, "sneaking", "潜行时无法匍匐。"),
                (EnumEntityActivity.None, "liquid", "在水中无法匍匐。")
            })
            {
                entity.CurrentControls = activity;
                entity.FeetInLiquid = code == "liquid";
                object?[] parameters = [null, entity, null, null];
                Check((bool)guard.Invoke(null, parameters)!, "Blocked activity: " + code);
                Check((string)parameters[2]! == "cad_crawl_" + code, "Unchanged error code: " + code);
                Check((string)parameters[3]! == warning, "Translated warning: " + code);
            }
        }
        if (assembly.GetName().Name != "ProgressiveBleeding") continue;
        var configType = assembly.GetType("ProgressiveBleeding.BleedingConfig")!;
        var config = Activator.CreateInstance(configType)!;
        configType.GetMethod("Validate")!.Invoke(config, null);
        var weapons = (Dictionary<string, float>)configType.GetProperty("WeaponBuildupMultipliers")!.GetValue(config)!;
        Check(weapons.ContainsKey("spear") && !weapons.ContainsKey("长矛"), "Configuration keys remain intact");
        var messageType = assembly.GetType("ProgressiveBleeding.ConfigMessage")!;
        var message = Activator.CreateInstance(messageType)!;
        messageType.GetProperty("Status")!.SetValue(message, "Saved. Reopen the world or restart the server to apply changes.");
        Check((string)messageType.GetProperty("Status")!.GetValue(message)! == "已保存。重新进入世界或重启服务器后生效。", "Actual patched network status getter");
        var number = assembly.GetType("ProgressiveBleeding.BleedingConfigDialog")!.GetMethod("Number", BindingFlags.NonPublic | BindingFlags.Static)!;
        try { number.Invoke(null, ["not-a-number"]); throw new Exception("Expected validation failure"); }
        catch (TargetInvocationException ex) { Check(ex.InnerException!.Message == "请输入有限数值；小数分隔符可使用点或逗号。", "Actual patched validation text"); }
    }
    Lang.ChangeLanguage("en");
    Check(LocalizationBridge.Translate("Crawl / Dive") == "Crawl / Dive", "English locale fallback");
    patcher.UnpatchAll(patcher.Id);
    Console.WriteLine($"PASS: {catalog.Count} catalog entries; {methods} methods; dynamic preview, network status, validation and internal identifiers.");
}

static void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
}
