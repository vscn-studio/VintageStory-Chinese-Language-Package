using System.IO.Compression;
using System.Text.Json;
using NuGet.Versioning;

namespace Packer;

public static class TranslationPackBuilder
{
    private static readonly string[] NonPackableMarkerNames = ["builtin", "source", "decompiled"];

    private static readonly JsonDocumentOptions TranslationJsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static PackInspection Inspect(
        PackerConfig config,
        string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        var prepared = PrepareBuild(config, repositoryRoot);
        var selectedTranslationCount = prepared.SelectedTranslations.Count;

        return new PackInspection(
            selectedTranslationCount,
            prepared.ScanResult.SkippedDirectoryCount,
            selectedTranslationCount / 10 * 10,
            PackageVersionCalculator.GetReleasePackageVersion(selectedTranslationCount),
            prepared.GameTranslation is not null,
            prepared.GameTranslation?.TargetModVersion);
    }

    public static async Task<PackResult> BuildAsync(
        PackerConfig config,
        string repositoryRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        var prepared = PrepareBuild(config, repositoryRoot);
        var translations = new List<SelectedTranslation>(prepared.SelectedTranslations);
        if (prepared.GameTranslation is not null)
        {
            translations.Add(prepared.GameTranslation);
        }
        var validated = await ValidateSelectedTranslationsAsync(translations, cancellationToken);

        var outputDirectory = PackerConfigLoader.ResolvePath(config.OutputDirectory, repositoryRoot);
        Directory.CreateDirectory(outputDirectory);

        var outputZipPath = Path.Combine(outputDirectory, config.ResolveOutputFileName());
        var tempZipPath = outputZipPath + ".tmp-" + Guid.NewGuid().ToString("N");

        try
        {
            await CreateZipAsync(tempZipPath, config, validated, repositoryRoot, cancellationToken);
            ReplaceOutputAtomically(tempZipPath, outputZipPath);
        }
        catch
        {
            if (File.Exists(tempZipPath))
            {
                File.Delete(tempZipPath);
            }

            throw;
        }

        return new PackResult(
            outputZipPath,
            prepared.SelectedTranslations.Count,
            prepared.ScanResult.SkippedDirectoryCount,
            prepared.GameTranslation is not null,
            prepared.GameTranslation?.TargetModVersion);
    }

