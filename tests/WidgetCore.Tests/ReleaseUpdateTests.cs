using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using WidgetCore;

namespace WidgetCore.Tests;

public class ReleaseUpdateTests
{
    private const string Url = "https://github.com/shanselman/WidgetCanvas/releases/download/v0.4.0/WidgetCanvas-v0.4.0.msixbundle";
    private static readonly Version Current = new(0, 3, 0);

    private static string Metadata(string url = Url, bool prerelease = false, bool draft = false) => JsonSerializer.Serialize(new
    {
        tag_name = "v0.4.0", draft, prerelease,
        assets = new[] { new { name = "WidgetCanvas-v0.4.0.msixbundle", state = "uploaded",
            browser_download_url = url, size = 23456789, digest = "sha256:" + new string('a', 64) } }
    });

    [Fact]
    public void OnlyNewerStableOfficialBundlesAreCandidates()
    {
        Assert.Equal(new Uri(Url), ReleaseUpdate.Find(Metadata(), Current)!.Download);
        Assert.Null(ReleaseUpdate.Find(Metadata(), new Version(0, 4, 0, 9)));
        Assert.Null(ReleaseUpdate.Find(Metadata(), new Version(1, 0, 0)));
        Assert.Null(ReleaseUpdate.Find(Metadata(prerelease: true), Current));
        Assert.Null(ReleaseUpdate.Find(Metadata(draft: true), Current));
        Assert.Throws<InvalidDataException>(() => ReleaseUpdate.Find(Metadata(Url.Replace("github.com", "example.org")), Current));
        Assert.Throws<InvalidDataException>(() => ReleaseUpdate.Find(Metadata().Replace("sha256:", "md5:"), Current));
    }

    [Fact]
    public void DigestNamePublisherAndVersionMustMatchBeforeWindowsDeployment()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("AppxSignature.p7x");
            using var writer = new StreamWriter(zip.CreateEntry("AppxMetadata/AppxBundleManifest.xml").Open());
            writer.Write("""<Bundle xmlns="urn:test"><Identity Name="App" Publisher="CN=Test" Version="0.4.0.12"/></Bundle>""");
        }
        var update = ReleaseUpdate.Find(Metadata(), Current)! with
        {
            Size = stream.Length, Sha256 = Convert.ToHexString(SHA256.HashData(stream.ToArray()))
        };
        update.Verify(stream, "App", "CN=Test");
        Assert.Throws<InvalidDataException>(() => update.Verify(stream, "Other", "CN=Test"));
        Assert.Throws<InvalidDataException>(() => update.Verify(stream, "App", "CN=Other"));
        Assert.Throws<InvalidDataException>(() => (update with { Version = new Version(1, 0, 0) }).Verify(stream, "App", "CN=Test"));
        stream.Position = 0;
        stream.WriteByte(0);
        Assert.Throws<InvalidDataException>(() => update.Verify(stream, "App", "CN=Test"));
    }
}
