namespace VscnLanguagePackUpdater;

internal sealed record ManagedMod(string Id, string Name, string AssemblyName)
{
    public static readonly ManagedMod LanguagePack = new("vscnlangpack", "中文社区汉化包", "vscnlangpackbootstrap");
    public static readonly ManagedMod Updater = new("vscnlangpackupdater", "中文社区汉化包更新器", "vscnlangpackupdater");

    public string ReleaseFileName(PackageVersion version) => $"{Id}-{version}.zip";

    public bool MatchesReleaseAsset(string? name, PackageVersion version)
    {
        var legacyPrefix = this == LanguagePack ? UpdaterConstants.LegacyLanguagePackAssetPrefix : "中文社区汉化包自动更新器-";
        return string.Equals(name, ReleaseFileName(version), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, $"{Name}-{version}.zip", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, $"{legacyPrefix}{version}.zip", StringComparison.OrdinalIgnoreCase);
    }

    public string FileName(UpdaterConfig config, PackageVersion version) => this == LanguagePack
        ? config.AssetFilePrefix + version + config.AssetFileSuffix
        : $"{Name}-{version}.zip";
}
