using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace HansJack.ModpackLocalization;

/// <summary>Localizes reviewed UI strings in two assemblies without replacing their files.</summary>
public sealed class LocalizationBridge : ModSystem
{
    private const string StandaloneId = "hansjackmodpacklocalization";
    private readonly List<Harmony> patches = new();
    private static readonly Dictionary<string, string> Catalog = LoadCatalog();
    private static readonly MethodInfo TranslateMethod = typeof(LocalizationBridge).GetMethod(nameof(Translate))!;

    public override double ExecuteOrder() => -10000;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        // Older modpacks may already supply this bridge as a separate client mod.
        if (Mod.Info.ModID != StandaloneId && api.ModLoader.IsModEnabled(StandaloneId)) return;
        Localize(api, "crawlanddive", "0.2.5", "CrawlAndDive.ModSystem");
        Localize(api, "progressivebleeding", "1.7.1", "ProgressiveBleeding.ConfigGuiSystem");
    }

    private void Localize(ICoreAPI api, string modId, string version, string systemName)
    {
        if (api.ModLoader.GetMod(modId)?.Info?.Version != version) return;
        var system = api.ModLoader.GetModSystem(systemName);
        if (system == null) return;

        var patcher = new Harmony($"{Mod.Info.ModID}.{modId}");
        try
        {
            var count = ApplyPatches(patcher, system.GetType().Assembly);
            patches.Add(patcher);
            api.Logger.Notification("[VSCN] Localized {0} method(s) in {1}.", count, modId);
        }
        catch (Exception ex)
        {
            patcher.UnpatchAll(patcher.Id);
            api.Logger.Warning("[VSCN] {0} localization unavailable: {1}", modId, ex);
        }
    }

    public static int ApplyPatches(Harmony patcher, Assembly assembly)
    {
        int count = 0;
        foreach (var type in assembly.GetTypes())
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
            {
                if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
                var instructions = PatchProcessor.GetOriginalInstructions(method);
                bool hasLiteral = instructions.Any(i => i.opcode == OpCodes.Ldstr && i.operand is string text && Catalog.ContainsKey(text));
                bool weaponLabels = type.FullName == "ProgressiveBleeding.BleedingConfigDialog" && method.Name == "Build";
                bool networkStatus = type.FullName == "ProgressiveBleeding.ConfigMessage" && method.Name == "get_Status";
                if (!hasLiteral && !weaponLabels && !networkStatus) continue;
                patcher.Patch(method, transpiler: new HarmonyMethod(typeof(LocalizationBridge), nameof(Transpile)));
                count++;
            }
        }
        return count;
    }

    public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        bool weaponLabels = __originalMethod.DeclaringType?.FullName == "ProgressiveBleeding.BleedingConfigDialog" && __originalMethod.Name == "Build";
        bool networkStatus = __originalMethod.DeclaringType?.FullName == "ProgressiveBleeding.ConfigMessage" && __originalMethod.Name == "get_Status";
        foreach (var instruction in instructions)
        {
            // Translate network responses before they reach either the dialog or chat.
            if (networkStatus && instruction.opcode == OpCodes.Ret)
            {
                var translate = new CodeInstruction(OpCodes.Call, TranslateMethod);
                translate.labels.AddRange(instruction.labels);
                translate.blocks.AddRange(instruction.blocks);
                instruction.labels.Clear();
                instruction.blocks.Clear();
                yield return translate;
            }
            yield return instruction;
            bool literal = instruction.opcode == OpCodes.Ldstr && instruction.operand is string text && Catalog.ContainsKey(text);
            bool combined = weaponLabels && instruction.operand is MethodInfo method && method.DeclaringType == typeof(string) && method.Name == nameof(string.Concat) && method.ReturnType == typeof(string);
            if (literal || combined) yield return new CodeInstruction(OpCodes.Call, TranslateMethod);
        }
    }

    public static string Translate(string text)
    {
        if (Lang.CurrentLocale != "zh-cn" || text == null || !Catalog.TryGetValue(text, out var key)) return text!;
        return Lang.HasTranslation(key, false, false) ? Lang.GetUnformatted(key) : text;
    }

    private static Dictionary<string, string> LoadCatalog()
    {
        var assembly = typeof(LocalizationBridge).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n => n.EndsWith("catalog.json")))!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    public override void Dispose()
    {
        foreach (var patcher in patches) patcher.UnpatchAll(patcher.Id);
        patches.Clear();
    }
}
