using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Vintagestory.API.Config;
using VscnLanguagePackUpdater;
using Xunit;

namespace Updater.Tests;

public sealed class ModDbUpdaterTests
{
    private const string MainFile = "https://moddbcdn.vintagestory.at/storage.zip?dl=1";
    private const string Metadata = """
        {"statuscode":"200","mod":{"releases":[
          {"modidstr":"vscnlangpack","modversion":"26.11.9","mainfile":"https://mods.vintagestory.at/older.zip"},
          {"modidstr":"vscnlangpack","modversion":"26.11.10","filename":"中文 包.zip","fileid":501,"releaseid":101,
           "mainfile":"https://moddbcdn.vintagestory.at/storage.zip?dl=1"},
          {"modidstr":"vscnlangpack","modversion":"26.11.10-pre.2","mainfile":"https://mods.vintagestory.at/pre.zip"},
          {"modidstr":"anothermod","modversion":"30.0.0","mainfile":"https://mods.vintagestory.at/other.zip"},
          {"modidstr":"vscnlangpack","modversion":"30.0.0","mainfile":"https://example.org/foreign.zip"},
          {"modidstr":"vscnlangpack","modversion":"999999999999.0.0","mainfile":"https://mods.vintagestory.at/huge.zip"}
        ]}}
        """;

