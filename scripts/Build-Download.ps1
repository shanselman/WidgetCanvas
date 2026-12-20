#Requires -Version 7.2
param(
    [switch]$NoBuild,
    [ValidateSet('x64', 'arm64')][string]$BundleArchitecture,
    [string]$BuildVersion
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\WidgetHost\WidgetHost.csproj'
$arch = if ($BundleArchitecture) { $BundleArchitecture.ToLowerInvariant() } else { 'x64' }
$platform = if ($arch -eq 'arm64') { 'ARM64' } else { 'x64' }
if (!$NoBuild) {
    $localSdk = [bool]$BundleArchitecture
    $properties = @()
    if ($BuildVersion) {
        $assemblyVersion = ($BuildVersion -split '-', 2)[0] + '.0'
        $properties = @("-p:Version=$BuildVersion", "-p:AssemblyVersion=$assemblyVersion",
            "-p:FileVersion=$assemblyVersion", "-p:InformationalVersion=$BuildVersion")
    }
    dotnet build $project -c Release -r "win-$arch" "-p:Platform=$platform" -p:SelfContained=true `
        "-p:WindowsAppSDKSelfContained=$localSdk" @properties -v minimal
    if ($LASTEXITCODE) { throw 'Release build failed.' }
}

$dir = Join-Path $root "src\WidgetHost\bin\$platform\Release\net11.0-windows10.0.26100.0\win-$arch"
$recipe = [xml](Get-Content -LiteralPath "$dir\WidgetHost.build.appxrecipe" -Raw)
$assets = Get-Content "$root\src\WidgetHost\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$runtime = $assets.libraries.Values | Where-Object { $_.path -like 'microsoft.windowsappsdk.runtime/*' } | Select-Object -First 1
$runtimeRoot = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $runtime.path } |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$runtimeRoot) { throw 'The Windows App Runtime package is missing.' }

# Use the build's packaging list, never the entire bin directory or the machine-specific recipe itself.
$files = @{}
$noticeRoots = @{}
foreach ($item in $recipe.SelectNodes('//*[local-name()="AppXManifest" or local-name()="AppxPackagedFile"]')) {
    $name = $item.PackagePath.Replace('\','/')
    if ($name -match '\.(pdb|pfx|appxrecipe|cer|dev\.json|local\.json)$') { continue }
    if ($name -match '(^/|:|\.\.)' -or $files.ContainsKey($name)) { throw "Unexpected package entry: $name" }
    $files[$name] = $item.Include
    foreach ($base in $assets.packageFolders.Keys) {
        if ($item.Include.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) {
            $parts = $item.Include.Substring($base.Length).TrimStart('\').Split('\')
            $noticeRoots[$parts[0]] = Join-Path $base $parts[0] $parts[1]
        }
    }
}
$noticeRoots['microsoft.windowsappsdk.runtime'] = $runtimeRoot
foreach ($package in $noticeRoots.GetEnumerator()) {
    foreach ($notice in Get-ChildItem -LiteralPath $package.Value -File -Filter '*.txt') {
        if ($notice.Name -match 'license|notice|eula') {
            $files["Notices/$($package.Key)/$($notice.Name)"] = $notice.FullName
        }
    }
}
$illustrations = Get-Content -LiteralPath "$root\site\science.json" -Raw | ConvertFrom-Json |
    ForEach-Object { "Assets/Science/$($_.topic).png" }
$classics = Get-Content -LiteralPath "$root\site\classics.json" -Raw | ConvertFrom-Json |
    ForEach-Object { "Assets/Classics/$($_.key).png" }
foreach ($name in @('WidgetHost.exe','WidgetHost.dll','WidgetCore.dll','AppxManifest.xml','resources.pri','coreclr.dll',
    'AdaptiveCards.Rendering.WinUI3.dll','AdaptiveCards.ObjectModel.WinUI3.dll','Assets/Map.png',
    'Assets/Examples.json','THIRD-PARTY-NOTICES.txt') + $illustrations + $classics) {
    if (!$files.ContainsKey($name)) { throw "Missing required file: $name" }
}
if ($BundleArchitecture) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Redist.14.Latest -property installationPath
    if (!$vs) { throw 'Visual Studio C++ redistributable files are required to build the bundle.' }
    $crt = Get-ChildItem "$vs\VC\Redist\MSVC\*\$arch\Microsoft.VC*.CRT" -Directory |
        Sort-Object { [version]$_.Parent.Parent.Name } -Descending | Select-Object -First 1
    if (!$crt) { throw "Missing $arch Visual C++ redistributable files." }
    # The ARM64 renderer imports vcruntime140.dll only. Its redist folder also includes an x64 compatibility DLL.
    $native = @('msvcp140.dll','vcruntime140.dll')
    if ($arch -eq 'x64') { $native += 'vcruntime140_1.dll' }
    foreach ($name in $native) { $files[$name] = Join-Path $crt.FullName $name }
    $layout = Join-Path $root "artifacts\msix\layout\$arch"
    if (Test-Path -LiteralPath $layout) { throw "Build into a fresh layout. Move the existing $layout first." }
    foreach ($entry in $files.GetEnumerator()) {
        $target = Join-Path $layout $entry.Key
        [void][IO.Directory]::CreateDirectory((Split-Path $target))
        [IO.File]::Copy($entry.Value, $target)
    }
    Write-Output "Staged $($files.Count) files for $arch."
    return
}

$output = New-Item -ItemType Directory -Path "$root\artifacts\developer" -Force
$path = Join-Path $output.FullName 'WidgetCanvas-win-x64.zip'
$msix = Join-Path $runtimeRoot 'tools\MSIX\win10-x64\Microsoft.WindowsAppRuntime.2.msix'
if (!(Test-Path -LiteralPath $msix)) { throw 'The official x64 Windows App Runtime dependency is missing.' }
$files['INSTALL.txt'] = "$root\docs\developer-zip.txt"
$files['Dependencies/Microsoft.WindowsAppRuntime.2.msix'] = $msix
if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
$zip = [IO.Compression.ZipFile]::Open($path, 'Create')
try {
    foreach ($entry in $files.GetEnumerator()) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key, 'Optimal')
    }
} finally { $zip.Dispose() }
$hash = (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()
"$hash  WidgetCanvas-win-x64.zip" | Set-Content -LiteralPath "$path.sha256" -Encoding ascii
Write-Output "Created $path ($($files.Count) files, SHA256 $hash)"
