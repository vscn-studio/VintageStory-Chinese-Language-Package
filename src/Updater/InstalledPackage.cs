using System.IO.Compression;
using System.Text.Json;
using Vintagestory.API.Config;

namespace VscnLanguagePackUpdater;

internal sealed record InstalledPackage(string Path, PackageVersion Version, DateTime? LoadedFileTime = null, long LoadedFileSize = 0)
{
    public bool ClientOnly { get; init; }

    internal const int MaxModInfoBytes = 1024 * 1024;
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static List<InstalledPackage> Find(ManagedMod target, IEnumerable<string> roots)
    {
        var result = new List<InstalledPackage>();
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint };
        var directories = roots.Where(Directory.Exists).Select(System.IO.Path.GetFullPath)
            .Select(path => System.IO.Path.TrimEndingDirectorySeparator(path)).Distinct(Paths);
        foreach (var root in directories)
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
            return path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ReadZip(path, target) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static InstalledPackage? ReadZip(string path, ManagedMod target)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("modinfo.json");
        if (entry is null || entry.Length > MaxModInfoBytes) return null;
        using var content = entry.Open();
        return ReadIdentity(path, content, target);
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
        string? id = null, version = null, side = null;
        foreach (var property in info.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            if (property.Name.Equals("modid", StringComparison.OrdinalIgnoreCase)) id = property.Value.GetString();
            if (property.Name.Equals("version", StringComparison.OrdinalIgnoreCase)) version = property.Value.GetString();
            if (property.Name.Equals("side", StringComparison.OrdinalIgnoreCase)) side = property.Value.GetString();
        }
        return target.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && PackageVersion.TryParse(version, out var parsed)
            ? new InstalledPackage(path, parsed) { ClientOnly = string.Equals(side, "client", StringComparison.OrdinalIgnoreCase) }
            : null;
    }

    public static void RemoveOlder(ManagedMod target, IEnumerable<InstalledPackage> packages, InstalledPackage keep, Action<string> warn)
    {
        foreach (var item in packages)
        {
            // Different search paths (including junctions) may name the same physical package.
            if (Paths.Equals(item.Path, keep.Path) || item.Version.CompareTo(keep.Version) >= 0) continue;
            try
            {
                // A launcher or another client may have replaced either file since discovery.
                if (!StillInstalled(keep)) return;
                if (!StillInstalled(item)) continue;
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

        bool StillInstalled(InstalledPackage package) => package.LoadedFileTime is not null
            ? FromLoadedFile(package.Path, package.Version) == package
            : TryRead(package.Path, target)?.Version.CompareTo(package.Version) == 0;
    }
}