    [Fact]
    public async Task SelectsNewestOfficialLanguagePackAndBuildsFileIdRoute()
    {
        using var client = new ModDbReleaseClient(TimeSpan.FromSeconds(5), new Handler(uri =>
        {
            Assert.Equal("https://mods.vintagestory.at/api/mod/vscnlangpack", uri.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Metadata) };
        }));
        var release = await client.GetLatestReleaseAsync(ManagedMod.LanguagePack, default);
        Assert.Equal("26.11.10", release.Version.ToString());
        Assert.Equal(MainFile, release.MainFile.AbsoluteUri);
        Assert.Null(release.GetCdnDownloadUri(new UpdaterConfig().GetDownloadCdnOrigin()));
        var origin = new UpdaterConfig { DownloadCdnHost = "cdn.example.com:8443" }.GetDownloadCdnOrigin();
        Assert.Equal("https://cdn.example.com:8443/download/501/%E4%B8%AD%E6%96%87%20%E5%8C%85.zip",
            release.GetCdnDownloadUri(origin)?.AbsoluteUri);
        Assert.Null((release with { FileId = 0 }).GetCdnDownloadUri(origin));
        var route = release with { MainFile = new Uri("https://mods.vintagestory.at/download/502?dl=1#file"), FileId = 0 };
        Assert.Equal("https://cdn.example.com:8443/download/502?dl=1#file", route.GetCdnDownloadUri(origin)?.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://cdn.example.com")]
    [InlineData("https://user@cdn.example.com")]
    [InlineData("https://cdn.example.com/path")]
    [InlineData("https://cdn.example.com?query=1")]
    [InlineData("https://cdn.example.com:99999")]
    [InlineData("cdn.example.com.")]
    public void InvalidOrEmptyCdnUsesOfficialDownload(string value) =>
        Assert.Null(new UpdaterConfig { DownloadCdnHost = value }.GetDownloadCdnOrigin());

    [Fact]
    public void ModDbErrorOrEmptyReleaseListReportsFailure()
    {
        foreach (var payload in new[] { """{"statuscode":"404"}""", """{"statuscode":200,"mod":{"releases":[]}}""" })
        {
            using var json = JsonDocument.Parse(payload);
            Assert.Throws<InvalidDataException>(() => ModDbRelease.SelectLatest(json.RootElement, ManagedMod.LanguagePack));
        }
    }

    [Theory]
    [InlineData("success")]
    [InlineData("wrong-version")]
    [InlineData("invalid-zip")]
    [InlineData("untrusted-redirect")]
    [InlineData("http-error")]
    [InlineData("disabled")]
    public async Task DownloadsAndValidatesPackageWithOfficialFallback(string cdnResult)
    {
        using var mods = new ModsDirectory();
        using var json = JsonDocument.Parse(Metadata);
        var release = ModDbRelease.SelectLatest(json.RootElement, ManagedMod.LanguagePack);
        var officialBytes = MakePack("26.11.10");
        var requests = new List<Uri>();
        using var client = new ModDbReleaseClient(TimeSpan.FromSeconds(5), new Handler(uri =>
        {
            requests.Add(uri);
            if (uri.AbsoluteUri == MainFile) return Bytes(officialBytes);
            Assert.Equal("cdn.example.com", uri.Host);
            return cdnResult switch
            {
                "success" => Bytes(officialBytes),
                "wrong-version" => Bytes(MakePack("1.0.0")),
                "invalid-zip" => Bytes("not a ZIP"u8.ToArray()),
                "untrusted-redirect" => new HttpResponseMessage(HttpStatusCode.Redirect)
                    { Headers = { Location = new Uri("https://example.org/redirect.zip") } },
                _ => new HttpResponseMessage(HttpStatusCode.BadGateway)
            };
        }));

        var config = new UpdaterConfig { DownloadCdnHost = cdnResult == "disabled" ? "" : "cdn.example.com" };
        var warnings = new List<string>();
        var path = Path.Combine(GamePaths.DataPathMods, "test.download");
        var used = await client.DownloadPackageAsync(release, config.GetDownloadCdnOrigin(), path, warnings.Add, default);
        Assert.Equal(officialBytes, File.ReadAllBytes(path));
        Assert.Equal(cdnResult == "success" ? "cdn.example.com" : "moddbcdn.vintagestory.at", used.Host);
        var expectedRequests = cdnResult is "success" or "disabled" ? 1 : 2;
        Assert.Equal(expectedRequests, requests.Count);
        Assert.Equal(expectedRequests - 1, warnings.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdatesRenamedPackagesInTheirRealDirectoryAndKeepsOtherIds(bool installUpdater)
    {
        using var mods = new ModsDirectory();
        var config = new UpdaterConfig { AssetFilePrefix = "VintageStory-Chinese-Language-Package-" };
        config.Normalize();
        Assert.Equal("中文社区汉化包-", config.AssetFilePrefix);
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        var other = installUpdater ? ManagedMod.LanguagePack : ManagedMod.Updater;
        var custom = Directory.CreateDirectory(Path.Combine(GamePaths.DataPath, "custom")).FullName;
        var previous = Path.Combine(custom, "任意名称.zip");
        File.WriteAllBytes(previous, MakePack("1.0.0", target));
        var unrelated = Path.Combine(custom, target.Name + "-0.0.1.zip");
        File.WriteAllBytes(unrelated, MakePack("0.0.1", other));
        using var json = JsonDocument.Parse(Metadata.Replace("vscnlangpack", target.Id));
        var release = ModDbRelease.SelectLatest(json.RootElement, target);
        using var client = new ModDbReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => Bytes(MakePack("26.11.10", target))));
        await CompanionUpdateModSystem.UpdatePackageAsync(client, release, config, [GamePaths.DataPathMods],
            previous, InstalledPackage.TryRead(previous, target)!.Version, Assert.Fail, default);
        Assert.False(File.Exists(previous));
        Assert.True(File.Exists(unrelated));
        Assert.Equal("26.11.10", InstalledPackage.TryRead(Path.Combine(custom, target.Name + "-26.11.10.zip"), target)?.Version.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallsMissingCompanionInDefaultMods(bool installUpdater)
    {
        using var mods = new ModsDirectory();
        var target = installUpdater ? ManagedMod.Updater : ManagedMod.LanguagePack;
        using var json = JsonDocument.Parse(Metadata.Replace("vscnlangpack", target.Id));
        var release = ModDbRelease.SelectLatest(json.RootElement, target);
        using var client = new ModDbReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => Bytes(MakePack("26.11.10", target))));
        await CompanionUpdateModSystem.UpdatePackageAsync(client, release, new(), [GamePaths.DataPathMods], null, null, Assert.Fail, default);
        var installed = Assert.Single(InstalledPackage.Find(target, [GamePaths.DataPathMods]));
        Assert.Equal("26.11.10", installed.Version.ToString());
    }

    private static HttpResponseMessage Bytes(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedDownloadOrFilenameCollisionPreservesTheOldPackage(bool collision)
    {
        using var mods = new ModsDirectory();
        var target = ManagedMod.LanguagePack;
        using var json = JsonDocument.Parse(Metadata);
        var release = ModDbRelease.SelectLatest(json.RootElement, target);
        var oldFile = Path.Combine(GamePaths.DataPathMods, "my-pack.zip");
        var oldBytes = MakePack("1.0.0");
        File.WriteAllBytes(oldFile, oldBytes);
        var otherFile = Path.Combine(GamePaths.DataPathMods, target.Name + "-26.11.10.zip");
        if (collision) File.WriteAllBytes(otherFile, MakePack("1.2.3", ManagedMod.Updater));
        var payload = collision ? MakePack("26.11.10") : MakePack("26.11.10", ManagedMod.Updater);
        using var client = new ModDbReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => Bytes(payload)));
        var error = await Record.ExceptionAsync(() => CompanionUpdateModSystem.UpdatePackageAsync(client, release, new(),
            [GamePaths.DataPathMods], oldFile, InstalledPackage.TryRead(oldFile, target)!.Version, Assert.Fail, default));
        Assert.NotNull(error);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldFile));
        if (collision) Assert.NotNull(InstalledPackage.TryRead(otherFile, ManagedMod.Updater));
        Assert.Empty(Directory.EnumerateFiles(GamePaths.DataPathMods, "*.download"));
    }

    [Fact]
    public async Task KeepsPendingNewerVersionAndRemovesLoadedOlderZipWithoutDownloading()
    {
        using var mods = new ModsDirectory();
        var target = ManagedMod.LanguagePack;
        var old = Path.Combine(GamePaths.DataPathMods, "old.zip");
        var pending = Path.Combine(GamePaths.DataPathMods, "renamed.zip");
        File.WriteAllBytes(old, MakePack("1.0.0"));
        File.WriteAllBytes(pending, MakePack("26.11.11"));
        using var json = JsonDocument.Parse(Metadata);
        var release = ModDbRelease.SelectLatest(json.RootElement, target);
        using var client = new ModDbReleaseClient(TimeSpan.FromSeconds(5), new Handler(_ => throw new Exception("Unexpected download")));
        var status = await CompanionUpdateModSystem.UpdatePackageAsync(client, release, new(), [GamePaths.DataPathMods],
            old, InstalledPackage.TryRead(old, target)!.Version, Assert.Fail, default);
        Assert.Contains("26.11.11", status);
        Assert.True(File.Exists(pending));
        Assert.False(File.Exists(old));
    }

    private static byte[] MakePack(string version, ManagedMod? target = null)
    {
        target ??= ManagedMod.LanguagePack;
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("modicon.png");
            using (var executable = zip.CreateEntry(target.AssemblyName + ".dll").Open()) executable.WriteByte(1);
            using var info = zip.CreateEntry("modinfo.json").Open();
            JsonSerializer.Serialize(info, new { type = "code", modid = target.Id, version });
        }
        return stream.ToArray();
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request.RequestUri!));
    }

    private sealed class ModsDirectory : IDisposable
    {
        private readonly string original = GamePaths.DataPath;
        private readonly DirectoryInfo temporary = Directory.CreateTempSubdirectory("vscn-updater-tests-");

        public ModsDirectory()
        {
            GamePaths.DataPath = temporary.FullName;
            Directory.CreateDirectory(GamePaths.DataPathMods);
        }

        public void Dispose()
        {
            GamePaths.DataPath = original;
            temporary.Delete(recursive: true);
        }
    }
}
