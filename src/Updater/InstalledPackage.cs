using System.IO.Compression;
using System.Text.Json;
using Vintagestory.API.Config;

namespace VscnLanguagePackUpdater;

internal sealed record InstalledPackage(string Path, PackageVersion Version, DateTime? LoadedFileTime = null, long LoadedFileSize = 0)
{
    internal const int MaxModInfoBytes = 1024 * 1024;
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static List<InstalledPackage> Find(ManagedMod target, IEnumerable<string> roots)
    {
        var result = new List<InstalledPackage>();
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var root in roots.Distinct(Paths).Where(Directory.Exists))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", options))
            {
                if (TryRead(path, target) is { } package) result.Add(package);
            }
        }
        return result.OrderByDescending(item => item.Version).ToList();
    }

    public static InstalledPackage? TryRead(string path, ManagedMod target)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            if (attributes.HasFlag(FileAttributes.Directory))
            {
                var info = new FileInfo(System.IO.Path.Combine(path, "modinfo.json"));
                if (!info.Exists || info.Length > MaxModInfoBytes || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
                using var stream = info.OpenRead();
                return ReadIdentity(path, stream, target);
            }
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null;
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("modinfo.json");
            if (entry is null || entry.Length > MaxModInfoBytes) return null;
            using var content = entry.Open();
            return ReadIdentity(path, content, target);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // A loose code mod has no ZIP manifest. Only the game loader supplies its identity and path.
    public static InstalledPackage? FromLoadedFile(string? path, PackageVersion? version)
    {
        if (path is null || version is null ||
            !(path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            return null;
        var source = new FileInfo(path);
        return source.Exists && !source.Attributes.HasFlag(FileAttributes.ReparsePoint)
            ? new InstalledPackage(source.FullName, version, source.LastWriteTimeUtc, source.Length) : null;
    }

    private static InstalledPackage? ReadIdentity(string path, Stream stream, ManagedMod target)
    {
        using var info = JsonDocument.Parse(stream, new JsonDocumentOptions
            { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (info.RootElement.ValueKind != JsonValueKind.Object) return null;
        string? id = null, version = null;
        foreach (var property in info.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            if (property.Name.Equals("modid", StringComparison.OrdinalIgnoreCase)) id = property.Value.GetString();
            if (property.Name.Equals("version", StringComparison.OrdinalIgnoreCase)) version = property.Value.GetString();
        }
        return target.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && PackageVersion.TryParse(version, out var parsed)
            ? new InstalledPackage(path, parsed) : null;
    }

    public static void RemoveOlder(ManagedMod target, IEnumerable<InstalledPackage> packages, InstalledPackage keep, Action<string> warn)
    {
        foreach (var item in packages)
        {
            if (Paths.Equals(item.Path, keep.Path) || item.Version.CompareTo(keep.Version) > 0) continue;
            try
            {
                // A launcher or another client may have replaced this path since discovery.
                if (item.LoadedFileTime is not null)
                {
                    if (FromLoadedFile(item.Path, item.Version) != item) continue;
                }
                else if (TryRead(item.Path, target)?.Version.CompareTo(item.Version) != 0) continue;
                if (Directory.Exists(item.Path))
                {
                    // Preserve files the player may have added to an unpacked mod.
                    var root = Directory.GetParent(item.Path)!.FullName;
                    var backups = System.IO.Path.Combine(Directory.GetParent(root)?.FullName ?? GamePaths.DataPath, "VscnModBackups");
                    Directory.CreateDirectory(backups);
                    Directory.Move(item.Path, System.IO.Path.Combine(backups, $"{target.Id}-{item.Version}-{Guid.NewGuid():N}"));
                }
                else File.Delete(item.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warn($"无法清理旧模组 {item.Path}：{ex.Message}");
            }
        }
    }
}
