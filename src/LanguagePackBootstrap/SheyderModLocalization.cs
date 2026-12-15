using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

/// <summary>SheyderMod 2.1.1 builds its UI from English strings without language keys.</summary>
public sealed class SheyderModLocalization : ModSystem
{
    private Harmony? harmony;
    private static readonly Lazy<Dictionary<string, string>> Keys = new(LoadKeys);

    public override double ExecuteOrder() => -10000;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        if (api.ModLoader.GetMod("sheydermod")?.Info?.Version != "2.1.1") return;
        var system = api.ModLoader.GetModSystem("SheyderMod.SheyderModSystem");
        if (system == null) return;

        harmony = new Harmony("vscnlangpack.sheydermod");
        try
        {
            ApplyPatches(harmony, system.GetType().Assembly);
        }
        catch (Exception ex)
        {
            Dispose();
            api.Logger.Warning("[VSCN] SheyderMod localization unavailable: {0}", ex);
        }
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
    }

    private static Dictionary<string, string> LoadKeys()
    {
        using var stream = typeof(SheyderModLocalization).Assembly.GetManifestResourceStream("sheydermod.en.json")!;
        var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!
            .ToDictionary(pair => pair.Value, pair => "sheydermod:" + pair.Key);
        // The performance overlay capitalizes feature IDs, e.g. "Waterssr" for "Water SSR".
        foreach (var (label, key) in keys.ToArray())
        {
            if (!key.StartsWith("sheydermod:settings-", StringComparison.Ordinal) || key.EndsWith("-description", StringComparison.Ordinal)) continue;
            keys.TryAdd(label[0] + label[1..].Replace(" ", "").ToLowerInvariant(), key);
        }
        keys.TryAdd("World Fog", keys["WorldFog"]);
        keys.TryAdd("Lens Flare", keys["LensFlare"]);
        keys.TryAdd("Volumetric Fog", keys["VolumetricFog"]);
        return keys;
    }

    private static string Translate(string text)
    {
        if (Lang.CurrentLocale != "zh-cn" || text == null || !Keys.Value.TryGetValue(text, out var key)) return text!;
        return Lang.HasTranslation(key, false, false) ? Lang.GetUnformatted(key) : text;
    }

    internal static void ApplyPatches(Harmony patcher, Assembly assembly)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Static | BindingFlags.Instance;
        foreach (var type in assembly.GetTypes())
        {
            // Include the compiler-generated callbacks for commands, buttons and list rows.
            var owner = type;
            while (owner.DeclaringType != null) owner = owner.DeclaringType;
            foreach (var method in type.GetMethods(flags))
            {
                if (owner.Name == "DashboardPage" && method.Name == "TagOf")
                {
                    patcher.Patch(method, postfix: new HarmonyMethod(typeof(SheyderModLocalization), nameof(TranslateNews)));
                    continue;
                }
                if (!IsUiMethod(owner, method.Name) || method.IsAbstract || method.ContainsGenericParameters) continue;
                if (!PatchProcessor.GetOriginalInstructions(method).Any(i => Translator(i, method) != null)) continue;
                patcher.Patch(method, transpiler: new HarmonyMethod(typeof(SheyderModLocalization), nameof(Transpile)));
            }
        }
    }

    // "BlockLight" is both a tab label and a prefix used to select rendering features.
    // Never translate literals in feature selection, configuration or sorting code.
    private static bool IsUiMethod(Type owner, string name) => owner.Name switch
    {
        "SheyderModSystem" => name is "StartClientSide" or "SaveConfig" || name.StartsWith("<StartClientSide>", StringComparison.Ordinal),
        "GuiInterface" => name == "BuildPage",
        "SheyderMainMenu" => name == "Compose",
        "DashboardPage" => name.Contains("BuildPresets", StringComparison.Ordinal) || name.Contains("BuildNews", StringComparison.Ordinal),
        "StatusPage" => name == "BuildPage" || name.Contains("CopyButton", StringComparison.Ordinal) || name.Contains("Entries", StringComparison.Ordinal),
        "FeatureProfilerOverlay" => name == "BuildReport",
        _ => owner.BaseType?.FullName == "SheyderMod.Gui.GuiInterface" && name.StartsWith("Build", StringComparison.Ordinal)
    };

    private static string? Translator(CodeInstruction instruction, MethodBase method)
    {
        if (instruction.opcode == OpCodes.Ldstr && Keys.Value.ContainsKey((string)instruction.operand))
            return nameof(Translate);

        // Translate after reading a display value, before the UI measures or draws it.
        if (instruction.operand is MethodInfo call && call.ReturnType == typeof(string))
        {
            return (call.DeclaringType?.Name, call.Name) switch
            {
                ("GuiInterface", "get_EffectName") when method.Name == "Compose" => nameof(Translate),
                ("GuiInterface", "get_Description") or ("SettingsPreset", "get_Name" or "get_Description") => nameof(Translate),
                ("NewsEntry", "get_Summary") => nameof(Translate),
                ("String", "Trim") when method.Name == "BuildNews" => nameof(Translate),
                ("StatusEntry", "get_Detail") => nameof(TranslateDetail),
                ("FeatureProfilerOverlay", "Pretty") => nameof(Translate),
                _ => null
            };
        }
        // The tag parser must still see the original English tag, including its colon.
        if (method.Name.Contains("BuildNews", StringComparison.Ordinal) && instruction.opcode == OpCodes.Ldfld
            && instruction.operand is FieldInfo { Name: "Item1" } field && field.FieldType == typeof(string))
            return nameof(Translate);
        return null;
    }

    private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (Translator(instruction, __originalMethod) is { } name)
                yield return CodeInstruction.Call(typeof(SheyderModLocalization), name);
        }
    }

    // TagOf removes the category from each news item by reference.
    private static void TranslateNews(ref string __0) => __0 = Translate(__0);

    private static string TranslateDetail(string text)
    {
        const string prefix = "Replaced by ";
        const string off = "Off: ";
        const string deferred = "Deferred Lighting, and with it Dynamic Shadows, Sun Shadows, Cloud Shadows and Shadow Color";
        if (!text.StartsWith(prefix, StringComparison.Ordinal) || Translate(prefix) == prefix) return text;
        var split = text.LastIndexOf(". ", StringComparison.Ordinal);
        if (split < prefix.Length) return text;
        var detail = text[(split + 2)..];
        var message = Translate(detail);
        if (detail.StartsWith(off, StringComparison.Ordinal) && detail.EndsWith('.'))
        {
            var features = detail[off.Length..^1].Replace(deferred, Translate(deferred));
            message = Translate(off) + string.Join("、", features.Split(", ").Select(Translate)) + "。";
        }
        return Translate(prefix) + text[prefix.Length..split] + "。" + message;
    }
}
