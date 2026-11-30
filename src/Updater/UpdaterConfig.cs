using System.Text.RegularExpressions;

namespace VscnLanguagePackUpdater;

public sealed class UpdaterConfig
{
    public bool Enabled { get; set; } = true;

    public int CheckDelayMilliseconds { get; set; } = 3000;

    public int HttpTimeoutSeconds { get; set; } = 30;

    public bool NotifyWhenUpToDate { get; set; }

    public bool NotifyOnFailure { get; set; } = true;

    public bool DeleteOldPackages { get; set; } = true;

    public string DownloadCdnHost { get; set; } = string.Empty;

    public string AssetFilePrefix { get; set; } = UpdaterConstants.LanguagePackAssetPrefix;

    public string AssetFileSuffix { get; set; } = UpdaterConstants.LanguagePackAssetSuffix;

    public void Normalize()
    {
        CheckDelayMilliseconds = Math.Max(0, CheckDelayMilliseconds);
        HttpTimeoutSeconds = Math.Max(5, HttpTimeoutSeconds);
        DownloadCdnHost = DownloadCdnHost?.Trim() ?? string.Empty;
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

    internal Uri? GetDownloadCdnOrigin()
    {
        if (string.IsNullOrWhiteSpace(DownloadCdnHost)) return null;
        var url = DownloadCdnHost.Contains("://", StringComparison.Ordinal)
            ? DownloadCdnHost : "https://" + DownloadCdnHost;
        return Uri.TryCreate(url, UriKind.Absolute, out var origin) &&
            origin.Scheme == Uri.UriSchemeHttps && origin.IsWellFormedOriginalString() &&
            origin.IdnHost.Length <= 253 &&
            Regex.IsMatch(origin.IdnHost, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)*\z") &&
            origin.UserInfo.Length == 0 && origin.AbsolutePath == "/" &&
            origin.Query.Length == 0 && origin.Fragment.Length == 0 && origin.Port > 0
            ? origin : null;
    }
}
