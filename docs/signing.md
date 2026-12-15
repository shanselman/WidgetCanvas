# Build and sign Widget Canvas

The [Windows bundle workflow](https://github.com/shanselman/WidgetCanvas/actions/workflows/windows-bundle.yml) makes **one MSIX bundle** for Windows 11 x64 and ARM64. Windows selects the native package. Each payload includes .NET, the Windows App SDK and the Visual C++ runtime DLLs used by the Adaptive Cards renderer. The developer ZIP and GitHub Pages workflow are separate.

## Maintainer quick start

Set `AZURE_TENANT_ID`, `AZURE_CLIENT_ID` and `AZURE_CLIENT_SECRET` in the repository's Actions secrets. Use `gh secret set NAME -R shanselman/WidgetCanvas` at a private terminal, once per name. The service principal needs the Artifact Signing Certificate Profile Signer role on the configured public-trust profile. The signing action uses its environment credentials directly; it does not need a subscription ID, PFX or certificate installation.

Pushes run only the unsigned packaging check. To sign, the repository owner selects **Run workflow** on **main**, or runs:

```powershell
gh workflow run windows-bundle.yml -R shanselman/WidgetCanvas --ref main
```

The workflow signs the staged app executable for each architecture with the existing WindowsEdgeLight profile. Both signatures must be valid and timestamped. Only the staged manifests receive the exact certificate subject as publisher. MakeAppx builds the two MSIX files, then bundles them. Microsoft Artifact Signing signs the outer bundle, which covers both inner packages. SignTool verifies trust and timestamp, and the workflow checks the architecture, publisher and version before uploading the `.msixbundle` artifact. Its SHA-256 appears in the run summary. There is no automatic release or change to the website.

Use a **new run** for a changed build. The first three version fields come from `Package.appxmanifest`; the fourth is the workflow run number. Keep the publisher and identity stable for future signed updates. The development publisher differs from the production signer, so the unsigned preview is **not** an in-place upgrade. Export any widgets you want to keep before switching. Local addresses and sharing preferences do not transfer.

Before announcing a download, test the actual signed artifact on Windows 11 x64 and ARM64 without Developer Mode or additional runtimes. Check native launch, an imported sample, a timer, image rendering, and Win+W. Device policy can still restrict installation; a new app may show a reputation prompt.

## Local unsigned build

Use a Windows machine with PowerShell 7, .NET 11 SDK, the Windows SDK and Visual Studio C++ redistributable files for both target architectures. Start with no `artifacts\msix` directory; move any previous output out of the way.

```powershell
.\scripts\Build-Bundle.ps1
```

This produces a local `*-unsigned.msixbundle` and checksum for inspection only. It never connects to Azure. The script checks the actual machine types of the binaries, verifies the merged WinUI theme resources in `resources.pri`, and rejects manifests that still require an external framework. Putting the framework PRI beside the executable alone causes a XAML load failure on a clean PC. The ARM64 version of the native renderer does not import the x64-only `vcruntime140_1.dll`. Do not publish the unsigned build as a consumer installer.