    public static ReleasePackageDescription DescribeReleasePackage(
        PackerConfig config,
        string repositoryRoot,
        string packageVersion)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);

        var prepared = PrepareBuild(config, repositoryRoot);
        var ordered = prepared.SelectedTranslations
            .OrderBy(item => item.SourceDirectory, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var entries = ordered
            .Select(item => new ReleaseMilestoneEntry(
                item.ProjectSlug,
                item.TargetModVersion,
                item.RealModId,
                item.SourceDirectory,
                item.SourceFilePath,
                item.DestinationPath))
            .ToArray();

        return new ReleasePackageDescription(
            entries.Length,
            prepared.ScanResult.SkippedDirectoryCount,
            packageVersion.Trim(),
            prepared.GameTranslation is null
                ? null
                : new GameTranslationEntry(
                    prepared.GameTranslation.TargetModVersion,
                    prepared.GameTranslation.SourceFilePath,
                    prepared.GameTranslation.DestinationPath,
                    ModMetadataProvider.ReadContributors(prepared.GameTranslation.SourceDirectory)),
            entries);
    }

    private static PreparedBuild PrepareBuild(PackerConfig config, string repositoryRoot)
    {
        config.ApplyDefaults();
        config.Validate();

        var contentRoot = PackerConfigLoader.ResolvePath(config.ContentRoot, repositoryRoot);
        if (!Directory.Exists(contentRoot))
        {
            throw new PackerException($"Content root does not exist: {contentRoot}");
        }

        var scanResult = ScanCandidates(contentRoot, config);
        var selected = SelectCandidates(scanResult.Candidates, config);
        var gameTranslation = SelectGameTranslation(config, repositoryRoot, selected);
        return new PreparedBuild(scanResult, selected, gameTranslation);
    }

    private static SelectedTranslation? SelectGameTranslation(
        PackerConfig config,
        string repositoryRoot,
        IReadOnlyCollection<SelectedTranslation> selectedModTranslations)
    {
        if (config.GameTranslation is null)
        {
            return null;
        }

        var gameContentRoot = PackerConfigLoader.ResolvePath(config.GameTranslation.ContentRoot, repositoryRoot);
        if (!Directory.Exists(gameContentRoot))
        {
            throw new PackerException($"Game translation content root does not exist: {gameContentRoot}");
        }

        var versionDirectory = Path.Combine(gameContentRoot, config.GameTranslation.TargetVersion);
        if (!Directory.Exists(versionDirectory))
        {
            throw new PackerException(
                $"Game translation target version directory does not exist: {versionDirectory}");
        }

        var sourceDirectory = Path.Combine(versionDirectory, "assets", "game");
        var sourceFilePath = Path.Combine(sourceDirectory, "lang", $"{config.TargetLanguage}.json");
        if (!File.Exists(sourceFilePath))
        {
            throw new PackerException($"Game translation file does not exist: {sourceFilePath}");
        }

        var destinationPath = $"assets/game/lang/{config.TargetLanguage}.json";
        var conflictingTranslation = selectedModTranslations.FirstOrDefault(
            item => string.Equals(item.DestinationPath, destinationPath, StringComparison.OrdinalIgnoreCase));
        if (conflictingTranslation is not null)
        {
            throw new PackerException(
                $"Game translation output '{destinationPath}' conflicts with mod translation source '{conflictingTranslation.SourceFilePath}'.");
        }

        return new SelectedTranslation(
            "game",
            config.GameTranslation.TargetVersion,
            "game",
            sourceDirectory,
            sourceFilePath,
            destinationPath);
    }

    private static void ReplaceOutputAtomically(string tempZipPath, string outputZipPath)
    {
        if (File.Exists(outputZipPath))
        {
            File.Replace(tempZipPath, outputZipPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            return;
        }

        File.Move(tempZipPath, outputZipPath);
    }

    private static ScanResult ScanCandidates(string contentRoot, PackerConfig config)
    {
        var excludedProjects = config.GetExcludedProjectsSet();
        var excludedModIds = config.GetExcludedModIdsSet();
        var excludedVersions = config.GetExcludedVersionsSet();
        var candidates = new List<TranslationCandidate>();
        var skippedDirectoryCount = 0;

        foreach (var projectDirectory in Directory.EnumerateDirectories(contentRoot).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var projectSlug = Path.GetFileName(projectDirectory);
            if (excludedProjects.Contains(projectSlug))
            {
                continue;
            }

            foreach (var versionDirectory in Directory.EnumerateDirectories(projectDirectory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var targetModVersion = Path.GetFileName(versionDirectory);
                if (excludedVersions.Contains(targetModVersion) || excludedVersions.Contains($"{projectSlug}/{targetModVersion}"))
                {
                    continue;
                }

                foreach (var modIdDirectory in Directory.EnumerateDirectories(versionDirectory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
                {
                    var realModId = Path.GetFileName(modIdDirectory);
                    if (excludedModIds.Contains(realModId))
                    {
                        continue;
                    }

                    var languageDirectory = Path.Combine(modIdDirectory, "lang");
                    if (TryGetNonPackableMarker(languageDirectory, out var markerPath, out var markerKind))
                    {
                        candidates.Add(new TranslationCandidate(
                            projectSlug,
                            targetModVersion,
                            realModId,
                            modIdDirectory,
                            markerPath,
                            markerKind));
                        continue;
                    }

                    var languageFilePath = Path.Combine(languageDirectory, $"{config.TargetLanguage}.json");
                    if (!File.Exists(languageFilePath))
                    {
                        skippedDirectoryCount++;
                        continue;
                    }

                    candidates.Add(new TranslationCandidate(
                        projectSlug,
                        targetModVersion,
                        realModId,
                        modIdDirectory,
                        languageFilePath,
                        CandidateKind.CommunityTranslation));
                }
            }
        }

        return new ScanResult(candidates, skippedDirectoryCount);
    }

    private static List<SelectedTranslation> SelectCandidates(
        IReadOnlyCollection<TranslationCandidate> candidates,
        PackerConfig config)
    {
        var selected = new List<SelectedTranslation>();

        foreach (var destinationGroup in candidates
                     .GroupBy(candidate => candidate.GetDestinationPath(config.TargetLanguage), StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            var groupCandidates = destinationGroup.ToList();
            var distinctRealModIds = groupCandidates
                .Select(candidate => candidate.RealModId)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            if (distinctRealModIds.Length > 1)
            {
                throw new PackerException(
                    $"Conflicting real mod IDs would generate the same output path '{destinationGroup.Key}'. Sources:{Environment.NewLine}{FormatSources(groupCandidates)}");
            }

            var parsedCandidates = new List<VersionedCandidate>();
            foreach (var candidate in groupCandidates)
            {
                if (!TryParseVersion(candidate.TargetModVersion, out var parsedVersion))
                {
                    throw new PackerException(
                        $"Could not sort versions for output '{destinationGroup.Key}' because one or more version directories are not valid NuGet/SemVer versions. Sources:{Environment.NewLine}{FormatSources(groupCandidates)}");
                }

                parsedCandidates.Add(new VersionedCandidate(candidate, parsedVersion!));
            }

            var duplicateVersionGroup = parsedCandidates
                .GroupBy(item => item.Version.ToNormalizedString(), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);

            if (duplicateVersionGroup is not null)
            {
                throw new PackerException(
                    $"Found multiple translations for output '{destinationGroup.Key}' at normalized version '{duplicateVersionGroup.Key}'. Sources:{Environment.NewLine}{FormatSources(duplicateVersionGroup.Select(item => item.Candidate))}");
            }

            var winner = parsedCandidates
                .OrderByDescending(item => item.Version, VersionComparer.VersionReleaseMetadata)
                .First();

            if (winner.Candidate.Kind != CandidateKind.CommunityTranslation)
            {
                continue;
            }

            selected.Add(new SelectedTranslation(
                winner.Candidate.ProjectSlug,
                winner.Candidate.TargetModVersion,
                winner.Candidate.RealModId,
                winner.Candidate.SourceDirectory,
                winner.Candidate.SourceFilePath,
                destinationGroup.Key));
        }

        return selected;
    }

    private static async Task<List<ValidatedTranslation>> ValidateSelectedTranslationsAsync(
        IEnumerable<SelectedTranslation> selected,
        CancellationToken cancellationToken)
    {
        var validated = new List<ValidatedTranslation>();

        foreach (var item in selected.OrderBy(entry => entry.DestinationPath, StringComparer.OrdinalIgnoreCase))
        {
            var bytes = await File.ReadAllBytesAsync(item.SourceFilePath, cancellationToken);
            var payload = StripUtf8Bom(bytes);

            try
            {
                using var document = JsonDocument.Parse(payload, TranslationJsonOptions);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new PackerException($"JSON root must be an object: {item.SourceFilePath}");
                }
            }
            catch (JsonException ex)
            {
                throw new PackerException($"Invalid JSON in '{item.SourceFilePath}': {ex.Message}");
            }

            validated.Add(new ValidatedTranslation(item, bytes));
        }

        return validated;
    }

    private static async Task CreateZipAsync(
        string zipPath,
        PackerConfig config,
        IReadOnlyCollection<ValidatedTranslation> translations,
        string repositoryRoot,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);

        foreach (var name in new[] { "modicon.png", "vscnlangpackbootstrap.dll" })
        {
            using var resource = typeof(TranslationPackBuilder).Assembly.GetManifestResourceStream(name)
                ?? throw new PackerException($"Missing package resource: {name}");
            await using var destination = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
            await resource.CopyToAsync(destination, cancellationToken);
        }

        var modInfoEntry = archive.CreateEntry("modinfo.json", CompressionLevel.Optimal);
        await using (var modInfoStream = modInfoEntry.Open())
        {
            await JsonSerializer.SerializeAsync(
                modInfoStream,
                new ModInfo(config),
                new JsonSerializerOptions { WriteIndented = true },
                cancellationToken);
        }

        var licensePath = Path.Combine(repositoryRoot, "LICENSE");
        if (!File.Exists(licensePath))
        {
            throw new PackerException($"Missing MIT license file: {licensePath}");
        }

        var licenseEntry = archive.CreateEntry("LICENSE", CompressionLevel.Optimal);
        await using (var licenseStream = licenseEntry.Open())
        await using (var licenseFile = File.OpenRead(licensePath))
        {
            await licenseFile.CopyToAsync(licenseStream, cancellationToken);
        }

        var record = new PackageRecord(1, config.ModId, config.PackageVersion, translations.Select(translation =>
        {
            var selected = translation.Selected;
            var isGame = config.GameTranslation is not null && selected.DestinationPath == $"assets/game/lang/{config.TargetLanguage}.json";
            return new PackageRecordEntry(selected.DestinationPath, selected.ProjectSlug, selected.RealModId,
                selected.TargetModVersion, PackageHistory.Hash(translation.Content),
                ModMetadataProvider.ReadContributors(selected.SourceDirectory), isGame);
        }).ToArray());
        var recordEntry = archive.CreateEntry(PackageHistory.RecordFileName, CompressionLevel.Optimal);
        await using (var recordStream = recordEntry.Open())
        {
            await JsonSerializer.SerializeAsync(recordStream, record, PackageHistory.JsonOptions, cancellationToken);
        }

        var contributors = record.Entries
            .SelectMany(entry => entry.Contributors)
            .Select(contributor => contributor.Name is "Aimli" or "艾米莉"
                ? contributor with { Name = "Aimli（艾米莉）" }
                : contributor)
            .GroupBy(contributor => contributor.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(contributor => !string.IsNullOrWhiteSpace(contributor.Url)) ?? group.First())
            .OrderBy(contributor => contributor.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var contributorText = new System.Text.StringBuilder()
            .AppendLine("贡献者名单")
            .AppendLine()
            .AppendLine("以下名单根据本包实际收录的翻译署名合并整理。各项目的具体署名见 assets/vscnlangpack/config/package-record.json。")
            .AppendLine()
            .AppendLine("翻译贡献者")
            .AppendLine();
        foreach (var contributor in contributors)
        {
            contributorText.Append("- ").Append(contributor.Name);
            if (!string.IsNullOrWhiteSpace(contributor.Url))
            {
                contributorText.Append(" <").Append(contributor.Url).Append('>');
            }
            contributorText.AppendLine();
        }
        if (contributors.Length == 0)
        {
            contributorText.AppendLine("当前包内译文没有记录个人署名。");
        }
        contributorText.AppendLine().AppendLine("项目维护与版权").AppendLine().AppendLine("VSCN Studio Team");

        var contributorsEntry = archive.CreateEntry("CONTRIBUTORS.txt", CompressionLevel.Optimal);
        await using (var contributorsStream = contributorsEntry.Open())
        {
            var content = System.Text.Encoding.UTF8.GetBytes(contributorText.ToString());
            await contributorsStream.WriteAsync(content, cancellationToken);
        }

        foreach (var translation in translations)
        {
            var entry = archive.CreateEntry(translation.Selected.DestinationPath, CompressionLevel.Optimal);
            await using var entryStream = entry.Open();
            await entryStream.WriteAsync(translation.Content, cancellationToken);
        }
    }

    private static ReadOnlyMemory<byte> StripUtf8Bom(byte[] bytes)
    {
        if (bytes.Length >= 3 &&
            bytes[0] == 0xEF &&
            bytes[1] == 0xBB &&
            bytes[2] == 0xBF)
        {
            return bytes.AsMemory(3);
        }

        return bytes;
    }

    private static bool TryParseVersion(string rawVersion, out NuGetVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return false;
        }

        var normalized = rawVersion.Trim();
        if (normalized.StartsWith('v') || normalized.StartsWith('V'))
        {
            normalized = normalized[1..];
        }

        return NuGetVersion.TryParse(normalized, out version);
    }

    private static string FormatSources(IEnumerable<TranslationCandidate> candidates)
    {
        return string.Join(
            Environment.NewLine,
            candidates.Select(candidate => $"- {candidate.SourceDirectory}"));
    }

    private static bool TryGetNonPackableMarker(
        string languageDirectory,
        out string markerPath,
        out CandidateKind markerKind)
    {
        markerPath = string.Empty;
        markerKind = CandidateKind.CommunityTranslation;

        var foundMarkers = NonPackableMarkerNames
            .Select(name => (Name: name, Path: Path.Combine(languageDirectory, name)))
            .Where(item => File.Exists(item.Path))
            .ToArray();

        if (foundMarkers.Length <= 0)
        {
            return false;
        }

        if (foundMarkers.Length > 1)
        {
            throw new PackerException(
                $"Found multiple non-packable markers in '{languageDirectory}': {string.Join(", ", foundMarkers.Select(item => item.Name))}");
        }

        markerPath = foundMarkers[0].Path;
        markerKind = foundMarkers[0].Name switch
        {
            "builtin" => CandidateKind.AuthorBuiltin,
            "source" => CandidateKind.SourceTranslation,
            "decompiled" => CandidateKind.DecompiledTranslation,
            _ => CandidateKind.CommunityTranslation
        };

        return markerKind != CandidateKind.CommunityTranslation;
    }

    private enum CandidateKind
    {
        CommunityTranslation,
        AuthorBuiltin,
        SourceTranslation,
        DecompiledTranslation
    }

    private sealed record TranslationCandidate(
        string ProjectSlug,
        string TargetModVersion,
        string RealModId,
        string SourceDirectory,
        string SourceFilePath,
        CandidateKind Kind)
    {
        public string GetDestinationPath(string targetLanguage)
        {
            return $"assets/{RealModId}/lang/{targetLanguage}.json";
        }
    }

    private sealed record VersionedCandidate(TranslationCandidate Candidate, NuGetVersion Version);

    private sealed record SelectedTranslation(
        string ProjectSlug,
        string TargetModVersion,
        string RealModId,
        string SourceDirectory,
        string SourceFilePath,
        string DestinationPath);

    private sealed record ValidatedTranslation(
        SelectedTranslation Selected,
        byte[] Content);

    private sealed record ScanResult(
        IReadOnlyList<TranslationCandidate> Candidates,
        int SkippedDirectoryCount);

    private sealed record PreparedBuild(
        ScanResult ScanResult,
        List<SelectedTranslation> SelectedTranslations,
        SelectedTranslation? GameTranslation);

    private sealed class ModInfo
    {
        public ModInfo(PackerConfig config)
        {
            Type = "code";
            ModId = config.ModId;
            Name = config.PackageName;
            Description = config.Description;
            Version = config.PackageVersion;
            Authors = config.Authors;
            Side = "client";
            RequiredOnClient = true;
            RequiredOnServer = false;
        }

        [System.Text.Json.Serialization.JsonPropertyName("type")]
        public string Type { get; }

        [System.Text.Json.Serialization.JsonPropertyName("modid")]
        public string ModId { get; }

        [System.Text.Json.Serialization.JsonPropertyName("name")]
        public string Name { get; }

        [System.Text.Json.Serialization.JsonPropertyName("description")]
        public string Description { get; }

        [System.Text.Json.Serialization.JsonPropertyName("version")]
        public string Version { get; }

        [System.Text.Json.Serialization.JsonPropertyName("authors")]
        public string[] Authors { get; }

        [System.Text.Json.Serialization.JsonPropertyName("side")]
        public string Side { get; }

        [System.Text.Json.Serialization.JsonPropertyName("requiredOnClient")]
        public bool RequiredOnClient { get; }

        [System.Text.Json.Serialization.JsonPropertyName("requiredOnServer")]
        public bool RequiredOnServer { get; }

    }
}
