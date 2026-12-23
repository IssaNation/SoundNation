<#
.SYNOPSIS
Fails when the third-party notices do not name the versions of the packages that ship in the app.

.DESCRIPTION
Reads every package in src\SoundNation.App\packages.lock.json and the vpk version in
.config\dotnet-tools.json (vpk holds Velopack's Setup.exe, Update.exe and launcher). Each package belongs
to a section of THIRD-PARTY-NOTICES.txt, by the table below. Its version must appear in the head of that
section: the text between the section's title and its first licence text. vpk's version must appear in
the Velopack section and in the head of THIRD-PARTY-NOTICES-Velopack.txt.

The other way round is checked too: a version in a section's title or on its "Version:" line that no
shipped package of that section has fails the check. That catches a section that still names the old
version of one package after an update, when another package of the section happens to have that version.

The noise suppression is no package but a port of RNNoise with its weights. Its section must name the archive of
the weights that build\convert-rnnoise-weights.ps1 reads.

A package that is in no section of the table, and is not one of the build-only packages, fails the check
too. When a package is added, add its notices and a line to the table.

Runs in Windows PowerShell 5.1 and PowerShell 7. CI runs it (.github\workflows\ci.yml).
#>
[CmdletBinding()]
param(
    [string] $RepoRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Not a parameter default: Windows PowerShell leaves $PSScriptRoot empty there when started with -File.
if (-not $RepoRoot) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}

# Package id (regular expression) -> the title of its section in THIRD-PARTY-NOTICES.txt, without the
# number and version.
$Sections = [ordered]@{
    '^(Microsoft\.DotNet\.ILCompiler|runtime\.win-x64\.Microsoft\.DotNet\.ILCompiler)$' = '.NET runtime and libraries'
    '^System\.Numerics\.Tensors$'                                                    = 'System.Numerics.Tensors'
    '^Avalonia(\.Win32|\.Skia|\.HarfBuzz|\.Remote\.Protocol|\.Controls\.ColorPicker)?$' = 'Avalonia'
    '^Avalonia\.Controls\.DataGrid$'                                                 = 'Avalonia.Controls.DataGrid'
    '^Avalonia\.Angle\.Windows\.Natives$'                                            = 'ANGLE (Avalonia.Angle.Windows.Natives)'
    '^(SkiaSharp|HarfBuzzSharp)(\.NativeAssets\.[A-Za-z0-9]+)?$'                     = 'SkiaSharp'
    '^MicroCom\.Runtime$'                                                            = 'MicroCom.Runtime'
    '^FluentAvaloniaUI$'                                                             = 'FluentAvalonia'
    '^CommunityToolkit\.Mvvm$'                                                       = 'CommunityToolkit.Mvvm'
    '^NAudio\.(Core|Wasapi)$'                                                        = 'NAudio'
    '^Concentus$'                                                                    = 'Concentus'
    '^NVorbis$'                                                                      = 'NVorbis'
    '^Velopack$'                                                                     = 'Velopack'
}

# Packages that are used only while building and put nothing into the published app.
$BuildOnly = @(
    'Avalonia.BuildServices',      # Avalonia's build tasks
    'Microsoft.NET.ILLink.Tasks'    # the trimmer
)

$noticesPath = Join-Path $RepoRoot 'THIRD-PARTY-NOTICES.txt'
$velopackNoticesPath = Join-Path $RepoRoot 'THIRD-PARTY-NOTICES-Velopack.txt'
$lockPath = Join-Path $RepoRoot 'src\SoundNation.App\packages.lock.json'
$toolsPath = Join-Path $RepoRoot '.config\dotnet-tools.json'

# True when the text contains the version as a whole version, not as part of a longer one.
function Test-NamesVersion {
    param([string] $Text, [string] $Version)
    $Text -match ('(?<![0-9A-Za-z.\-])' + [regex]::Escape($Version) + '(?![0-9A-Za-z\-]|\.[0-9A-Za-z])')
}

# The sections of the notices: title (without number and version) -> head text.
$lines = @(Get-Content -LiteralPath $noticesPath -Encoding UTF8)
$heads = @{}
for ($i = 0; $i + 2 -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^={80}$' -and $lines[$i + 2] -match '^={80}$' -and $lines[$i + 1] -match '^\d+\. (.+)$') {
        $title = $Matches[1]
        $head = New-Object System.Collections.Generic.List[string]
        $head.Add($title)
        for ($k = $i + 3; $k -lt $lines.Count -and $lines[$k] -notmatch '^(-{80}|={80})$'; $k++) {
            $head.Add($lines[$k])
        }
        $heads[$title] = $head -join "`n"
    }
}

function Get-SectionHead {
    param([string] $Name)
    $found = @($heads.Keys | Where-Object { $_.StartsWith("$Name ", [StringComparison]::Ordinal) })
    if ($found.Count -ne 1) {
        return $null
    }
    $heads[$found[0]]
}

