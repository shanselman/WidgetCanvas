using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace WidgetCore;

public sealed record ReleaseUpdate(Version Version, Uri Download, long Size, string Sha256)
{
    private const string Repo = "shanselman/WidgetCanvas";
    public const string Latest = $"https://api.github.com/repos/{Repo}/releases/latest";
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private sealed record Release(string TagName, bool Draft, bool Prerelease, Asset[] Assets);
    private sealed record Asset(string Name, string State, string BrowserDownloadUrl, long Size, string Digest);

    public static ReleaseUpdate? Find(string json, Version current)
    {
        var release = JsonSerializer.Deserialize<Release>(json, Options);
        if (release?.TagName is not { Length: > 1 } tag || release.Assets == null)
            throw new InvalidDataException("Incomplete GitHub release metadata.");
        if (release.Draft || release.Prerelease) return null;
        if (tag[0] != 'v' || !Version.TryParse(tag[1..], out var version) || version.Build < 0 ||
            version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException("Not a stable Widget Canvas release tag.");
        if (version <= current) return null;

        string name = $"WidgetCanvas-{tag}.msixbundle";
        string url = $"https://github.com/{Repo}/releases/download/{tag}/{name}";
        var matches = release.Assets.Where(a => a?.Name == name).ToArray();
        if (matches.Length != 1 || matches[0].State != "uploaded" || matches[0].BrowserDownloadUrl != url ||
            matches[0].Size is <= 0 or > 512 * 1024 * 1024 || matches[0].Digest is not { Length: 71 } digest ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest[7..].All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Missing or invalid release bundle.");
        return new(version, new Uri(url), matches[0].Size, digest[7..]);
    }

    // Check identity before passing the file to Windows, which enforces MSIX signature trust.
    public void Verify(Stream stream, string packageName, string publisher)
    {
        stream.Position = 0;
        if (stream.Length != Size || !Convert.ToHexString(SHA256.HashData(stream)).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update doesn't match its GitHub SHA-256 digest.");
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var manifest = zip.GetEntry("AppxMetadata/AppxBundleManifest.xml");
        if (manifest == null || manifest.Length > 65536 || zip.GetEntry("AppxSignature.p7x") == null)
            throw new InvalidDataException("Expected a signed Windows bundle.");
        using var input = manifest.Open();
        var root = XElement.Load(input);
        var identity = root.Element(root.Name.Namespace + "Identity");
        if (root.Name.LocalName != "Bundle" || identity?.Attribute("Name")?.Value != packageName ||
            identity.Attribute("Publisher")?.Value != publisher ||
            !Version.TryParse(identity.Attribute("Version")?.Value, out var found) || found.Revision < 0 ||
            found.ToString(3) != Version.ToString())
            throw new InvalidDataException("Unexpected Windows package name, publisher or version.");
    }
}
