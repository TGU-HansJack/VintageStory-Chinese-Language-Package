using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VscnLanguagePackUpdater;

internal sealed record ModDbRelease(ManagedMod Mod, PackageVersion Version, Uri MainFile, long FileId, string FileName)
{
    public static ModDbRelease SelectLatest(JsonElement root, ManagedMod target)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("statuscode", out var status) || status.ToString() != "200" ||
            !root.TryGetProperty("mod", out var mod) || mod.ValueKind != JsonValueKind.Object ||
            !mod.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"官方模组库未返回 {target.Id} 的发布列表。");
        }

        ModDbRelease? latest = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object ||
                !string.Equals(ReadString(release, "modidstr"), target.Id, StringComparison.OrdinalIgnoreCase) ||
                !PackageVersion.TryParse(ReadString(release, "modversion"), out var version) ||
                (latest is not null && version.CompareTo(latest.Version) <= 0) ||
                !Uri.TryCreate(ReadString(release, "mainfile"), UriKind.Absolute, out var file) || !IsOfficialUri(file))
            {
                continue;
            }

            var fileName = ReadString(release, "filename") ?? string.Empty;
            if (fileName.Length > 0 && !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            var fileId = release.TryGetProperty("fileid", out var id) &&
                long.TryParse(id.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
            latest = new ModDbRelease(target, version, file, fileId, fileName);
        }

        return latest ?? throw new InvalidDataException($"官方模组库没有可下载的 {target.Id} 版本。");
    }

    public Uri? GetCdnDownloadUri(Uri? cdnOrigin)
    {
        if (cdnOrigin is null) return null;
        if (MainFile.IdnHost == UpdaterConstants.ModDbHost &&
            Regex.IsMatch(MainFile.AbsolutePath, @"^/download/[1-9][0-9]*(?:/|$)"))
        {
            return new UriBuilder(MainFile) { Host = cdnOrigin.Host, Port = cdnOrigin.Port }.Uri;
        }

        if (FileId <= 0) return null;
        // The CDN proxies the ModDB download route, not the hashed storage path in mainfile.
        var path = "/download/" + FileId.ToString(CultureInfo.InvariantCulture);
        if (FileName.Length > 0) path += "/" + Uri.EscapeDataString(FileName);
        return new Uri(cdnOrigin, path);
    }

    internal static bool IsOfficialUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.IdnHost is UpdaterConstants.ModDbHost or UpdaterConstants.ModDbCdnHost;

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() : null;
}
