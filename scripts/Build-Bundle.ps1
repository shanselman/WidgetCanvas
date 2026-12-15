#Requires -Version 7.2
param(
    [ValidateSet('Prepare','Pack','Verify')][string]$Step,
    [switch]$Signed,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$')][string]$BuildVersion,
    [ValidateRange(0,65535)][int]$Revision = 0
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path $root 'artifacts\msix'
$architectures = @('x64','arm64')
$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -File |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw 'The Windows SDK is required for MakeAppx and SignTool.' }
$signtool = Join-Path $sdk.DirectoryName 'signtool.exe'
$source = [xml](Get-Content -LiteralPath "$root\src\WidgetHost\Package.appxmanifest" -Raw)
if (!$BuildVersion) { $BuildVersion = & "$PSScriptRoot\Get-BuildVersion.ps1" }
$core = ($BuildVersion -split '-', 2)[0]
$version = "$core.$Revision"
$suffix = if ($Signed) { '' } else { '-unsigned' }
$bundle = Join-Path $work "WidgetCanvas-v$BuildVersion$suffix.msixbundle"

function Confirm-Signature([string]$Path) {
    & $signtool verify /pa /all /tw /q $Path | Out-Host
    if ($LASTEXITCODE) { throw "Signature or timestamp verification failed: $Path" }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate) {
        throw "No trusted, timestamped signature: $Path"
    }
    return $signature.SignerCertificate.Subject
}

function Confirm-Layout([string]$Layout, [string]$Arch) {
    $manifest = [xml](Get-Content -LiteralPath "$Layout\AppxManifest.xml" -Raw)
    if ($manifest.Package.Identity.ProcessorArchitecture -ne $Arch -or
        $manifest.Package.Identity.Name -ne $source.Package.Identity.Name -or
        $manifest.Package.Dependencies.PackageDependency) {
        throw "Expected a self-contained $Arch app without external framework dependencies."
    }
    foreach ($appFile in 'WidgetHost.exe','WidgetHost.dll','WidgetCore.dll') {
        if ((Get-Item -LiteralPath "$Layout\$appFile").VersionInfo.FileVersion -ne "$core.0") {
            throw "$Arch $appFile does not match the GitVersion build."
        }
    }
    # A loose WinUI PRI beside the EXE is not sufficient for packaged ms-appx resource lookup.
    $index = Join-Path $work "resources-$Arch.xml"
    & (Join-Path $sdk.DirectoryName 'makepri.exe') dump /if "$Layout\resources.pri" /of $index /o | Out-Null
    if ($LASTEXITCODE -or !(Select-String -LiteralPath $index -SimpleMatch 'Files/Microsoft.UI.Xaml/Themes/themeresources.xbf' -Quiet)) {
        throw "The $Arch package is missing WinUI theme resources in resources.pri."
    }
    $machine = if ($Arch -eq 'arm64') { 0xAA64 } else { 0x8664 }
    $native = @('WidgetHost.exe','coreclr.dll','Microsoft.WindowsAppRuntime.dll','Microsoft.UI.Xaml.dll',
        'Microsoft.Windows.Widgets.dll','AdaptiveCards.ObjectModel.WinUI3.dll','AdaptiveCards.Rendering.WinUI3.dll',
        'msvcp140.dll','vcruntime140.dll')
    if ($Arch -eq 'x64') { $native += 'vcruntime140_1.dll' }
    foreach ($file in $native) {
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $Layout $file)))
        try {
            $reader.BaseStream.Position = 60
            $reader.BaseStream.Position = $reader.ReadInt32() + 4
            if ($reader.ReadUInt16() -ne $machine) { throw "Wrong architecture: $Arch\$file" }
        } finally { $reader.Dispose() }
    }
}

if (!$Step -or $Step -eq 'Prepare') {
    if (Test-Path -LiteralPath $work) {
        throw "Move the previous artifacts\msix folder before starting a new build."
    }
    foreach ($arch in $architectures) {
        & "$PSScriptRoot\Build-Download.ps1" -BundleArchitecture $arch -BuildVersion $BuildVersion
        Confirm-Layout "$work\layout\$arch" $arch
    }
    if ($Step) { return }
}

if (!$Step -or $Step -eq 'Pack') {
    $packages = New-Item -ItemType Directory -Path "$work\packages"
    $publisher = $null
    foreach ($arch in $architectures) {
        $layout = Join-Path $work "layout\$arch"
        Confirm-Layout $layout $arch
        $manifestPath = Join-Path $layout 'AppxManifest.xml'
        $manifest = [xml](Get-Content -LiteralPath $manifestPath -Raw)
        if ($Signed) {
            # A package publisher is the exact X.500 subject, not the Azure profile name.
            $subject = Confirm-Signature "$layout\WidgetHost.exe"
            if (!$subject -or ($publisher -and $publisher -cne $subject)) { throw 'Signers must match across architectures.' }
            $publisher = $subject
            $manifest.Package.Identity.Publisher = $publisher
        }
        $manifest.Package.Identity.Version = $version
        $manifest.Save($manifestPath)
        & $sdk.FullName pack /d $layout /p "$packages\WidgetCanvas-$arch.msix" /h SHA256 /no | Select-Object -Last 8
        if ($LASTEXITCODE) { throw "MakeAppx pack failed for $arch." }
    }
    & $sdk.FullName bundle /d $packages.FullName /p $bundle /bv $version /no | Select-Object -Last 8
    if ($LASTEXITCODE) { throw 'MakeAppx bundle failed.' }
    if ($env:GITHUB_OUTPUT) { "bundle=$bundle" >> $env:GITHUB_OUTPUT }
    if ($Step) { return }
}

if ($Signed) { $publisher = Confirm-Signature $bundle }
$zip = [IO.Compression.ZipFile]::OpenRead($bundle)
try {
    $stream = [IO.StreamReader]::new($zip.GetEntry('AppxMetadata/AppxBundleManifest.xml').Open())
    try { $manifest = [xml]$stream.ReadToEnd() } finally { $stream.Dispose() }
    $packages = $manifest.Bundle.Packages.Package
    if ($manifest.Bundle.Identity.Version -ne $version -or $packages.Count -ne 2 -or
        ($Signed -and $manifest.Bundle.Identity.Publisher -cne $publisher)) {
        throw 'Bundle version, publisher or package count is incorrect.'
    }
    foreach ($arch in $architectures) {
        $item = $packages | Where-Object Architecture -eq $arch
        if (!$item -or $item.Version -ne $version -or $item.Type -ne 'application' -or !$zip.GetEntry($item.FileName)) {
            throw "Missing $arch application in the bundle."
        }
    }
} finally { $zip.Dispose() }
$hash = (Get-FileHash -LiteralPath $bundle).Hash.ToLowerInvariant()
if ($env:GITHUB_OUTPUT) { "sha256=$hash" >> $env:GITHUB_OUTPUT }
"$hash  $(Split-Path $bundle -Leaf)" | Set-Content -LiteralPath "$bundle.sha256" -Encoding ascii
Write-Output "Verified x64 + ARM64: $bundle ($hash)"
