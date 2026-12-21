<#
.SYNOPSIS
Builds a SoundNation release: the Native AOT app packed by Velopack, plus a portable zip without an updater.

.DESCRIPTION
1. Publishes src\SoundNation.App with Native AOT for win-x64, stamped with -Version.
2. Runs 'vpk pack' (the repo-local tool in .config\dotnet-tools.json) into <OutputDir>\feed. That folder
   is a complete Velopack feed: if it already holds an earlier release (copy it there, or run
   'dotnet vpk download github -o <OutputDir>\feed' first), vpk also makes a delta package from it.
3. Copies the files for this version into <OutputDir>\assets, ready to attach to a GitHub release:
     <Product>-<Version>-Setup.exe        installer (per user, no admin rights)
     <Product>-<Version>-portable.zip     plain program files + the 'portable' marker; no updater
     <PackageId>-<Version>-full.nupkg     full update package
     <PackageId>-<Version>-delta.nupkg    delta update package (only when a base release was present)
     releases.win.json                    the update feed for this release only
   The .nupkg names must not change: the feed refers to them.
   Velopack's own self-updating portable zip stays in <OutputDir>\feed and is never published: the
   portable copy has no updater (PRIVACY.md). It is only where the signed program files come from.

Signing: -SignParams or -SignTemplate are passed to vpk, which signs every program file before packing,
then Update.exe, the launcher stub and Setup.exe. The portable zip is made from the packed (signed) files.
Nothing secret belongs in this repository: pass certificates and credentials in from outside.

.PARAMETER Version
The version, SemVer 2.0 without build metadata: 1.2.3 or 1.2.3-beta.1.

.PARAMETER Channel
'stable' or 'beta'. Defaults from the version: a pre-release suffix means beta. It only has to agree
with the version: both channels share one Velopack feed, and the GitHub pre-release flag (set by the
release workflow from the tag) is what keeps beta releases away from stable users.

.PARAMETER OutputDir
The output folder. Default: artifacts\release in the repository. A relative path is relative to the
current PowerShell location. The script empties the publish, assets and work folders in it, so a drive
root or the user profile folder is refused.

.PARAMETER PackageId
The Velopack package id, which is also the install folder name under %LOCALAPPDATA%. Default:
IssaNation.SoundNation. For tests, use another id such as IssaNation.SoundNation.UpdateTest: the build is
then also renamed (product name = the id without 'IssaNation.', here SoundNation.UpdateTest), so it keeps
its data in its own folders and has its own single-instance slot and Start menu entry. A test build takes
updates only from the test feed named by SOUNDNATION_UPDATE_FEED. Never publish one to this repository's
releases (docs\releasing.md).

.PARAMETER SignParams
Parameters for signtool.exe ('sign' is added by vpk), for example:
/fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /f C:\path\cert.pfx /p <password>

.PARAMETER SignTemplate
A complete signing command with {{file}} where the file path goes, for services such as SignPath or
Azure Artifact Signing. See docs\releasing.md.

.EXAMPLE
.\build\pack.ps1 -Version 0.1.0-beta.1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Version,

    [ValidateSet('stable', 'beta')]
    [string] $Channel,

    [string] $OutputDir,

    [string] $PackageId = 'IssaNation.SoundNation',

    [string] $SignParams,

    [string] $SignTemplate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$DefaultPackageId = 'IssaNation.SoundNation'
# Both channels share one Velopack feed; see -Channel.
$VelopackChannel = 'win'
$MainExe = 'SoundNation.exe'
$Authors = 'the SoundNation contributors'

function Invoke-Native {
    param([string] $FilePath, [string[]] $Arguments)
    Write-Host "> $FilePath $($Arguments -join ' ')"
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$FilePath exited with code $LASTEXITCODE."
    }
}

function Reset-Directory {
    param([string] $Path)
    if (Test-Path -LiteralPath $Path) {
        Remove-Item -LiteralPath $Path -Recurse -Force
    }
    New-Item -ItemType Directory -Path $Path | Out-Null
}