# The version numbers in a section's title and on its "Version:" line (with the lines that continue it).
function Get-NamedVersions {
    param([string] $Head)
    $headLines = $Head -split "`n"
    $text = $headLines[0]
    for ($n = 1; $n -lt $headLines.Count; $n++) {
        if ($headLines[$n] -match '^Version:') {
            $text += ' ' + $headLines[$n]
            for ($m = $n + 1; $m -lt $headLines.Count -and $headLines[$m] -match '^\s+\S'; $m++) {
                $text += ' ' + $headLines[$m]
            }
            break
        }
    }
    [regex]::Matches($text, '(?<![0-9A-Za-z.\-])\d+(\.\d+)+(-[0-9A-Za-z.]+)?(?![0-9A-Za-z])') | ForEach-Object { $_.Value }
}

$problems = New-Object System.Collections.Generic.List[string]
$checked = 0
# Section name -> the versions of the shipped packages that belong to it.
$shipped = @{}

$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
$packages = @{}
foreach ($target in $lock.dependencies.PSObject.Properties) {
    foreach ($package in $target.Value.PSObject.Properties) {
        if ($package.Value.type -eq 'Project') {
            continue
        }
        $packages["$($package.Name) $($package.Value.resolved)"] = [pscustomobject]@{ Id = $package.Name; Version = $package.Value.resolved }
    }
}

foreach ($package in ($packages.Values | Sort-Object Id, Version)) {
    if ($BuildOnly -contains $package.Id) {
        continue
    }
    $section = $null
    foreach ($pattern in $Sections.Keys) {
        if ($package.Id -match $pattern) {
            $section = $Sections[$pattern]
            break
        }
    }
    if (-not $section) {
        $problems.Add("$($package.Id) $($package.Version) is in packages.lock.json but in no section of the table in build\check-notices.ps1. Add its notices to THIRD-PARTY-NOTICES.txt and a line to the table.")
        continue
    }
    $head = Get-SectionHead $section
    if ($null -eq $head) {
        $problems.Add("THIRD-PARTY-NOTICES.txt has no single section titled '$section <version>' (for $($package.Id)).")
        continue
    }
    $checked++
    if (-not $shipped.ContainsKey($section)) {
        $shipped[$section] = New-Object System.Collections.Generic.List[string]
    }
    $shipped[$section].Add($package.Version)
    if (-not (Test-NamesVersion $head $package.Version)) {
        $problems.Add("$($package.Id) $($package.Version): the section '$section' of THIRD-PARTY-NOTICES.txt does not name version $($package.Version).")
    }
}

$tools = Get-Content -LiteralPath $toolsPath -Raw | ConvertFrom-Json
$vpkVersion = $tools.tools.vpk.version
$velopackHead = Get-SectionHead 'Velopack'
$checked++
if ($null -eq $velopackHead -or -not (Test-NamesVersion $velopackHead $vpkVersion)) {
    $problems.Add("vpk $vpkVersion (.config\dotnet-tools.json): the section 'Velopack' of THIRD-PARTY-NOTICES.txt does not name version $vpkVersion.")
}
if (-not (Test-Path -LiteralPath $velopackNoticesPath)) {
    $problems.Add('THIRD-PARTY-NOTICES-Velopack.txt is missing.')
}
else {
    # The head of the generated file ends at its first section rule.
    $generatedHead = New-Object System.Collections.Generic.List[string]
    foreach ($line in (Get-Content -LiteralPath $velopackNoticesPath -Encoding UTF8 -TotalCount 60)) {
        if ($line -match '^={80}$') {
            break
        }
        $generatedHead.Add($line)
    }
    $generatedHead = $generatedHead -join "`n"
    $checked++
    if ($generatedHead -notmatch ('(?m)^Velopack:\s+' + [regex]::Escape($vpkVersion) + '\s')) {
        $problems.Add("vpk $vpkVersion (.config\dotnet-tools.json): THIRD-PARTY-NOTICES-Velopack.txt was not made for this version. Run build\collect-velopack-notices.ps1.")
    }
}

if (-not $shipped.ContainsKey('Velopack')) {
    $shipped['Velopack'] = New-Object System.Collections.Generic.List[string]
}
$shipped['Velopack'].Add($vpkVersion)
foreach ($section in ($shipped.Keys | Sort-Object)) {
    $checked++
    foreach ($named in @(Get-NamedVersions (Get-SectionHead $section) | Select-Object -Unique)) {
        if ($shipped[$section] -notcontains $named) {
            $problems.Add("The section '$section' of THIRD-PARTY-NOTICES.txt names version $named in its title or Version line, but no shipped package of that section has it.")
        }
    }
}

$checked++
$weights = [regex]::Match((Get-Content -LiteralPath (Join-Path $RepoRoot 'build\convert-rnnoise-weights.ps1') -Raw), "ArchiveHash = '([0-9a-f]{64})'").Groups[1].Value
$rnnoiseHead = Get-SectionHead 'RNNoise'
if (-not $weights -or $null -eq $rnnoiseHead -or -not $rnnoiseHead.Contains($weights)) {
    $problems.Add("The section 'RNNoise' of THIRD-PARTY-NOTICES.txt does not name the archive that build\convert-rnnoise-weights.ps1 reads the weights from.")
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "ERROR: $_" }
    throw "The third-party notices do not match the shipped packages ($($problems.Count) problems)."
}
Write-Host "The third-party notices name the shipped versions ($checked checks)."
