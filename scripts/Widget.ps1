#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position=0)]
    [ValidateSet('New','Test','Preview','Apply','Import','List','Export','Duplicate','Show','Hide','Group','Detach',
        'Up','Down','Lock','Unlock','Top','Behind','Normal','Place','Open','Board')]
    [string]$Command,
    [string]$Id, [string]$Target, [string]$Title, [string]$Path,
    [ValidateSet('glucose','timer','map','status','note','json')][string]$Kind,
    [Nullable[int]]$Monitor, [Nullable[int]]$X, [Nullable[int]]$Y,
    [Nullable[int]]$Width, [Nullable[int]]$Height, [switch]$Right, [switch]$LibraryOnly, [switch]$CardOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$hostProject = "$root\src\WidgetHost\WidgetHost.csproj"
$tool = "$root\src\WidgetTool\bin\Debug\net10.0\WidgetTool.dll"
$command = $Command.ToLowerInvariant()
if ($command -eq 'board') {
    'Win+W > + (Add widgets) > Canvas Widgets (under C, formerly Widget Canvas under W) > My Widget > Add widget.'
    'Windows lists the app first. On the board, choose your saved widget and select Save. Use Customize widget to switch.'
    'No Save button? In Widget Canvas > Set up Win+W, match the pin code, choose a card and Save.'
    return
}
if ($command -eq 'new') {
    if (!$Kind -or !$Path -or $Id -cnotmatch '^[a-z][a-z0-9-]{0,47}$') { throw 'Supply -Kind, -Path and a lowercase -Id.' }
    $recipe = Get-Content "$root\examples\$Kind.json" -Raw | ConvertFrom-Json
    $recipe.id = $Id
    if ($Title) { $recipe.title = $Title }
    $recipe | ConvertTo-Json -Depth 32 | Out-File -LiteralPath $Path -NoClobber -Encoding utf8
    $command = 'test'
}
if ($command -in 'test','preview','apply','import' -and !$Path) { throw 'Supply -Path to a widget or card.' }
if ($CardOnly -and $command -ne 'export') { throw 'Use -CardOnly with Export.' }
if ($command -eq 'import' -and !$Title) { $Title = $Id }
if ($command -notin 'test','preview','apply','open','list' -and !$Id) { throw 'Supply the saved -Id. Use List to find it.' }
if ($command -in 'group','duplicate' -and !$Target) { throw 'Supply -Target.' }
if ($command -ne 'open' -and !(Test-Path -LiteralPath $tool)) { throw 'Run scripts\Setup.ps1 first.' }
$package = Get-AppxPackage WindowsWidgetsWithAI.WidgetHost
if (!$package -and $command -ne 'test') { throw 'Run scripts\Setup.ps1 to register Widget Canvas.' }
$folder = if ($package) { Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalState" } else { $root }
function Send-ShelfRequest([string]$Operation, [string]$Recipe) {
    # Re-registering a running package via winapp can close its floating windows.
    $signal = $null
    if (![Threading.EventWaitHandle]::TryOpenExisting("Local\WidgetShelf.$Operation", [ref]$signal)) { return $false }
    try {
        if ($Operation -eq 'Preview') {
            [IO.File]::Copy($Recipe, (Join-Path $folder 'preview.json'), $true)
        }
        return $signal.Set()
    } finally { $signal.Dispose() }
}
if ($command -eq 'open') {
    if (Send-ShelfRequest Open) { return }
    winapp run $hostProject --no-build --detach --devtools off
    if ($LASTEXITCODE) { throw 'Could not open Widget Canvas.' }
    return
}
$file = if ($Path) { (Resolve-Path -LiteralPath $Path).Path }
$operation = if ($command -eq 'preview') { 'test' } elseif ($CardOnly) { 'export-card' } else { $command }
@{
    command=$operation; home=$folder; path=$file; id=$Id; target=$Target; title=($Title ? $Title : $null)
    libraryOnly=$LibraryOnly.IsPresent; monitor=$Monitor; x=$X; y=$Y; width=$Width; height=$Height; right=$Right.IsPresent
} | ConvertTo-Json -Compress | dotnet $tool
if ($LASTEXITCODE) { throw "Widget $command failed. No changes applied." }
if ($command -eq 'preview') {
    if (Send-ShelfRequest Preview $file) { return }
    winapp run $hostProject --no-build --detach --devtools off -- --preview $file
    if ($LASTEXITCODE) { throw 'Could not open the offline preview.' }
}
if ($command -in 'apply','import','duplicate','show' -and !$LibraryOnly) {
    $running = $null
    if ([Threading.EventWaitHandle]::TryOpenExisting('Local\WidgetShelf.Open', [ref]$running)) {
        $running.Dispose()
    } else {
        winapp run $hostProject --no-build --detach --devtools off
        if ($LASTEXITCODE) { throw 'Layout saved, but the host did not open. Start Widget Canvas from Windows.' }
    }
}
