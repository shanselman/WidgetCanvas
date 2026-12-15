#Requires -Version 7.2
param([string]$Tag)
$ErrorActionPreference = 'Stop'
$metadata = dotnet tool run dotnet-gitversion -- /output json /nofetch /nocache /nonormalize
if ($LASTEXITCODE) { throw "GitVersion failed. Run dotnet tool restore first. $($metadata | Select-Object -Last 1)" }
$gitVersion = $metadata | ConvertFrom-Json
$version = $gitVersion.SemVer
if ($Tag) {
    if ($Tag -cnotmatch '^v(?<core>[1-9]\d{0,4}\.(?:0|[1-9]\d{0,4})\.(?:0|[1-9]\d{0,4}))(?<label>-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$') {
        throw 'Use a vMAJOR.MINOR.PATCH tag, optionally with a prerelease suffix such as -rc.1.'
    }
    $commit = git rev-parse --verify "refs/tags/$Tag^{commit}"
    if ($LASTEXITCODE -or $commit -ne $gitVersion.Sha) { throw 'Release tag does not point at this build commit.' }
    if ($Matches.core -ne $gitVersion.MajorMinorPatch) { throw 'GitVersion and the release tag disagree.' }
    if ($Matches.label -and $Matches.label.Substring(1).Split('.') -cmatch '^0\d+$') {
        throw 'Numeric prerelease identifiers cannot start with zero.'
    }
    # Main's empty GitVersion label can normalize beta.1 to just 1. Preserve the exact tag for releases.
    $version = $Tag.Substring(1)
}
$core = [version]$gitVersion.MajorMinorPatch
if ($core.Major -lt 1 -or $core.Major -gt 65534 -or $core.Minor -gt 65534 -or $core.Build -gt 65534) {
    throw 'Version outside the supported Windows assembly version range.'
}
$version
