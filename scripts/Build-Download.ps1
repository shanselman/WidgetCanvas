#Requires -Version 7.2
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\WidgetHost\WidgetHost.csproj'
if (!$NoBuild) {
    dotnet build $project -c Release -r win-x64 -p:Platform=x64 -p:SelfContained=true -v minimal
    if ($LASTEXITCODE) { throw 'Release build failed.' }
}

$dir = Join-Path $root 'src\WidgetHost\bin\x64\Release\net11.0-windows10.0.26100.0\win-x64'
$recipe = [xml](Get-Content -LiteralPath "$dir\WidgetHost.build.appxrecipe" -Raw)
$output = New-Item -ItemType Directory -Path "$root\artifacts\pages" -Force
$path = Join-Path $output.FullName 'WidgetCanvas-win-x64.zip'
$assets = Get-Content "$root\src\WidgetHost\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$runtime = $assets.libraries.Values | Where-Object { $_.path -like 'microsoft.windowsappsdk.runtime/*' } | Select-Object -First 1
$msix = $assets.packageFolders.Keys | ForEach-Object {
    Join-Path $_ "$($runtime.path)\tools\MSIX\win10-x64\Microsoft.WindowsAppRuntime.2.msix"
} | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$msix) { throw 'The official x64 Windows App Runtime dependency is missing.' }

# Use the build's packaging list, never the entire bin directory or the machine-specific recipe itself.
$files = @{'INSTALL.txt' = "$root\site\INSTALL.txt"; 'Dependencies/Microsoft.WindowsAppRuntime.2.msix' = $msix}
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
$noticeRoots['microsoft.windowsappsdk.runtime'] = (Get-Item $msix).Directory.Parent.Parent.Parent.FullName
foreach ($package in $noticeRoots.GetEnumerator()) {
    foreach ($notice in Get-ChildItem -LiteralPath $package.Value -File -Filter '*.txt') {
        if ($notice.Name -match 'license|notice|eula') {
            $files["Notices/$($package.Key)/$($notice.Name)"] = $notice.FullName
        }
    }
}
foreach ($name in 'WidgetHost.exe','WidgetHost.dll','WidgetCore.dll','AppxManifest.xml','resources.pri','coreclr.dll',
    'AdaptiveCards.Rendering.WinUI3.dll','AdaptiveCards.ObjectModel.WinUI3.dll','Assets/Map.png') {
    if (!$files.ContainsKey($name)) { throw "Missing required file: $name" }
}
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
