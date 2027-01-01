using System.IO.Compression;
using System.Text.Json;

namespace VscnLanguagePackUpdater;

internal static class PackageInstaller
{
    public static string ResolvePackagePath(string directory, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name is "." or ".." ||
            name.IndexOfAny(['/', '\\']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("模组文件名含有无效路径字符。");
        return Path.Combine(Path.GetFullPath(directory), name);
    }

    public static void Install(string source, string destination, ManagedMod target, PackageVersion version)
    {
        // The validated download and its final name live on the same filesystem.
        if (File.Exists(destination))
        {
            var existing = InstalledPackage.TryRead(destination, target);
            if (existing is null || existing.Version.CompareTo(version) > 0)
                throw new IOException($"目标文件已被其他模组或更高版本占用：{destination}");
            File.Move(source, destination, overwrite: true);
        }
        else File.Move(source, destination);
    }

    public static void ValidatePackageZip(string path, ManagedMod target, PackageVersion version)
    {
        var file = new FileInfo(path);
        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > 128L * 1024 * 1024)
            throw new InvalidDataException("模组 ZIP 文件类型或大小不符合要求。");
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count > 4096) throw new InvalidDataException("模组 ZIP 条目过多。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            var extension = Path.GetExtension(name);
            var allowed = name is "modinfo.json" or "modicon.png" or "README.md" or "LICENSE" or "CONTRIBUTORS.txt" ||
                name == target.AssemblyName + ".dll" || name == target.AssemblyName + ".pdb" ||
                name == target.AssemblyName + ".deps.json" ||
                (name.StartsWith("assets/", StringComparison.Ordinal) &&
                 !extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".cs", StringComparison.OrdinalIgnoreCase));
            if (!allowed || name.Contains('\\') || name.Contains(':') || name.Split('/').Any(part => part is "." or "..") ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || !names.Add(name) ||
                entry.Length > 64L * 1024 * 1024 || (total += entry.Length) > 256L * 1024 * 1024)
                throw new InvalidDataException($"模组 ZIP 条目无效：{name}");
            if (!name.EndsWith('/'))
            {
                using var data = entry.Open();
                data.CopyTo(Stream.Null);
            }
        }

        if (target == ManagedMod.LanguagePack && !zip.Entries.Any(entry =>
            entry.Length > 0 && entry.FullName.Split('/') is ["assets", _, "lang", .., "zh-cn.json"]))
            throw new InvalidDataException("汉化包缺少简体中文语言文件。");

        var info = zip.GetEntry("modinfo.json");
        if (info is null || info.Length > InstalledPackage.MaxModInfoBytes)
            throw new InvalidDataException("模组 ZIP 缺少有效的 modinfo.json。");
        using var stream = info.Open();
        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        var type = root.GetProperty("type").GetString();
        var code = string.Equals(type, "code", StringComparison.OrdinalIgnoreCase);
        var content = target == ManagedMod.LanguagePack && string.Equals(type, "content", StringComparison.OrdinalIgnoreCase);
        if ((!code && !content) || (code && zip.GetEntry(target.AssemblyName + ".dll") is null) ||
            !string.Equals(root.GetProperty("modid").GetString(), target.Id, StringComparison.OrdinalIgnoreCase) ||
            !PackageVersion.TryParse(root.GetProperty("version").GetString(), out var actual) || actual.CompareTo(version) != 0)
            throw new InvalidDataException($"下载的 ZIP 与预期模组 {target.Id} {version} 不符。");
    }
}
