using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml;
using Windows.ApplicationModel;
using Windows.Management.Deployment;
using WidgetCore;

namespace WidgetHost;

public sealed partial class MainWindow
{
    private readonly CancellationTokenSource updateLifetime = new();

    private async Task WatchReleases(CancellationToken token)
    {
        var package = Package.Current;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || package.IsDevelopmentMode || package.SignatureKind == PackageSignatureKind.Store ||
            package.Id.FamilyName != "WindowsWidgetsWithAI.WidgetHost_qm13sbsk50jee") return;

        var v = package.Id.Version;
        var current = new Version(v.Major, v.Minor, v.Build);
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"WidgetCanvas/{current}");
        using var timer = new PeriodicTimer(TimeSpan.FromHours(8));
        try
        {
            do
            {
                try
                {
                    var release = ReleaseUpdate.Find(await client.GetStringAsync(ReleaseUpdate.Latest, token), current);
                    if (release == null) continue;
                    await StageUpdate(client, release, package.Id, token);
                    Success($"Widget Canvas {release.Version} is ready. Quit Canvas and reopen it to finish updating.");
                    return;
                }
                catch (Exception e) when (!token.IsCancellationRequested && e is HttpRequestException or
                    OperationCanceledException or IOException or InvalidDataException or JsonException or XmlException or
                    UnauthorizedAccessException or COMException or InvalidOperationException or ArgumentException)
                {
                    Trace.TraceWarning("Widget Canvas update check failed: {0} (0x{1:X8})", e.GetType().Name, e.HResult);
                }
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task StageUpdate(HttpClient client, ReleaseUpdate release, PackageId id, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(15));
        var ct = deadline.Token;
        var path = Path.Combine(Path.GetTempPath(), $"WidgetCanvas-{Guid.NewGuid():N}.msixbundle");
        try
        {
            using var response = await client.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != release.Size)
                throw new InvalidDataException("Unexpected update size.");
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    if (file.Position + read > release.Size) throw new InvalidDataException("Update exceeds the expected size.");
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                await Task.Run(() => release.Verify(file, id.Name, id.Publisher), ct);
            }
            ct.ThrowIfCancellationRequested();
            var result = await new PackageManager().AddPackageByUriAsync(new Uri(path),
                new AddPackageOptions { DeferRegistrationWhenPackagesAreInUse = true });
            if (result.ExtendedErrorCode != null) throw new InvalidOperationException("Windows rejected the update.", result.ExtendedErrorCode);
        }
        finally { File.Delete(path); }
    }
}
