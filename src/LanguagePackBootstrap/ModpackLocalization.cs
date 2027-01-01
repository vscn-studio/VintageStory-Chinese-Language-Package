using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

/// <summary>Version-specific supplements for missing language keys and UI text outside lang files.</summary>
public sealed partial class ModpackLocalization : ModSystem
{
    private sealed record Replacement(string Original, string Translation);

    private sealed class Translations
    {
        public required string Version { get; init; }
        public Dictionary<string, string> Keys { get; init; } = [];
        public Dictionary<string, Replacement> Overrides { get; init; } = [];
        public Dictionary<string, string> Settings { get; init; } = [];
        public Dictionary<string, string[]> Methods { get; init; } = [];
        public Dictionary<string, string> Text { get; init; } = [];
        public Dictionary<string, string> Display { get; init; } = [];
    }

    private static readonly Dictionary<string, Translations> Catalog = ReadCatalog();
    private static volatile Dictionary<string, Translations> Active = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object LoadGate = new();
    private static readonly Dictionary<string, string> TargetMods = Catalog
        .SelectMany(mod => mod.Value.Methods.Keys.Select(type => (type, mod.Key)))
        .ToDictionary(pair => pair.type, pair => pair.Key);
    private Harmony? harmony;

    private static Dictionary<string, Translations> ReadCatalog()
    {
        using var stream = typeof(ModpackLocalization).Assembly.GetManifestResourceStream("modpack.runtime.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Translations>>(stream)!;
    }

    public override double ExecuteOrder() => -10000;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        // GameVersion.ShortGameVersion is a compile-time constant, including in the release
        // build made against 1.22.3. Use the loaded game's version just like the other mods.
        var active = new Dictionary<string, Translations>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, entry) in Catalog)
        {
            if (api.ModLoader.GetMod(id)?.Info?.Version == entry.Version) active[id] = entry;
        }
        if (active.Count == 0) return;
        Active = active;

        harmony = new Harmony("vscnlangpack.modpack");
        if (active.GetValueOrDefault("game")?.Version == "1.22.8")
        {
            TryInstall("handbook detail scroll", () =>
            {
                var handbook = AccessTools.TypeByName("Vintagestory.GameContent.GuiDialogHandbook");
                if (handbook == null) return;
                harmony.Patch(AccessTools.DeclaredMethod(handbook, "OnNewScrollbarvalueDetailPage", [typeof(float)]),
                    prefix: new HarmonyMethod(typeof(ModpackLocalization), nameof(HasHandbookHistory)));
            });
        }
        if (active.Values.Any(entry => entry.Keys.Count + entry.Overrides.Count > 0))
        {
            foreach (string name in new[] { "Load", "PreLoad", "PreLoadModWorldConfig" })
            {
                TryInstall(name, () => harmony.Patch(AccessTools.DeclaredMethod(typeof(TranslationService), name),
                    prefix: new HarmonyMethod(typeof(ModpackLocalization), nameof(BeforeLoad)),
                    postfix: new HarmonyMethod(typeof(ModpackLocalization), nameof(AfterLoad)),
                    finalizer: new HarmonyMethod(typeof(ModpackLocalization), nameof(EndLoad))));
            }
            if (Lang.AvailableLanguages.TryGetValue("zh-cn", out var service) && service is TranslationService chinese)
            {
                TryInstall("zh-cn", () =>
                {
                    lock (LoadGate) ApplyKeys(chinese);
                });
            }
        }
        if (active.ContainsKey("commercially") || active.ContainsKey("yangtransport"))
        {
            TryInstall("chat", () => harmony.Patch(
                AccessTools.Method("Vintagestory.Client.NoObf.HudDialogChat:OnNewServerToClientChatLine"),
                prefix: new HarmonyMethod(typeof(ModpackLocalization), nameof(TranslateNotice))));
        }
        foreach (var (id, entry) in active)
        {
            if (entry.Methods.Count == 0 && id != "integratedmodmanager") continue;
            if (api.ModLoader.GetMod(id) is not { } mod) continue;
            var assemblies = mod.Systems.Select(system => system.GetType().Assembly).Distinct().ToArray();
            Type FindType(string name) => assemblies.Select(a => a.GetType(name)).FirstOrDefault(t => t != null)
                ?? throw new TypeLoadException(name);

            if (id == "integratedmodmanager" && active.Values.Any(mod => mod.Settings.Count > 0))
                TryInstall(id, () => PatchSettings(harmony, FindType("IntegratedModManager.Config.ImmLocalization")));
            foreach (var (typeName, methods) in entry.Methods)
            {
                foreach (string method in methods)
                    TryInstall($"{typeName}.{method}", () => PatchText(harmony, FindType(typeName), method));
            }
        }

        void TryInstall(string target, Action install)
        {
            try { install(); }
            catch (Exception ex) { api.Logger.Warning("[VSCN] Could not localize {0}: {1}", target, ex.Message); }
        }
    }

    public override void Dispose()
    {
        if (harmony == null) return;
        lock (LoadGate)
        {
            Active = new(StringComparer.OrdinalIgnoreCase);
            RestoreKeys();
        }
        harmony.UnpatchAll(harmony.Id);
        harmony = null;
    }

    // Going back clears the stack immediately. Until the next render the old detail
    // composer can still receive wheel events and would call Peek() on the empty stack.
    private static bool HasHandbookHistory(System.Collections.ICollection ___browseHistory) =>
        ___browseHistory.Count > 0;

    // These server-side calls send the literal missing key to the client's chat window.
    private static void TranslateNotice(int groupId, ref string message, EnumChatType chattype)
    {
        if (groupId != 0 || Lang.CurrentLocale != "zh-cn") return;
        if ((chattype == EnumChatType.Notification && message == "yangtransport:conductorlocust-ui-stub" && Active.ContainsKey("yangtransport")) ||
            (chattype == EnumChatType.OwnMessage && message == "viconomy:doesnt-own" && Active.ContainsKey("commercially")))
            message = Lang.GetUnformatted(message);
    }

    // IMM passes a resolver to its page formatter. Restrict changes to client-side labels and
    // descriptions on the selected mod's page. Option codes and config values bypass the resolver.
    private static void PatchSettings(Harmony patcher, Type type)
    {
        var formatter = AccessTools.GetDeclaredMethods(type).Single(m => m.Name == "LocalizePage" && m.GetParameters().Length == 3);
        patcher.Patch(formatter, prefix: new HarmonyMethod(typeof(ModpackLocalization), nameof(LocalizeSettings)));
    }

    private static void LocalizeSettings(object page, ref System.Func<string?, string> resolve)
    {
        if (Lang.CurrentLocale != "zh-cn" || resolve.Method.Name != "Resolve") return;
        if (AccessTools.Field(page.GetType(), "ModId")?.GetValue(page) is not string id ||
            !Active.TryGetValue(id, out var mod) || mod.Settings.Count == 0) return;
        var original = resolve;
        resolve = source =>
        {
            string label = original(source);
            return mod.Settings.GetValueOrDefault(label.Trim(), label);
        };
    }

    // In 1.22 a service has a single exact-key cache. In 1.23 the game routes each key to a
    // bucket. Use the game's own routing and leave wildcard and regular expression caches alone.
    private static readonly FieldInfo? Buckets = AccessTools.DeclaredField(typeof(TranslationService), "buckets");
    private static readonly MethodInfo? SelectBucket = AccessTools.DeclaredMethod(typeof(TranslationService), "getBucketForKey");
    private static readonly FieldInfo Entries = AccessTools.DeclaredField(SelectBucket?.ReturnType ?? typeof(TranslationService), "entryCache");
    private sealed record Change(string Key, string? Previous, string Translation);
    private sealed record EditedCache(Dictionary<string, string> Entries, Dictionary<string, Change> Edits);
    private static readonly ConditionalWeakTable<object, EditedCache> Changes = new();

    // After Invalidate(), a lookup can start another load during the asset reload. Cover
    // the game's own cache replacement and world-config merge as well as our postfix.
    private static void BeforeLoad(TranslationService __instance, ref bool __state)
    {
        if (__instance.LanguageCode == "zh-cn") Monitor.Enter(LoadGate, ref __state);
    }

    private static void AfterLoad(TranslationService __instance, bool lazyLoad, bool __state)
    {
        if (__state && !lazyLoad) ApplyKeys(__instance);
    }

    private static void EndLoad(bool __state)
    {
        if (__state) Monitor.Exit(LoadGate);
    }

    private static IEnumerable<Change> ActiveChanges()
    {
        foreach (var mod in Active.Values)
        {
            foreach (var (key, value) in mod.Keys) yield return new Change(key, null, value);
            foreach (var (key, replacement) in mod.Overrides)
                yield return new Change(key, replacement.Original, replacement.Translation);
        }
    }

    private static void ApplyKeys(TranslationService service)
    {
        object? buckets = Buckets?.GetValue(service);
        if (Entries == null || (SelectBucket != null && buckets == null)) return;
        // Lookups don't take LoadGate. Publish each modified dictionary only once it is
        // complete, so readers of the previous snapshot can safely finish their lookups.
        object Owner(Change change) => SelectBucket?.Invoke(service, [buckets, change.Key]) ?? service;
        foreach (var group in ActiveChanges().GroupBy(Owner))
        {
            if (Entries.GetValue(group.Key) is not Dictionary<string, string> entries) continue;
            if (Changes.TryGetValue(group.Key, out var previous) && previous.Entries != entries)
            {
                Changes.Remove(group.Key);
                previous = null;
            }
            var edits = previous?.Edits ?? new Dictionary<string, Change>();
            Dictionary<string, string>? updated = null;
            foreach (var change in group)
            {
                if ((updated ?? entries).GetValueOrDefault(change.Key) != change.Previous) continue;
                updated ??= new(entries, entries.Comparer);
                updated[change.Key] = change.Translation;
                edits[change.Key] = change;
            }
            if (updated == null) continue;
            Entries.SetValue(group.Key, updated);
            Changes.AddOrUpdate(group.Key, new EditedCache(updated, edits));
        }
    }

    private static void RestoreKeys()
    {
        foreach (var (owner, cache) in Changes)
        {
            // A full reload can replace the cache with native translations of the same text.
            if (Entries.GetValue(owner) != cache.Entries) continue;
            var restored = new Dictionary<string, string>(cache.Entries, cache.Entries.Comparer);
            foreach (var (key, change) in cache.Edits)
            {
                if (restored.GetValueOrDefault(key) != change.Translation) continue;
                if (change.Previous == null) restored.Remove(key);
                else restored[key] = change.Previous;
            }
            Entries.SetValue(owner, restored);
        }
        Changes.Clear();
    }
}
