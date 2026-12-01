namespace VscnLanguagePackUpdater;

public sealed class UpdaterConfig
{
    public bool Enabled { get; set; } = true;

    public int CheckDelayMilliseconds { get; set; } = 3000;

    public int HttpTimeoutSeconds { get; set; } = 30;

    public bool NotifyWhenUpToDate { get; set; }

    public bool NotifyOnFailure { get; set; } = true;

    public bool DeleteOldPackages { get; set; } = true;

    public string AssetFilePrefix { get; set; } = UpdaterConstants.LanguagePackAssetPrefix;

    public string AssetFileSuffix { get; set; } = UpdaterConstants.LanguagePackAssetSuffix;

    public void Normalize()
    {
        CheckDelayMilliseconds = Math.Max(0, CheckDelayMilliseconds);
        HttpTimeoutSeconds = Math.Max(5, HttpTimeoutSeconds);
        if (string.IsNullOrWhiteSpace(AssetFilePrefix) ||
            string.Equals(AssetFilePrefix, UpdaterConstants.LegacyLanguagePackAssetPrefix, StringComparison.OrdinalIgnoreCase))
        {
            AssetFilePrefix = UpdaterConstants.LanguagePackAssetPrefix;
        }

        if (string.IsNullOrWhiteSpace(AssetFileSuffix))
        {
            AssetFileSuffix = UpdaterConstants.LanguagePackAssetSuffix;
        }
    }
}
