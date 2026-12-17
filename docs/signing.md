# Build and sign Widget Canvas

The [Windows bundle workflow](https://github.com/shanselman/WidgetCanvas/actions/workflows/windows-bundle.yml) makes **one MSIX bundle** for Windows 11 x64 and ARM64. Windows selects the native package. Each payload includes .NET, the Windows App SDK and the Visual C++ runtime DLLs used by the Adaptive Cards renderer. Pages links to the latest stable release. The optional unsigned x64 ZIP from `.\scripts\Build-Download.ps1` stays in `artifacts\developer`, outside Pages.

## Release a version

Push an annotated `vMAJOR.MINOR.PATCH` tag on a commit already on `main`. For example, **only when ready to publish**:

```powershell
git tag -a v1.3.0 -m "Widget Canvas v1.3.0"
git push origin v1.3.0
```

The repository owner's tag starts a full-history GitVersion build. It tests, builds and signs both native executables, signs and verifies one MSIX bundle, then publishes `WidgetCanvas-v1.3.0.msixbundle` and its `.sha256` alongside generated release notes. Tags like `v1.3.0-rc.1` produce prereleases rather than replacing the latest stable release. Do not move published tags.

Pushes to `main` check packaging without signing. Manual runs from `main` sign an Actions artifact **without** creating a release. Only the tag job has permission to publish; it checks the artifact hash and tag commit again before creating the release. The website is deployed separately.

## Signing setup

Set `AZURE_TENANT_ID`, `AZURE_CLIENT_ID` and `AZURE_CLIENT_SECRET` in the repository's Actions secrets. Use `gh secret set NAME -R shanselman/WidgetCanvas` at a private terminal, once per name. The service principal needs the Artifact Signing Certificate Profile Signer role on the configured public-trust profile. The signing action uses its environment credentials directly; it does not need a subscription ID, PFX or certificate installation.

For `AZURE_CLIENT_SECRET`, use the **value**, not the secret ID, from the same app registration as `AZURE_CLIENT_ID`. `AADSTS7000215` means the value is invalid. `AADSTS7000222` means it has expired: create a new secret on that registration. Update the repository secret privately, then rerun the failed jobs on the original tag. There is no need to retag.

For a signing rehearsal, the repository owner selects **Run workflow** on **main**, or runs:

```powershell
gh workflow run windows-bundle.yml -R shanselman/WidgetCanvas --ref main
```

The workflow signs the staged app executable for each architecture with the existing WindowsEdgeLight profile. Both signatures must be valid and timestamped. Only the staged manifests receive the exact certificate subject as publisher. MakeAppx builds the two MSIX files, then bundles them. Microsoft Artifact Signing signs the outer bundle, which covers both inner packages. SignTool verifies trust and timestamp, and the workflow checks the architecture, publisher and version before uploading the `.msixbundle` artifact. Its SHA-256 appears in the run summary.

Use a **new run** for a changed build. GitVersion supplies the first three fields of the package version. Windows requires a numeric fourth field, so the workflow uses the run number to order builds and prereleases of the same version. Assembly and file versions use `major.minor.patch.0`; the product version preserves the release label. The checked-in development manifest is not modified.

Keep the publisher and identity stable for future signed updates. The development publisher differs from the production signer, so the unsigned preview is **not** an in-place upgrade. Export any widgets you want to keep before switching. Local addresses and sharing preferences do not transfer.

## Automatic updates

Starting with v0.3.0 the desktop host checks GitHub's latest stable release on launch and every eight hours while open. Only the signed production package family participates, not development registrations, test certificates, Store installs or the Win+W provider process. Keep the versioned asset name, SHA-256 digest, package family and publisher stable. Older builds require a one-time manual update.

The app rejects draft, prerelease, same-version and older builds. It checks the exact release URL, download size, SHA-256, bundle identity and version. Windows validates the signature and stages the upgrade without closing widgets. Quit Canvas and reopen it to finish. There is no external update service or forced shutdown.

Before announcing a download, test the actual signed artifact on Windows 11 x64 and ARM64 without Developer Mode or additional runtimes. Check native launch, an imported sample, a timer, image rendering, and Win+W. Device policy can still restrict installation; a new app may show a reputation prompt.

## Local unsigned build

Use a Windows machine with PowerShell 7, .NET 11 SDK, Node 22+ for the example catalog, the Windows SDK and Visual Studio C++ redistributable files for both target architectures. Start with no `artifacts\msix` directory; move any previous output out of the way.

```powershell
dotnet tool restore
.\scripts\Build-Bundle.ps1
```

This produces a local `*-unsigned.msixbundle` and checksum for inspection only. It never connects to Azure. The script checks the actual machine types of the binaries, verifies the merged WinUI theme resources in `resources.pri`, and rejects manifests that still require an external framework. Putting the framework PRI beside the executable alone causes a XAML load failure on a clean PC. The ARM64 version of the native renderer does not import the x64-only `vcruntime140_1.dll`. Do not publish the unsigned build as a consumer installer.
