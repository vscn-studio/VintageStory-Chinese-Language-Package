using System.Text.Json;

namespace VscnLanguagePackUpdater;

internal sealed record GitHubRelease(ManagedMod Mod, PackageVersion Version, Uri DownloadUri, string? Sha256 = null)
{
    public static GitHubRelease FromApi(JsonElement root, ManagedMod target)
    {
        if (root.ValueKind != JsonValueKind.Object || ReadString(root, "tag_name") is not { } tag ||
            !PackageVersion.TryParse(tag, out var version) ||
            !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GitHub 未返回有效的发布版本或附件列表。");

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object) continue;
            var name = ReadString(asset, "name");
            if (name is null || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOfAny(['/', '\\']) >= 0 ||
                !(target.MatchesReleaseAsset(name, version) || target.MatchesReleaseAsset(ReadString(asset, "label"), version)))
                continue;

            if (Uri.TryCreate(ReadString(asset, "browser_download_url"), UriKind.Absolute, out var url) &&
                url == AssetUri(tag, name))
                return new GitHubRelease(target, version, url, ReadSha256(asset));
        }

        throw new InvalidDataException($"GitHub 发布 {tag} 中缺少{target.Name}的 ZIP 附件。");
    }

    public static GitHubRelease? TryFromTagPage(Uri page, ManagedMod target)
    {
        const string prefix = UpdaterConstants.ReleasesUrl + "/tag/";
        if (UpdaterConstants.IsProxy(page))
        {
            var nested = Uri.UnescapeDataString(page.AbsolutePath.TrimStart('/'));
            if (!Uri.TryCreate(nested, UriKind.Absolute, out var original)) return null;
            page = original;
        }
        if (!page.AbsoluteUri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var tag = page.AbsoluteUri[prefix.Length..];
        if (!PackageVersion.TryParse(tag, out var version))
            throw new InvalidDataException($"GitHub 发布标签无效：{tag}");

        return new GitHubRelease(target, version, AssetUri(tag, target.ReleaseFileName(version)));
    }

    private static Uri AssetUri(string tag, string name) =>
        new($"{UpdaterConstants.ReleasesUrl}/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(name)}");

    private static string? ReadSha256(JsonElement asset)
    {
        var digest = ReadString(asset, "digest");
        if (digest is null) return null;
        if (digest.Length == 71 && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) &&
            digest[7..].All(Uri.IsHexDigit)) return digest[7..];
        throw new InvalidDataException("发布附件的 SHA-256 摘要无效。");
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
