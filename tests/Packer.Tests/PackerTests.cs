using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Packer;

namespace Packer.Tests;

public sealed class PackerTests
{
    [Fact]
    public async Task BuildAsync_IncludesLocalizationBridgeAndCatalogInBootstrap()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/assets/crawlanddive/0.2.5/crawlanddive/lang/zh-cn.json", "{}");
        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);
        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        using var entry = archive.GetEntry("vscnlangpackbootstrap.dll")!.Open();
        using var dll = new MemoryStream();
        await entry.CopyToAsync(dll);
        dll.Position = 0;
        using var pe = new PEReader(dll);
        var metadata = pe.GetMetadataReader();
        Assert.Contains(metadata.TypeDefinitions, handle =>
            metadata.GetString(metadata.GetTypeDefinition(handle).Name) == "LocalizationBridge");
        Assert.Contains(metadata.ManifestResources, handle =>
            metadata.GetString(metadata.GetManifestResource(handle).Name) == "modpack.catalog.json");
    }

    [Fact]
    public async Task BuildAsync_ExcludesOnlyTheSpecifiedProjectVersion()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/assets/woodworking/1.2.0/loggingmod/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/woodworking/1.3.0/woodworking/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/logging/0.3.7/loggingmod/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/other/1.2.0/other/lang/zh-cn.json", "{}");
        var config = workspace.CreateConfig();
        config.ExcludedVersions = ["woodworking/1.2.0"];

        var result = await TranslationPackBuilder.BuildAsync(config, workspace.RootPath);
        var entries = PackageHistory.Read(result.OutputZipPath).Entries;

        Assert.Equal("0.3.7", Assert.Single(entries, entry => entry.ModId == "loggingmod").Version);
        Assert.Equal("1.3.0", Assert.Single(entries, entry => entry.ModId == "woodworking").Version);
        Assert.Equal("1.2.0", Assert.Single(entries, entry => entry.ModId == "other").Version);
    }

    [Fact]
    public async Task BuildAsync_WritesOnlyHighestVersionAndModInfo()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/carryon/1.0.0/carryon/lang/zh-cn.json",
            """
            {
              "item.old": "旧版本"
            }
            """);
        workspace.WriteText(
            "projects/assets/carryon/1.2.0/carryon/lang/zh-cn.json",
            """
            {
              "item.new": "新版本"
            }
            """);
        workspace.WriteText(
            "projects/assets/carryon/1.2.0/carryon/lang/en.json",
            """
            {
              "item.new": "new version"
            }
            """);
        workspace.WriteText("projects/assets/carryon/1.2.0/carryon/README.txt", "[Alice](https://example.org/alice)\nBob\nAlice");

        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);

        Assert.Equal(1, result.SelectedTranslationCount);
        Assert.True(File.Exists(result.OutputZipPath));

        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        var entryNames = archive.Entries
            .Select(entry => entry.FullName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            ["CONTRIBUTORS.txt", "LICENSE", "assets/carryon/lang/zh-cn.json", PackageHistory.RecordFileName, "modicon.png", "modinfo.json", "vscnlangpackbootstrap.dll"],
            entryNames);

        using var contributorReader = new StreamReader(archive.GetEntry("CONTRIBUTORS.txt")!.Open());
        var contributorContent = await contributorReader.ReadToEndAsync();
        Assert.Contains("- Alice <https://example.org/alice>", contributorContent, StringComparison.Ordinal);
        Assert.Contains("- Bob", contributorContent, StringComparison.Ordinal);
        Assert.Equal(1, contributorContent.Split("Alice", StringSplitOptions.None).Length - 1);
        Assert.Contains("VSCN Studio Team", contributorContent, StringComparison.Ordinal);
        using var licenseReader = new StreamReader(archive.GetEntry("LICENSE")!.Open());
        var licenseContent = await licenseReader.ReadToEndAsync();
        Assert.Contains("MIT License", licenseContent, StringComparison.Ordinal);
        Assert.Contains("Copyright (c) 2026 VSCN Studio Team", licenseContent, StringComparison.Ordinal);

        using var translationReader = new StreamReader(archive.GetEntry("assets/carryon/lang/zh-cn.json")!.Open());
        var translationContent = await translationReader.ReadToEndAsync();
        Assert.Contains("\"item.new\": \"新版本\"", translationContent, StringComparison.Ordinal);
        Assert.DoesNotContain("new version", translationContent, StringComparison.Ordinal);

        using var modInfoReader = new StreamReader(archive.GetEntry("modinfo.json")!.Open());
        using var modInfoDocument = JsonDocument.Parse(await modInfoReader.ReadToEndAsync());
        var root = modInfoDocument.RootElement;
        Assert.Equal("code", root.GetProperty("type").GetString());
        Assert.Equal("client", root.GetProperty("side").GetString());
        Assert.Equal("vscnlangpack", root.GetProperty("modid").GetString());
        Assert.Equal("中文社区汉化包", root.GetProperty("name").GetString());
        Assert.True(root.GetProperty("requiredOnClient").GetBoolean());
        Assert.False(root.GetProperty("requiredOnServer").GetBoolean());
        Assert.False(root.TryGetProperty("dependencies", out _));
    }

    [Theory]
    [InlineData("1.22.3")]
    [InlineData("1.23.0-pre.1")]
    public async Task BuildAsync_IncludesConfiguredGameTranslationWithoutVersionDependency(string sourceVersion)
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "模组翻译"
            }
            """);
        workspace.WriteText(
            $"projects/game/{sourceVersion}/assets/game/lang/zh-cn.json",
            """
            {
              "mainmenu-singleplayer": "单人游戏"
            }
            """);

        var config = workspace.CreateConfig();
        config.GameTranslation = new GameTranslationConfig
        {
            ContentRoot = "projects/game",
            TargetVersion = sourceVersion
        };

        var result = await TranslationPackBuilder.BuildAsync(config, workspace.RootPath);

        Assert.Equal(1, result.SelectedTranslationCount);
        Assert.True(result.GameTranslationIncluded);
        Assert.Equal(sourceVersion, result.TargetGameVersion);

        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        using var gameTranslationReader = new StreamReader(
            archive.GetEntry("assets/game/lang/zh-cn.json")!.Open());
        Assert.Contains("单人游戏", await gameTranslationReader.ReadToEndAsync(), StringComparison.Ordinal);
        Assert.NotNull(archive.GetEntry("assets/examplemod/lang/zh-cn.json"));

        using var modInfoReader = new StreamReader(archive.GetEntry("modinfo.json")!.Open());
        using var modInfoDocument = JsonDocument.Parse(await modInfoReader.ReadToEndAsync());
        Assert.False(modInfoDocument.RootElement.TryGetProperty("dependencies", out _));

        var record = PackageHistory.Read(result.OutputZipPath);
        Assert.Equal(sourceVersion, Assert.Single(record.Entries, entry => entry.IsGame).Version);

        var description = TranslationPackBuilder.DescribeReleasePackage(config, workspace.RootPath, "0.0.1");
        Assert.Equal(1, description.SelectedTranslationCount);
        Assert.Single(description.Entries);
        Assert.Equal(sourceVersion, description.GameTranslation?.TargetGameVersion);
    }

    [Fact]
    public async Task BuildAsync_UsesConfiguredGameVersionInsteadOfHighestVersion()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/game/1.22.3/assets/game/lang/zh-cn.json",
            """
            {
              "version": "目标版本"
            }
            """);
        workspace.WriteText(
            "projects/game/1.23.0/assets/game/lang/zh-cn.json",
            """
            {
              "version": "未来草稿"
            }
            """);

        var config = workspace.CreateConfig();
        config.GameTranslation = new GameTranslationConfig
        {
            ContentRoot = "projects/game",
            TargetVersion = "1.22.3"
        };

        var result = await TranslationPackBuilder.BuildAsync(config, workspace.RootPath);

        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        using var translationReader = new StreamReader(
            archive.GetEntry("assets/game/lang/zh-cn.json")!.Open());
        var content = await translationReader.ReadToEndAsync();
        Assert.Contains("目标版本", content, StringComparison.Ordinal);
        Assert.DoesNotContain("未来草稿", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenConfiguredGameTranslationIsMissing()
    {
        using var workspace = new TestWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.RootPath, "projects", "game", "1.22.3"));

        var config = workspace.CreateConfig();
        config.GameTranslation = new GameTranslationConfig
        {
            ContentRoot = "projects/game",
            TargetVersion = "1.22.3"
        };

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(config, workspace.RootPath));

        Assert.Contains("Game translation file does not exist", ex.Message, StringComparison.Ordinal);
        Assert.Contains("1.22.3", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenModTranslationConflictsWithGameDomain()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/game/lang/zh-cn.json",
            """
            {
              "source": "模组项目"
            }
            """);
        workspace.WriteText(
            "projects/game/1.22.3/assets/game/lang/zh-cn.json",
            """
            {
              "source": "本体项目"
            }
            """);

        var config = workspace.CreateConfig();
        config.GameTranslation = new GameTranslationConfig
        {
            ContentRoot = "projects/game",
            TargetVersion = "1.22.3"
        };

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(config, workspace.RootPath));

        Assert.Contains("conflicts with mod translation source", ex.Message, StringComparison.Ordinal);
        Assert.Contains("assets/game/lang/zh-cn.json", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_IgnoresDirectoriesWithoutTargetLanguage()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/en.json",
            """
            {
              "item.name": "Only source"
            }
            """);
        workspace.WriteText(
            "projects/assets/example/1.1.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "可打包"
            }
            """);

        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);

        Assert.Equal(1, result.SelectedTranslationCount);
        Assert.Equal(1, result.SkippedDirectoryCount);
    }

    [Theory]
    [InlineData("builtin")]
    [InlineData("source")]
    [InlineData("decompiled")]
    public async Task BuildAsync_SkipsNonPackableMarkerLatestVersionWithoutFallingBack(string markerName)
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "旧社区翻译"
            }
            """);
        workspace.WriteText($"projects/assets/example/1.1.0/examplemod/lang/{markerName}", string.Empty);

        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);

        Assert.Equal(0, result.SelectedTranslationCount);
        Assert.Equal(0, result.SkippedDirectoryCount);

        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        var entryNames = archive.Entries
            .Select(entry => entry.FullName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["CONTRIBUTORS.txt", "LICENSE", PackageHistory.RecordFileName, "modicon.png", "modinfo.json", "vscnlangpackbootstrap.dll"], entryNames);
    }

    [Theory]
    [InlineData("builtin")]
    [InlineData("source")]
    [InlineData("decompiled")]
    public async Task BuildAsync_UsesCommunityTranslationWhenItIsNewerThanNonPackableMarker(string markerName)
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText($"projects/assets/example/1.0.0/examplemod/lang/{markerName}", string.Empty);
        workspace.WriteText(
            "projects/assets/example/1.1.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "新社区翻译"
            }
            """);

        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);

        Assert.Equal(1, result.SelectedTranslationCount);

        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        Assert.NotNull(archive.GetEntry("assets/examplemod/lang/zh-cn.json"));
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenVersionCannotBeParsed()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "合法"
            }
            """);
        workspace.WriteText(
            "projects/assets/example/not-a-version/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "非法版本"
            }
            """);

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath));

        Assert.Contains("not valid NuGet/SemVer versions", ex.Message, StringComparison.Ordinal);
        Assert.Contains("not-a-version", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenNormalizedVersionsDuplicate()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.2.3/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "标准版本"
            }
            """);
        workspace.WriteText(
            "projects/assets/example/v1.2.3/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "带前缀版本"
            }
            """);

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath));

        Assert.Contains("normalized version '1.2.3'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenOutputPathConflictsByModIdCasing()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "小写"
            }
            """);
        workspace.WriteText(
            "projects/assets/example/2.0.0/ExampleMod/lang/zh-cn.json",
            """
            {
              "item.name": "大小写冲突"
            }
            """);

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath));

        Assert.Contains("same output path", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_AllowsJsonCommentsAndTrailingCommas()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              // section
              "item.name": "带注释",
            }
            """);

        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);

        Assert.Equal(1, result.SelectedTranslationCount);

        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        using var translationReader = new StreamReader(archive.GetEntry("assets/examplemod/lang/zh-cn.json")!.Open());
        var translationContent = await translationReader.ReadToEndAsync();
        Assert.Contains("// section", translationContent, StringComparison.Ordinal);
        Assert.Contains("\"item.name\": \"带注释\"", translationContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenJsonIsInvalid()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "坏掉了"
              "item.other": "仍然坏着"
            }
            """);

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath));

        Assert.Contains("Invalid JSON", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsWhenJsonRootIsNotObject()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            [
              "not an object"
            ]
            """);

        var ex = await Assert.ThrowsAsync<PackerException>(
            () => TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath));

        Assert.Contains("JSON root must be an object", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliRunner_ReturnsNonZeroForInvalidArguments()
    {
        using var workspace = new TestWorkspace();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliRunner.RunAsync(Array.Empty<string>(), stdout, stderr, workspace.RootPath);

        Assert.Equal(1, exitCode);
        Assert.Contains("Usage:", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliRunner_PackCommand_CreatesZip()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "CLI"
            }
            """);

        var configPath = workspace.WriteConfigFile();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliRunner.RunAsync(
            ["pack", "--config", configPath],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.Contains("Packed 1 translation file(s)", stdout.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(workspace.RootPath, "build", "中文社区汉化包-0.0.0.zip")));
    }

    [Fact]
    public async Task CliRunner_PackCommand_AllowsOverridingPackageVersion()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "CLI"
            }
            """);

        var configPath = workspace.WriteConfigFile();
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var version = "0.0.12-dev.1";

        var exitCode = await CliRunner.RunAsync(
            ["pack", "--config", configPath, "--package-version", version],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());

        var zipPath = Path.Combine(workspace.RootPath, "build", $"中文社区汉化包-{version}.zip");
        Assert.True(File.Exists(zipPath));

        using var archive = ZipFile.OpenRead(zipPath);
        using var modInfoReader = new StreamReader(archive.GetEntry("modinfo.json")!.Open());
        using var modInfoDocument = JsonDocument.Parse(await modInfoReader.ReadToEndAsync());
        Assert.Equal(version, modInfoDocument.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public async Task CliRunner_PackCommand_ReturnsNonZeroForInvalidPackageVersion()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "CLI"
            }
            """);

        var configPath = workspace.WriteConfigFile();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliRunner.RunAsync(
            ["pack", "--config", configPath, "--package-version", "0.0.1-pr.1"],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(1, exitCode);
        Assert.Contains("Vintage Story mod site version format", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliRunner_InspectCommand_ReturnsRecommendedReleaseVersionFromSelectedTranslations()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "v1"
            }
            """);
        workspace.WriteText(
            "projects/assets/example/1.1.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "v2"
            }
            """);

        for (var i = 0; i < 10; i++)
        {
            workspace.WriteText(
                $"projects/assets/mod{i}/1.0.0/mod{i}/lang/zh-cn.json",
                $$"""
                {
                  "item.name": "mod{{i}}"
                }
                """);
        }

        var configPath = workspace.WriteConfigFile();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliRunner.RunAsync(
            ["inspect", "--config", configPath],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.Contains("selected_translation_count=11", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("release_milestone_count=10", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("recommended_package_version=0.0.1", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliRunner_DescribeReleaseCommand_ListsInitialAdditions()
    {
        using var workspace = new TestWorkspace();

        for (var i = 0; i < 10; i++)
        {
            workspace.WriteText(
                $"projects/assets/mod{i}/1.0.{i}/mod{i}/lang/zh-cn.json",
                $$"""
                {
                  "item.name": "mod{{i}}"
                }
                """);
        }

        workspace.WriteText(
            "projects/assets/zmod/9.9.9/zmod/lang/zh-cn.json",
            """
            {
              "item.name": "zmod"
            }
            """);

        var configPath = workspace.WriteConfigFile();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("0.0.1"), workspace.RootPath);
        var exitCode = await CliRunner.RunAsync(
            ["describe-release", "--config", configPath, "--package-version", "0.0.1", "--release-kind", "release"],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.Contains("# 中文社区汉化包", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("语言包版本：0.0.1", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("发布类型：release", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("| 变更 | 模组 ID / 游戏本体 | 原目标版本 | 新目标版本 | 汉化作者 |", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("| 新增 | mod0 | — | 1.0.0 | 未记录 |", stdout.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("## 模组清单", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("zmod", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliRunner_DescribePackageCommand_WritesFullTable()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/betterloot/2.0.2/betterloot/lang/zh-cn.json",
            """
            {
              "item-gearpart": "更好的战利品"
            }
            """);

        var configPath = workspace.WriteConfigFile();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliRunner.RunAsync(
            ["describe-package", "--config", configPath, "--package-version", "0.0.1"],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.Contains("# 中文社区汉化包", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("## 模组清单", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("betterloot", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliRunner_DescribePackageCommand_ReportsGameTranslationSeparately()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText(
            "projects/assets/example/1.0.0/examplemod/lang/zh-cn.json",
            """
            {
              "item.name": "模组翻译"
            }
            """);
        workspace.WriteText(
            "projects/game/1.22.3/assets/game/lang/zh-cn.json",
            """
            {
              "mainmenu-singleplayer": "单人游戏"
            }
            """);
        workspace.WriteText("projects/game/1.22.3/assets/game/README.txt", "GameTranslator、Bob、Bob");
        workspace.WriteText("projects/game/1.23.0/assets/game/README.txt", "Other Translator");

        var configPath = workspace.WriteConfigFile(new GameTranslationConfig
        {
            ContentRoot = "projects/game",
            TargetVersion = "1.22.3"
        });
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliRunner.RunAsync(
            ["describe-package", "--config", configPath, "--package-version", "0.0.1"],
            stdout,
            stderr,
            workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.Contains("## 游戏本体翻译", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("| 游戏版本 | 贡献者 |", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            "| Vintage Story 1.22.3 | GameTranslator (汉化)<br>Bob (汉化) |",
            stdout.ToString(),
            StringComparison.Ordinal);
        Assert.Contains("入包模组翻译数量：1", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("| example | example | examplemod | 未记录 | 1.0.0 |", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            "| GameTranslator | 汉化 | 1 |",
            stdout.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("Other Translator", stdout.ToString());

        var releaseConfig = workspace.CreateConfig("0.0.1");
        releaseConfig.GameTranslation = new GameTranslationConfig { ContentRoot = "projects/game", TargetVersion = "1.22.3" };
        await TranslationPackBuilder.BuildAsync(releaseConfig, workspace.RootPath);
        var releaseStdout = new StringWriter();
        var releaseStderr = new StringWriter();
        var releaseExitCode = await CliRunner.RunAsync(
            ["describe-release", "--config", configPath, "--package-version", "0.0.1", "--release-kind", "release"],
            releaseStdout,
            releaseStderr,
            workspace.RootPath);

        Assert.Equal(0, releaseExitCode);
        Assert.Equal(string.Empty, releaseStderr.ToString());
        Assert.Contains(
            "| 新增 | 游戏本体 | — | 1.22.3 | GameTranslator、Bob |",
            releaseStdout.ToString(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("describe-package")]
    [InlineData("describe-release")]
    public async Task CliRunner_UsesSelectedReadmeWithoutIndex(string command)
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/assets/example/1.0.0/examplemod/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/example/1.0.0/examplemod/README.txt", "Old Author");
        workspace.WriteText("projects/assets/example/2.0.0/examplemod/lang/zh-cn.json", "{}");
        const string linked = "[HansJack](https://vintagestory.top/u/hansjack)";
        workspace.WriteText("projects/assets/example/2.0.0/examplemod/README.txt",
            $"\uFEFF\r\n  HansJack、Alice  \r\n{linked}\r\nalice\r\nGuest\r\n[Alias](https://vintagestory.top/u/hansjack)");
        workspace.WriteText("projects/assets/example/2.0.0/othermod/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/example/2.0.0/othermod/README.txt", "Other | Author");

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("0.0.1"), workspace.RootPath);
        var exitCode = await CliRunner.RunAsync(
            [command, "--config", workspace.WriteConfigFile(), "--package-version", "0.0.1", "--release-kind", "release"],
            stdout, stderr, workspace.RootPath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        if (command == "describe-release")
        {
            Assert.Contains($"| 新增 | examplemod | — | 2.0.0 | {linked}、Alice、Guest |", stdout.ToString());
            Assert.Contains("| 新增 | othermod | — | 2.0.0 | Other \\| Author |", stdout.ToString());
        }
        else
        {
            Assert.Contains($"| example | example | examplemod | {linked} (汉化)<br>Alice (汉化)<br>Guest (汉化) | 2.0.0 |", stdout.ToString());
            Assert.Contains($"| {linked} | 汉化 | 1 |", stdout.ToString());
            Assert.Contains("| Alice | 汉化 | 1 |", stdout.ToString());
        }
        Assert.DoesNotContain("Old Author", stdout.ToString());

        var result = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig(), workspace.RootPath);
        using var archive = ZipFile.OpenRead(result.OutputZipPath);
        Assert.Equal(8, archive.Entries.Count);
        Assert.DoesNotContain(archive.Entries, entry => entry.FullName.EndsWith("README.txt"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \n\t")]
    public void ReadmeWithoutCredits_ReturnsNoContributors(string? readme)
    {
        using var workspace = new TestWorkspace();
        var sourceDirectory = Path.Combine(workspace.RootPath, "projects", "assets", "example", "1.0.0", "examplemod");
        if (readme is not null) workspace.WriteText("projects/assets/example/1.0.0/examplemod/README.txt", readme);
        Assert.Empty(ModMetadataProvider.ReadContributors(sourceDirectory));
    }

    [Fact]
    public async Task Release_UsesActualPackagesAndReportsOnlyChanges()
    {
        using var workspace = new TestWorkspace();
        foreach (var mod in new[] { "unchanged", "content", "version", "credits", "removed" })
        {
            workspace.WriteText($"projects/assets/{mod}/1.0.0/{mod}/lang/zh-cn.json", "{}");
            workspace.WriteText($"projects/assets/{mod}/1.0.0/{mod}/README.txt", "Old Translator");
        }
        var before = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.0"), workspace.RootPath);
        workspace.WriteText("projects/assets/content/1.0.0/content/lang/zh-cn.json", "{\"key\":\"修订\"}");
        workspace.WriteText("projects/assets/version/2.0.0/version/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/version/2.0.0/version/README.txt", "Old Translator");
        workspace.WriteText("projects/assets/credits/1.0.0/credits/README.txt", "New Translator");
        workspace.WriteText("projects/assets/added/1.0.0/added/lang/zh-cn.json", "{}");
        File.Delete(Path.Combine(workspace.RootPath, "projects/assets/removed/1.0.0/removed/lang/zh-cn.json"));
        var after = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.1"), workspace.RootPath);

        // Changes after packing must not leak into release notes or their credits.
        workspace.WriteText("projects/assets/unchanged/1.0.0/unchanged/lang/zh-cn.json", "{\"late\":\"修改\"}");
        workspace.WriteText("projects/assets/credits/1.0.0/credits/README.txt", "Unpacked Translator");
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = await CliRunner.RunAsync(
            ["describe-release", "--config", workspace.WriteConfigFile(), "--package-version", "1.0.1",
                "--release-kind", "release", "--previous-package", before.OutputZipPath],
            stdout, stderr, workspace.RootPath);
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        var notes = stdout.ToString();
        Assert.Contains("对比版本：1.0.0", notes);
        Assert.Contains("| 新增 | added | — | 1.0.0 |", notes);
        Assert.Contains("| 更新 | content | 1.0.0 | 1.0.0 |", notes);
        Assert.Contains("| 更新 | version | 1.0.0 | 2.0.0 |", notes);
        Assert.Contains("| 更新 | credits | 1.0.0 | 1.0.0 | New Translator |", notes);
        Assert.Contains("| 移除 | removed | 1.0.0 | — | Old Translator |", notes);
        Assert.DoesNotContain("unchanged", notes);
        Assert.DoesNotContain("Unpacked Translator", notes);

        var record = PackageHistory.Read(after.OutputZipPath);
        using var zip = ZipFile.OpenRead(after.OutputZipPath);
        foreach (var item in record.Entries)
        {
            using var stream = zip.GetEntry(item.Path)!.Open();
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes);
            Assert.Equal(PackageHistory.Hash(bytes.ToArray()), item.Sha256);
            Assert.DoesNotContain(workspace.RootPath, JsonSerializer.Serialize(item));
        }
    }

    [Fact]
    public async Task Release_UnchangedPackagesHaveNoTable()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/assets/example/1.0.0/example/lang/zh-cn.json", "{}");
        workspace.WriteText("projects/assets/example/1.0.0/example/README.txt", "Alice、Bob");
        var before = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.0"), workspace.RootPath);
        workspace.WriteText("projects/assets/example/1.0.0/example/README.txt", "Bob、Alice");
        var after = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.1"), workspace.RootPath);
        var notes = PackageHistory.FormatChanges(PackageHistory.Read(after.OutputZipPath), PackageHistory.Read(before.OutputZipPath), "release");
        Assert.Contains("本次没有翻译变更", notes);
        Assert.DoesNotContain("|", notes);
    }

    [Fact]
    public void Release_ReportsAddingAProfileToExistingGameCredits()
    {
        var previous = new PackageRecordEntry("assets/game/lang/zh-cn.json", "game", "game", "1.22.3", "abc",
            [new ModContributor("Hansan", "", "Base game localization")], true);
        var current = previous with { Contributors = [new ModContributor("Hansan", "https://vintagestory.top/u/hansan", "汉化")] };
        var before = new PackageRecord(1, "vscnlangpack", "1.0.0", [previous]);
        var after = new PackageRecord(1, "vscnlangpack", "1.0.1", [current]);
        Assert.Contains("| 更新 | 游戏本体 | 1.22.3 | 1.22.3 | [Hansan](https://vintagestory.top/u/hansan) |",
            PackageHistory.FormatChanges(after, before, "release"));
    }

    [Fact]
    public async Task Release_TracksGameTranslationUpdatesAndRemoval()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/game/1.22.3/assets/game/lang/zh-cn.json", "{}");
        var config = workspace.CreateConfig("1.0.0");
        config.GameTranslation = new GameTranslationConfig { ContentRoot = "projects/game", TargetVersion = "1.22.3" };
        var before = await TranslationPackBuilder.BuildAsync(config, workspace.RootPath);
        workspace.WriteText("projects/game/1.22.3/assets/game/lang/zh-cn.json", "{\"key\":\"修订\"}");
        config.PackageVersion = "1.0.1";
        var after = await TranslationPackBuilder.BuildAsync(config, workspace.RootPath);
        var notes = PackageHistory.FormatChanges(PackageHistory.Read(after.OutputZipPath), PackageHistory.Read(before.OutputZipPath), "release");
        Assert.Contains("| 更新 | 游戏本体 | 1.22.3 | 1.22.3 |", notes);
        config.PackageVersion = "1.0.2";
        config.GameTranslation = null;
        var removed = await TranslationPackBuilder.BuildAsync(config, workspace.RootPath);
        notes = PackageHistory.FormatChanges(PackageHistory.Read(removed.OutputZipPath), PackageHistory.Read(after.OutputZipPath), "release");
        Assert.Contains("| 移除 | 游戏本体 | 1.22.3 | — |", notes);
    }

    [Fact]
    public async Task Release_ReadsLegacyZipAndDoesNotTreatUnknownCreditsAsChanges()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/assets/example/1.0.0/example/lang/zh-cn.json", "{}");
        var before = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.0"), workspace.RootPath);
        using (var archive = ZipFile.Open(before.OutputZipPath, ZipArchiveMode.Update))
            archive.GetEntry(PackageHistory.RecordFileName)!.Delete();
        workspace.WriteText("projects/assets/example/1.0.0/example/README.txt", "Translator");
        var after = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.1"), workspace.RootPath);
        var legacy = PackageHistory.Read(before.OutputZipPath);
        Assert.Equal(0, legacy.SchemaVersion);
        var notes = PackageHistory.FormatChanges(PackageHistory.Read(after.OutputZipPath), legacy, "release");
        Assert.Contains("上一版本没有打包记录", notes);
        Assert.Contains("本次没有翻译变更", notes);
        workspace.WriteText("projects/assets/example/1.0.0/example/lang/zh-cn.json", "{\"key\":\"修订\"}");
        var changed = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.2"), workspace.RootPath);
        Assert.Contains("| 更新 | example |", PackageHistory.FormatChanges(PackageHistory.Read(changed.OutputZipPath), legacy, "release"));
    }

    [Fact]
    public async Task Release_RejectsMissingOrInvalidBaseline()
    {
        using var workspace = new TestWorkspace();
        var built = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.0"), workspace.RootPath);
        var stderr = new StringWriter();
        var exitCode = await CliRunner.RunAsync(
            ["describe-release", "--config", workspace.WriteConfigFile(), "--package-version", "1.0.0",
                "--release-kind", "release", "--previous-package", "missing.zip"],
            new StringWriter(), stderr, workspace.RootPath);
        Assert.Equal(1, exitCode);
        Assert.Contains("Package does not exist", stderr.ToString());
        using (var archive = ZipFile.Open(built.OutputZipPath, ZipArchiveMode.Update))
        {
            archive.GetEntry(PackageHistory.RecordFileName)!.Delete();
            using var writer = new StreamWriter(archive.CreateEntry(PackageHistory.RecordFileName).Open());
            writer.Write("{\"schemaVersion\":99}");
        }
        Assert.Throws<PackerException>(() => PackageHistory.Read(built.OutputZipPath));
    }

    [Fact]
    public async Task Release_RejectsRecordThatDoesNotMatchPackedContent()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteText("projects/assets/example/1.0.0/example/lang/zh-cn.json", "{}");
        var built = await TranslationPackBuilder.BuildAsync(workspace.CreateConfig("1.0.0"), workspace.RootPath);
        using (var archive = ZipFile.Open(built.OutputZipPath, ZipArchiveMode.Update))
        {
            archive.GetEntry("assets/example/lang/zh-cn.json")!.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("assets/example/lang/zh-cn.json").Open());
            writer.Write("{\"key\":\"记录外修改\"}");
        }
        Assert.Contains("hash does not match", Assert.Throws<PackerException>(() => PackageHistory.Read(built.OutputZipPath)).Message);
    }

    private sealed class TestWorkspace : IDisposable
    {
        public TestWorkspace()
        {
            RootPath = Path.Combine(Path.GetTempPath(), "vscn-packer-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(RootPath, "projects", "assets"));
            File.WriteAllText(Path.Combine(RootPath, "LICENSE"), "MIT License\n\nCopyright (c) 2026 VSCN Studio Team\n");
        }

        public string RootPath { get; }

        public PackerConfig CreateConfig(string version = "0.0.0") => new() { PackageVersion = version };

        public string WriteConfigFile(GameTranslationConfig? gameTranslation = null)
        {
            var path = Path.Combine(RootPath, "config", "packer", "default.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var config = CreateConfig();
            config.GameTranslation = gameTranslation;
            File.WriteAllText(
                path,
                JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
            return path;
        }

        public void WriteText(string relativePath, string content)
        {
            var path = Path.Combine(RootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }
}
