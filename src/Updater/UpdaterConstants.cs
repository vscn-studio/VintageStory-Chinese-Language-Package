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
    public const string ConfigFileName = "vscnlangpackupdater.json";
    public const string UserAgent = "vscnlangpackupdater/0.1.0";
}
