#Requires -Version 7.2
[CmdletBinding()]
param([switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
dotnet build "$root\src\WidgetTool\WidgetTool.csproj" -v quiet
if ($LASTEXITCODE) { throw 'Cannot build the recipe helper.' }
[string[]]$launch = if ($NoLaunch) { '--no-launch' } else { '--detach', '--devtools', 'off' }
winapp run "$root\src\WidgetHost\WidgetHost.csproj" @launch
if ($LASTEXITCODE) { throw 'Cannot register Widget Canvas. Check WinApp, .NET 11 and Windows Developer Mode.' }
$package = Get-AppxPackage WindowsWidgetsWithAI.WidgetHost
if (!$package) { throw 'Widget Canvas was not registered for this user.' }
$categories = ($package | Get-AppxPackageManifest).Package.Applications.Application.Extensions.Extension.Category
if ('windows.comServer' -notin $categories -or 'windows.appExtension' -notin $categories) {
    throw 'Missing Windows widget registration.'
}