# The paths of all files in a folder and its subfolders, relative to it.
function Get-RelativeFilePath {
    param([string] $Folder)
    $root = (Get-Item -LiteralPath $Folder).FullName.TrimEnd('\') + '\'
    Get-ChildItem -LiteralPath $Folder -File -Recurse -Force | ForEach-Object { $_.FullName.Substring($root.Length) }
}

# ---- Inputs -------------------------------------------------------------------------------------

if ($Version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') {
    throw "Version '$Version' is not a SemVer 2.0 version without build metadata, such as 1.2.3 or 1.2.3-beta.1."
}
$versionChannel = if ($Version.Contains('-')) { 'beta' } else { 'stable' }
if (-not $Channel) {
    $Channel = $versionChannel
}
elseif ($Channel -ne $versionChannel) {
    throw "Channel '$Channel' does not match version '$Version': pre-release versions are beta, others stable."
}

if ($PackageId -notmatch '^[A-Za-z0-9][A-Za-z0-9.\-]*$') {
    throw "PackageId '$PackageId' may contain only letters, digits, dots and dashes."
}
if ($PackageId -eq $DefaultPackageId) {
    $ProductName = 'SoundNation'
}
elseif ($PackageId.StartsWith('IssaNation.')) {
    $ProductName = $PackageId.Substring('IssaNation.'.Length)
}
else {
    $ProductName = $PackageId
}
# The updater tells a test build by its product name: only a build not named SoundNation reads the
# test-feed variable, and it never reads this repository's releases. The name also picks the data folders.
if ($PackageId -ne $DefaultPackageId -and $ProductName -eq 'SoundNation') {
    throw "PackageId '$PackageId' would make a test build named SoundNation. Use an id such as IssaNation.SoundNation.UpdateTest."
}

if ($SignParams -and $SignTemplate) {
    throw 'Pass -SignParams or -SignTemplate, not both.'
}

$RepoRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) {
    $OutputDir = Join-Path $RepoRoot 'artifacts\release'
}
# A relative path is relative to the PowerShell location. [IO.Path]::GetFullPath alone would use the
# process's folder, which Set-Location does not change.
$OutputDir = [IO.Path]::GetFullPath($PSCmdlet.GetUnresolvedProviderPathFromPSPath($OutputDir))
# The script empties folders named publish, assets and work inside the output folder.
$outputFolder = $OutputDir.TrimEnd('\', '/')
$userProfile = [Environment]::GetFolderPath('UserProfile').TrimEnd('\', '/')
if ($outputFolder -eq ([IO.Path]::GetPathRoot($OutputDir)).TrimEnd('\', '/') -or ($userProfile -and $outputFolder -eq $userProfile)) {
    throw "The output folder '$OutputDir' is a drive root or your user profile folder. Choose a folder of its own, such as artifacts\release."
}
$PublishDir = Join-Path $OutputDir 'publish'
$FeedDir = Join-Path $OutputDir 'feed'
$AssetsDir = Join-Path $OutputDir 'assets'
$WorkDir = Join-Path $OutputDir 'work'

Write-Host "SoundNation pack: version $Version ($Channel), package $PackageId, product $ProductName"
Write-Host "Output: $OutputDir"
Write-Host "Signing: $(if ($SignParams) { 'signtool parameters' } elseif ($SignTemplate) { 'sign template' } else { 'none (unsigned build)' })"

# ---- 1. Native AOT publish ----------------------------------------------------------------------

# The native linker is found through vswhere.exe, which is not always on PATH (docs\building.md).
if (-not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if (Test-Path -LiteralPath (Join-Path $installer 'vswhere.exe')) {
        $env:PATH = "$installer;$env:PATH"
    }
}

Reset-Directory $PublishDir
Invoke-Native 'dotnet' @(
    'publish', (Join-Path $RepoRoot 'src\SoundNation.App\SoundNation.App.csproj'),
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--output', $PublishDir,
    "-p:Version=$Version",
    "-p:Product=$ProductName"
)
if (-not (Test-Path -LiteralPath (Join-Path $PublishDir $MainExe))) {
    throw "The publish output has no $MainExe."
}

# Every file of the publish folder ships, in the update package (which the installer also holds) and in
# the portable zip: the license and notices files as well as the program. Only debug symbols stay out;
# they are large and of no use to users.
$SymbolsPattern = '\.pdb$'
$ShippedFiles = @(Get-RelativeFilePath $PublishDir | Where-Object { $_ -notmatch $SymbolsPattern })

function Assert-ShipsEveryFile {
    param([string] $What, [string[]] $Files)
    $missing = @($ShippedFiles | Where-Object { $Files -notcontains $_ })
    if ($missing.Count -gt 0) {
        throw "$What is missing files of the publish folder: $($missing -join ', ')"
    }
}

# ---- 2. vpk pack ----------------------------------------------------------------------------------

New-Item -ItemType Directory -Path $FeedDir -Force | Out-Null
Invoke-Native 'dotnet' @('tool', 'restore', '--tool-manifest', (Join-Path $RepoRoot '.config\dotnet-tools.json'))

# Signing options travel in vpk's own environment variables, so quotes inside them survive on both
# Windows PowerShell and PowerShell 7.
$env:VPK_SIGN_PARAMS = $SignParams
$env:VPK_SIGN_TEMPLATE = $SignTemplate
try {
    Push-Location $RepoRoot
    try {
        Invoke-Native 'dotnet' @(
            'vpk', 'pack',
            '--skip-updates',
            '--packId', $PackageId,
            '--packVersion', $Version,
            '--packTitle', $ProductName,
            '--packAuthors', $Authors,
            '--packDir', $PublishDir,
            # The same rule as $ShippedFiles (vpk's own default leaves out *.pdb too).
            '--exclude', $SymbolsPattern,
            '--mainExe', $MainExe,
            # Without it vpk bundles the 32-bit Setup.exe and Update.exe.
            '--runtime', 'win-x64',
            '--channel', $VelopackChannel,
            '--shortcuts', 'StartMenuRoot',
            '--outputDir', $FeedDir
        )
    }
    finally {
        Pop-Location
    }
}
finally {
    Remove-Item Env:\VPK_SIGN_PARAMS -ErrorAction SilentlyContinue
    Remove-Item Env:\VPK_SIGN_TEMPLATE -ErrorAction SilentlyContinue
}

# ---- 3. Release assets ------------------------------------------------------------------------------

Reset-Directory $AssetsDir
Reset-Directory $WorkDir
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$fullName = "$PackageId-$Version-full.nupkg"
$deltaName = "$PackageId-$Version-delta.nupkg"

# The program files are under lib/app in the package (names in a package may be %-escaped).
$package = [IO.Compression.ZipFile]::OpenRead((Join-Path $FeedDir $fullName))
try {
    $packaged = @($package.Entries |
        Where-Object { $_.Name -and $_.FullName.StartsWith('lib/app/', [StringComparison]::Ordinal) } |
        ForEach-Object { [Uri]::UnescapeDataString($_.FullName.Substring('lib/app/'.Length)).Replace('/', '\') })
}
finally {
    $package.Dispose()
}
Assert-ShipsEveryFile "The full package $fullName" $packaged

Copy-Item -LiteralPath (Join-Path $FeedDir $fullName) -Destination $AssetsDir
if (Test-Path -LiteralPath (Join-Path $FeedDir $deltaName)) {
    Copy-Item -LiteralPath (Join-Path $FeedDir $deltaName) -Destination $AssetsDir
}
else {
    Write-Host 'No delta package: the feed folder held no earlier release.'
}

$setup = Join-Path $AssetsDir "$ProductName-$Version-Setup.exe"
Copy-Item -LiteralPath (Join-Path $FeedDir "$PackageId-$VelopackChannel-Setup.exe") -Destination $setup

# The feed vpk writes lists every release in the feed folder. A GitHub release must list only its own
# packages: the updater reads the feed of every release and downloads each package from the release
# whose feed listed it.
$feedName = "releases.$VelopackChannel.json"
$feed = Get-Content -LiteralPath (Join-Path $FeedDir $feedName) -Raw | ConvertFrom-Json
$ownAssets = @($feed.Assets | Where-Object { $_.Version -eq $Version })
if ($ownAssets.Count -eq 0) {
    throw "$feedName lists no packages for version $Version."
}
$feed.Assets = $ownAssets
$utf8 = New-Object System.Text.UTF8Encoding -ArgumentList $false
[IO.File]::WriteAllText((Join-Path $AssetsDir $feedName), ($feed | ConvertTo-Json -Depth 10 -Compress), $utf8)

# The portable zip holds the program files exactly as packed (and signed) by vpk: the 'current'
# folder of Velopack's own portable zip, without Velopack's manifest or Update.exe, plus the marker
# that makes it portable. Velopack's zip itself is not published.
$unpacked = Join-Path $WorkDir 'portable'
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $FeedDir "$PackageId-$VelopackChannel-Portable.zip"), $unpacked)
$programFiles = Join-Path $unpacked 'current'
if (-not (Test-Path -LiteralPath (Join-Path $programFiles $MainExe))) {
    throw "The Velopack portable zip has no current\$MainExe; its layout has changed."
}
# Without Velopack's manifest the copy is never taken for an install, even next to some other
# program's Update.exe (AppPaths.DetectLayout).
Remove-Item -LiteralPath (Join-Path $programFiles 'sq.version') -ErrorAction SilentlyContinue
[IO.File]::WriteAllText((Join-Path $programFiles 'portable'), "This file makes SoundNation portable: all data is kept in the data folder here, and it never checks for updates.`r`n", $utf8)
Assert-ShipsEveryFile 'The portable zip' @(Get-RelativeFilePath $programFiles)
$portable = Join-Path $AssetsDir "$ProductName-$Version-portable.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($programFiles, $portable, [IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $WorkDir -Recurse -Force

Write-Host ''
Write-Host "Release assets in $AssetsDir"
Get-ChildItem -LiteralPath $AssetsDir | Sort-Object Name | ForEach-Object {
    Write-Host ('  {0,12:N0}  {1}' -f $_.Length, $_.Name)
}
Write-Host "Update feed (all releases) in $FeedDir"
