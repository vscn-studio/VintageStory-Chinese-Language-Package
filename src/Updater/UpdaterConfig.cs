namespace VscnLanguagePackUpdater;

public sealed class UpdaterConfig
{
    public bool Enabled { get; set; } = true;

    public int CheckDelayMilliseconds { get; set; } = 3000;

    public int HttpTimeoutSeconds { get; set; } = 30;

    public bool NotifyWhenUpToDate { get; set; }

    public bool NotifyOnFailure { get; set; } = true;

    public bool DeleteOldPackages { get; set; } = true;

    public string[] GithubUrlTemplates { get; set; } = [.. UpdaterConstants.GithubUrlTemplates];

    public string AssetFilePrefix { get; set; } = UpdaterConstants.LanguagePackAssetPrefix;

    public string AssetFileSuffix { get; set; } = UpdaterConstants.LanguagePackAssetSuffix;

    public void Normalize()
    {
        CheckDelayMilliseconds = Math.Max(0, CheckDelayMilliseconds);
        HttpTimeoutSeconds = Math.Max(5, HttpTimeoutSeconds);
        var templates = (GithubUrlTemplates ?? []).Select(template => template?.Trim())
            .OfType<string>().Where(template => template.Length > 0)
            .Except(["https://gh.llkk.cc/{url}", "https://ghfast.top/{url}", "https://gh-proxy.com/{url}"],
                StringComparer.OrdinalIgnoreCase).ToArray();
        if (templates.Length == 0 || (templates.Length == 2 &&
            templates.Contains("https://ghproxy.net/{url}", StringComparer.OrdinalIgnoreCase) && templates.Contains("{url}")))
            GithubUrlTemplates = [.. UpdaterConstants.GithubUrlTemplates];
        else
            GithubUrlTemplates = templates.Append("{url}").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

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

    internal IEnumerable<Uri> CreateGithubUrls(params Uri[] sources)
    {
        var seen = new HashSet<Uri>();
        foreach (var template in GithubUrlTemplates)
        {
            foreach (var source in sources)
            {
                var original = source.AbsoluteUri;
                var hasPlaceholder = template.Contains("{url}", StringComparison.OrdinalIgnoreCase) ||
                    template.Contains("{escapedUrl}", StringComparison.OrdinalIgnoreCase);
                var url = hasPlaceholder
                    ? template.Replace("{url}", original, StringComparison.OrdinalIgnoreCase)
                        .Replace("{escapedUrl}", Uri.EscapeDataString(original), StringComparison.OrdinalIgnoreCase)
                    : template + original;
                if (Uri.TryCreate(url, UriKind.Absolute, out var candidate) &&
                    (candidate == source || UpdaterConstants.IsProxy(candidate)) &&
                    UpdaterConstants.IsTrustedUri(candidate, allowProxies: true) && seen.Add(candidate))
                    yield return candidate;
            }
        }
    }
}
