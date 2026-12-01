namespace VscnLanguagePackUpdater;

internal static class UpdaterConstants
{
    public const string LanguagePackAssetPrefix = "中文社区汉化包-";
    public const string LegacyLanguagePackAssetPrefix = "VintageStory-Chinese-Language-Package-";
    public const string LanguagePackAssetSuffix = ".zip";
    private const string Repository = "vscn-studio/VintageStory-Chinese-Language-Package";
    public const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    public static readonly Uri LatestReleaseApi = new("https://api.github.com/repos/" + Repository + "/releases/latest");
    public static readonly Uri LatestReleasePage = new(ReleasesUrl + "/latest");
    public static readonly Uri StudioLatestRelease = new("https://vscn.studio/VintageStory-Chinese-Language-Package/releases/latest");
    public static readonly string[] GitHubProxyHosts =
    [
        "ghproxy.net", "gh-proxy.org", "v4.gh-proxy.org", "v6.gh-proxy.org",
        "axisnow.gh-proxy.org", "v6.gh-proxy.com", "hk.gh-proxy.com",
        "cdn.gh-proxy.com", "edgeone.gh-proxy.com"
    ];
    public static readonly string[] GithubUrlTemplates = [.. GitHubProxyHosts.Select(host => $"https://{host}/{{url}}"), "{url}"];

    public static bool IsProxy(Uri uri) => GitHubProxyHosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase);

    public static bool IsTrustedUri(Uri uri, bool allowProxies) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.IdnHost is "api.github.com" or "github.com" or "release-assets.githubusercontent.com"
            or "objects.githubusercontent.com" or "github-releases.githubusercontent.com" ||
         uri == StudioLatestRelease || (allowProxies && IsProxy(uri)));

    public const string ConfigFileName = "vscnlangpackupdater.json";
    public const string UserAgent = "vscnlangpackupdater/0.1.0";
}
