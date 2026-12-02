using System.Text.RegularExpressions;

namespace Packer;

public sealed record ModContributor(string Name, string Url, string Role);

public sealed record ReleaseEntryMetadata(
    string ChineseName, string EnglishName, string ModId, string LatestVersion,
    string Homepage, ModContributor[] Contributors);

public static class ModMetadataProvider
{
    private static readonly Regex ProfileLink = new(@"^\[([^\[\]]+)\]\((https?://[^\s<>]+)\)$", RegexOptions.IgnoreCase);

    public static ReleaseEntryMetadata ResolveEntryMetadata(ReleaseMilestoneEntry entry) => new(
        entry.ProjectSlug, entry.ProjectSlug, entry.RealModId, entry.TargetModVersion,
        string.Empty, ReadContributors(entry.SourceDirectory));

    public static ModContributor[] ReadContributors(string sourceDirectory)
    {
        var path = Path.Combine(sourceDirectory, "README.txt");
        if (!File.Exists(path)) return [];
        var contributors = new Dictionary<string, ModContributor>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(path))
        {
            var link = ProfileLink.Match(line.Trim());
            if (link.Success && Uri.TryCreate(link.Groups[2].Value, UriKind.Absolute, out var profile) && profile.Host.Length > 0)
            {
                var name = link.Groups[1].Value.Trim();
                if (name.Length == 0) continue;
                if (contributors.TryGetValue(name, out var existing) && existing.Url.Length > 0) continue;
                contributors[name] = new ModContributor(existing?.Name ?? name, link.Groups[2].Value, "汉化");
            }
            else
            {
                // Previous packages used one line of names separated by an ideographic comma.
                foreach (var name in line.Split('、', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    contributors.TryAdd(name, new ModContributor(name, string.Empty, "汉化"));
            }
        }
        return contributors.Values.DistinctBy(c => c.Url.Length > 0 ? c.Url : c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
