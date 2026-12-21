<#
.SYNOPSIS
Writes THIRD-PARTY-NOTICES-Velopack.txt: the licences of the Rust crates and of the Rust standard library
in Velopack's programs Setup.exe, Update.exe and the launcher.

.DESCRIPTION
Velopack's installer and updater programs are written in Rust and ship in every SoundNation installer and
installed copy. This script reads Velopack's Cargo.lock, downloads every crates.io package it lists (the
public .crate archives from static.crates.io) into a cache folder outside the repository, checks each
archive against the checksum in Cargo.lock, and collects from each crate:
  - its name, version, licence expression and repository URL (from the crate's Cargo.toml)
  - the text of every licence and notice file in it: files whose name contains LICENSE, LICENCE,
    COPYING, NOTICE, COPYRIGHT or UNLICENSE (in any case and at any depth), files named PATENTS,
    every file in a folder named LICENSES, and the file its Cargo.toml names as license-file.
    Source, script and data files with such a name are left out.
  - for the crates in $CrateNotes below, which hold C or assembly code from other projects with the
    copyright notices at the top of each source file: every copyright line of their source files,
    each different licence statement in their comments, and a note on their licences.
It also downloads the Rust project's own licence files (COPYRIGHT, LICENSE-APACHE, LICENSE-MIT) from the
rust-lang/rust repository at -RustVersion.

Each different text is printed once, with the list of crates and files it comes from. Texts are compared
after line endings, trailing spaces and blank lines at the start and end are removed; any other
difference, even in one copyright line, keeps them apart.

At the end the script lists on the console the licence expressions with their counts and the crates
that have no licence file in their archive.

Needs Windows PowerShell 5.1 or PowerShell 7, tar.exe (part of Windows 10 and later) and internet access.

.PARAMETER VelopackVersion
The Velopack version. Default: the version of vpk in .config\dotnet-tools.json, which is the package
that holds Setup.exe, Update.exe and the launcher.

.PARAMETER VelopackCommit
The full commit hash of the velopack repository that the version was built from. Default: the
repository commit in the vpk package's nuspec in the NuGet package folder (run 'dotnet tool restore'
first).

.PARAMETER RustVersion
The Rust release (a tag of rust-lang/rust, such as 1.99.0) whose licence files are included for the
standard library. Use the version the programs were built with. A program built with a stable release
names it: search the binary for '/rustc/<commit>/' and compare the commit with git_commit_hash in
https://static.rust-lang.org/dist/channel-rust-<version>.toml. Velopack builds its Windows programs
with an unpinned nightly toolchain, and those record no version; then use the stable release nearest
to the Velopack release date, and say so in THIRD-PARTY-NOTICES.txt.

.PARAMETER CargoLock
A Cargo.lock to read. Default: Velopack's Cargo.lock, downloaded from GitHub at -VelopackCommit.

.PARAMETER CacheDir
The folder for downloaded archives and extracted licence files. Default: soundnation-crates in the
temporary folder. It must be outside the repository.

.PARAMETER OutputFile
Default: THIRD-PARTY-NOTICES-Velopack.txt in the repository root.

.EXAMPLE
.\build\collect-velopack-notices.ps1 -RustVersion 1.99.0
#>
[CmdletBinding()]
param(
    [string] $VelopackVersion,

    [string] $VelopackCommit,

    [Parameter(Mandatory = $true)]
    [string] $RustVersion,

    [string] $CargoLock,

    [string] $CacheDir = (Join-Path ([IO.Path]::GetTempPath()) 'soundnation-crates'),

    [string] $OutputFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# Windows PowerShell 5.1 does not offer TLS 1.2 by default.
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Utf8 = New-Object System.Text.UTF8Encoding -ArgumentList $false
$StrictUtf8 = New-Object System.Text.UTF8Encoding -ArgumentList $false, $true
$Rule = '=' * 80
$Line = '-' * 80

# Crates that contain C or assembly code from other projects, whose copyright notices are at the top of
# each source file. For these the script also collects every copyright line of their source files and
# each different licence statement in their comments, and prints this note with the crate.
$CrateNotes = @{
    'ring'     = 'ring contains C and assembly code from BoringSSL, which comes from OpenSSL. Its file LICENSE ' +
                 'says which licence covers which code: an ISC licence for new code (LICENSE-other-bits), the ' +
                 'Apache License 2.0 or an ISC licence for code from BoringSSL (LICENSE-BoringSSL; the licence ' +
                 'of each file is at its top), and the licences in src/polyfill/once_cell and third_party/fiat ' +
                 'for code from once_cell and fiat-crypto. The copyright lines and the licence statements of ' +
                 'its source files are among its texts.'
    'zstd-sys' = 'zstd-sys contains the zstd C library (https://github.com/facebook/zstd). Its authors license it ' +
                 'under the BSD licence (the file zstd/LICENSE) or the GPLv2 (the file zstd/COPYING), at the ' +
                 'recipient''s choice. SoundNation''s distribution uses the zstd C library under the BSD licence. ' +
                 'The file zstd/lib/dictBuilder/divsufsort.c carries its own MIT licence notice, for Yuta Mori. ' +
                 'The copyright lines and the licence statements of its source files are among its texts.'
}
$SourceFilePattern = '\.(c|h|cc|cpp|inl|s|asm|pl|rs)$'
# A copyright line, after the comment marks: '(Portions) Copyright' and then (c), a year or the
# copyright sign.
$CopyrightLinePattern = '^(Portions\s+)?Copyright\s+(\([cC]\)|[0-9]|' + [char]0xA9 + ')'
# The first line of a licence statement in a source file's comment, and its last line (matched with
# case). A statement runs from its first line to the end of the paragraph with its last line, or to the
# end of the comment when there is no last line or when the rest of the comment mentions a licence,
# copyright or warranty.
$LicenceStartPattern = '(BSD 2-Clause License|Redistribution and use|Permission is hereby granted|Permission to use|Licensed under|This source code is licensed)'
$LicenceEndPattern = '(limitations under the License|THIS SOFTWARE|THE SOFTWARE|SUCH DAMAGE|above-listed licenses)\.(\s*\*/)?$'
$LicenceWordPattern = '(licen[cs]|copyright|warrant|permission|redistribut|public domain)'

# Licence and notice files, by their path inside the crate: a file whose name contains LICENSE, LICENCE,
# COPYING, NOTICE, COPYRIGHT or UNLICENSE (LICENSE-MIT, Inter-LICENSE, THIRDPARTYNOTICES), a file named
# PATENTS, and every file in a folder named LICENSES. Source, script, data and binary files such as
# copying.rs, license-check.yml or libwinapi_oemlicense.a are not notices.
$LicenceFilePattern = '^(?!.*\.(rs|c|h|cc|cpp|py|sh|pl|js|ts|toml|json|ya?ml|svg|png|a|lib|o|obj|dll|so|rlib|exe|bin|ttf|otf)$)(.*(LICEN[CS]E|COPYING|NOTICE|COPYRIGHT|UNLICENSE)|PATENTS(\.[A-Za-z]+)?$)'
$LicenceFolderPattern = '(^|/)LICENSES/[^/]+$'

function Get-Download {
    param([string] $Uri, [string] $Path)
    $partial = "$Path.partial"
    Invoke-WebRequest -UseBasicParsing -Uri $Uri -OutFile $partial
    Move-Item -LiteralPath $partial -Destination $Path -Force
}

# A licence text as it is compared and printed: LF line endings, no trailing spaces, no blank lines at
# the start or end.
function Get-NormalizedText {
    param([byte[]] $Bytes, [string] $What)
    try {
        $text = $StrictUtf8.GetString($Bytes)
    }
    catch {
        Write-Warning "$What is not UTF-8; read as Windows-1252."
        $text = [Text.Encoding]::GetEncoding(1252).GetString($Bytes)
    }
    $text = $text.TrimStart([char]0xFEFF).Replace("`r`n", "`n").Replace("`r", "`n")
    $lines = @($text.Split("`n") | ForEach-Object { $_.TrimEnd() })
    ($lines -join "`n").Trim([char]10)
}

# Words joined into lines of at most 80 characters; lines after the first are indented.
function Format-Wrapped {
    param([string[]] $Items, [string] $First, [string] $Indent)
    $out = New-Object System.Collections.Generic.List[string]
    $current = $First
    $empty = $true
    foreach ($item in $Items) {
        if (-not $empty -and ($current.Length + 1 + $item.Length) -gt 80) {
            $out.Add($current)
            $current = $Indent + $item
        }
        elseif ($empty) {
            $current = $current + $item
        }
        else {
            $current = "$current $item"
        }
        $empty = $false
    }
    $out.Add($current)
    $out
}

# The comments of a source file, without their comment marks: each /* */ comment, and each run of
# lines that start with //, # (not a preprocessor line), ; or @ (assembly).
function Get-CommentBlock {
    param([string[]] $Lines)
    $current = $null
    $inBlock = $false
    foreach ($row in @($Lines) + '') {
        $t = $row.Trim()
        if ($inBlock) {
            $current.Add(($t -replace '\*+/.*$', '' -replace '^\*+ ?', '').TrimEnd())
            if ($t.Contains('*/')) {
                $current -join "`n"
                $current = $null
                $inBlock = $false
            }
            continue
        }
        # Not a comment: a preprocessor line, or a Rust attribute (#[...], #![...]).
        $lineComment = $t -match '^(//|;|@|#(?![\[!]|\s*(include|define|undef|if|ifdef|ifndef|elif|else|endif|pragma|error|line)\b))'
        if ($null -ne $current -and (-not $lineComment -or $t.StartsWith('/*'))) {
            $current -join "`n"
            $current = $null
        }
        if ($t.StartsWith('/*')) {
            $current = New-Object System.Collections.Generic.List[string]
            $current.Add(($t -replace '^/\*+ ?', '' -replace '\*+/.*$', '').TrimEnd())
            if ($t.Substring(2).Contains('*/')) {
                $current -join "`n"
                $current = $null
            }
            else {
                $inBlock = $true
            }
        }
        elseif ($lineComment) {
            if ($null -eq $current) {
                $current = New-Object System.Collections.Generic.List[string]
            }
            $current.Add(($t -replace '^(//+!?|#+|;+|@+) ?', '').TrimEnd())
        }
    }
}

# The value of a key in the [package] table of a crate's Cargo.toml (cargo writes these as one-line strings).
function Get-ManifestValue {
    param([string[]] $Manifest, [string] $Key)
    $inPackage = $false
    foreach ($row in $Manifest) {
        if ($row -match '^\s*\[') {
            $inPackage = $row -match '^\s*\[package\]\s*$'
            continue
        }
        if ($inPackage -and $row -match ('^\s*' + [regex]::Escape($Key) + '\s*=\s*"((?:[^"\\]|\\.)*)"\s*$')) {
            return $Matches[1].Replace('\"', '"').Replace('\\', '\')
        }
        if ($inPackage -and $row -match ('^\s*' + [regex]::Escape($Key) + "\s*=\s*'([^']*)'\s*$")) {
            return $Matches[1]
        }
    }
    $null
}

# ---- Inputs -----------------------------------------------------------------------------------------

if (-not $VelopackVersion) {
    $tools = Get-Content -LiteralPath (Join-Path $RepoRoot '.config\dotnet-tools.json') -Raw | ConvertFrom-Json
    $VelopackVersion = $tools.tools.vpk.version
}
if (-not $VelopackCommit) {
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $nuspec = Join-Path $packages "vpk\$VelopackVersion\vpk.nuspec"
    if (-not (Test-Path -LiteralPath $nuspec)) {
        throw "No $nuspec. Run 'dotnet tool restore' first, or pass -VelopackCommit."
    }
    $VelopackCommit = ([xml](Get-Content -LiteralPath $nuspec -Raw)).package.metadata.repository.commit
}
if ($VelopackCommit -notmatch '^[0-9a-f]{40}$') {
    throw "VelopackCommit '$VelopackCommit' is not a full commit hash."
}
if (-not $OutputFile) {
    $OutputFile = Join-Path $RepoRoot 'THIRD-PARTY-NOTICES-Velopack.txt'
}
$CacheDir = [IO.Path]::GetFullPath($PSCmdlet.GetUnresolvedProviderPathFromPSPath($CacheDir))
$repoFull = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\') + '\'
if (($CacheDir.TrimEnd('\') + '\').StartsWith($repoFull, [StringComparison]::OrdinalIgnoreCase)) {
    throw "The cache folder '$CacheDir' is inside the repository. Choose a folder outside it."
}
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
if (-not (Test-Path -LiteralPath $tar)) {
    throw "$tar was not found."
}
$crateCache = Join-Path $CacheDir 'crates'
$extractRoot = Join-Path $CacheDir 'extracted'
$rustCache = Join-Path $CacheDir "rust-$RustVersion"
foreach ($folder in $crateCache, $extractRoot, $rustCache) {
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
}

$cargoLockUrl = "https://raw.githubusercontent.com/velopack/velopack/$VelopackCommit/Cargo.lock"
if (-not $CargoLock) {
    $CargoLock = Join-Path $CacheDir "Cargo-$VelopackCommit.lock"
    if (-not (Test-Path -LiteralPath $CargoLock)) {
        Get-Download $cargoLockUrl $CargoLock
    }
}

Write-Host "Velopack $VelopackVersion, commit $VelopackCommit, Rust $RustVersion"
Write-Host "Cargo.lock: $CargoLock"
Write-Host "Cache: $CacheDir"

# ---- Cargo.lock -------------------------------------------------------------------------------------

$crates = New-Object System.Collections.Generic.List[object]
$workspace = New-Object System.Collections.Generic.List[string]
$current = $null
foreach ($row in (Get-Content -LiteralPath $CargoLock) + '[[package]]') {
    if ($row -eq '[[package]]') {
        if ($current) {
            if (-not $current.Source) {
                $workspace.Add("$($current.Name) $($current.Version)")
            }
            elseif ($current.Source -ne 'registry+https://github.com/rust-lang/crates.io-index' -and
                $current.Source -ne 'sparse+https://index.crates.io/') {
                throw "$($current.Name) $($current.Version) comes from '$($current.Source)', not crates.io; this script cannot read it."
            }
            else {
                $crates.Add($current)
            }
        }
        $current = [pscustomobject]@{ Name = ''; Version = ''; Source = ''; Checksum = '' }
    }
    elseif ($current -and $row -match '^(name|version|source|checksum) = "(.*)"$') {
        $current.($Matches[1]) = $Matches[2]
    }
}
Write-Host "$($crates.Count) crates from crates.io; workspace members (Velopack's own code): $($workspace -join ', ')"

# ---- Crates -----------------------------------------------------------------------------------------

$texts = New-Object System.Collections.Generic.List[object]
# Case-sensitive: texts that differ only in case are different texts.
$textIndex = New-Object 'System.Collections.Generic.Dictionary[string,int]' -ArgumentList ([StringComparer]::Ordinal)
$results = New-Object System.Collections.Generic.List[object]
$number = 0
foreach ($crate in $crates) {
    $number++
    $id = "$($crate.Name)-$($crate.Version)"
    $archive = Join-Path $crateCache "$id.crate"
    $valid = $false
    if (Test-Path -LiteralPath $archive) {
        $valid = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -eq $crate.Checksum
    }
    if (-not $valid) {
        Write-Host "[$number/$($crates.Count)] downloading $id"
        Get-Download "https://static.crates.io/crates/$($crate.Name)/$id.crate" $archive
        $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        if ($hash -ne $crate.Checksum) {
            Remove-Item -LiteralPath $archive
            throw "$id.crate has SHA-256 $hash, but Cargo.lock says $($crate.Checksum)."
        }
    }

    $entries = @(& $tar -tf $archive)
    if ($LASTEXITCODE -ne 0) {
        throw "tar could not list $archive."
    }
    $prefix = "$id/"
    $manifestEntry = "${prefix}Cargo.toml"
    if ($entries -notcontains $manifestEntry) {
        throw "$id.crate has no Cargo.toml."
    }
    $dest = Join-Path $extractRoot $id
    if (Test-Path -LiteralPath $dest) {
        Remove-Item -LiteralPath $dest -Recurse -Force
    }
    New-Item -ItemType Directory -Path $dest | Out-Null
    & $tar -xf $archive -C $dest $manifestEntry
    if ($LASTEXITCODE -ne 0) {
        throw "tar could not extract $manifestEntry from $archive."
    }
    $manifest = @(Get-Content -LiteralPath (Join-Path $dest $manifestEntry) -Encoding UTF8)
    $licence = Get-ManifestValue $manifest 'license'
    $licenceFile = Get-ManifestValue $manifest 'license-file'
    $repository = Get-ManifestValue $manifest 'repository'

    [string[]] $wanted = @($entries | Where-Object {
            $_.StartsWith($prefix, [StringComparison]::Ordinal) -and -not $_.EndsWith('/') -and (
                ($_.Substring($_.LastIndexOf('/') + 1) -match $LicenceFilePattern) -or
                ($_.Substring($prefix.Length) -match $LicenceFolderPattern) -or
                ($licenceFile -and $_ -eq ($prefix + $licenceFile.Replace('\', '/').TrimStart('.', '/'))))
        })
    # Sorted ordinally, so Windows PowerShell and PowerShell 7 write the same file.
    [Array]::Sort($wanted, [StringComparer]::Ordinal)
    $withSources = $CrateNotes.ContainsKey($crate.Name)
    if ($withSources) {
        & $tar -xf $archive -C $dest
    }
    elseif ($wanted.Count -gt 0) {
        & $tar -xf $archive -C $dest @wanted
    }
    if ($LASTEXITCODE -ne 0) {
        throw "tar could not extract the licence files of $archive."
    }

    $found = New-Object System.Collections.Generic.List[object]
    foreach ($entry in $wanted) {
        $relative = $entry.Substring($prefix.Length)
        $text = Get-NormalizedText ([IO.File]::ReadAllBytes((Join-Path $dest $entry))) "$id/$relative"
        $found.Add([pscustomobject]@{ Label = $relative; Text = $text })
    }
    if ($withSources) {
        # Every copyright line of the source files, and each different licence statement in their
        # comments.
        $copyrights = New-Object 'System.Collections.Generic.SortedSet[string]' -ArgumentList ([StringComparer]::Ordinal)
        $statements = New-Object System.Collections.Generic.List[string]
        $statementFiles = New-Object 'System.Collections.Generic.Dictionary[string,System.Collections.Generic.List[string]]' -ArgumentList ([StringComparer]::Ordinal)
        foreach ($entry in ($entries | Where-Object { $_.StartsWith($prefix, [StringComparison]::Ordinal) -and $_ -match $SourceFilePattern })) {
            $sourceLines = [IO.File]::ReadAllLines((Join-Path $dest $entry))
            foreach ($row in $sourceLines) {
                $row = ($row.Trim() -replace '^(//+!?|#+|/\*+|\*+|;+|@+)\s*', '' -replace '\s*\*/$', '').Trim()
                if ($row -cmatch $CopyrightLinePattern) {
                    [void]$copyrights.Add($row)
                }
            }
            foreach ($comment in (Get-CommentBlock $sourceLines)) {
                $commentLines = $comment.Split("`n")
                for ($k = 0; $k -lt $commentLines.Count -and $commentLines[$k] -notmatch $LicenceStartPattern; $k++) { }
                if ($k -lt $commentLines.Count) {
                    $last = $commentLines.Count - 1
                    for ($e = $k; $e -le $last -and $commentLines[$e] -cnotmatch $LicenceEndPattern; $e++) { }
                    if ($e -le $last) {
                        for (; $e -lt $last -and $commentLines[$e + 1].Trim() -ne ''; $e++) { }
                        if ($e -eq $last -or ($commentLines[($e + 1)..$last] -join "`n") -notmatch $LicenceWordPattern) {
                            $last = $e
                        }
                    }
                    $statement = (($commentLines[$k..$last] -join "`n") -replace "`n{3,}", "`n`n").Trim([char]10)
                    if (-not $statementFiles.ContainsKey($statement)) {
                        $statements.Add($statement)
                        $statementFiles[$statement] = New-Object System.Collections.Generic.List[string]
                    }
                    if (-not $statementFiles[$statement].Contains($entry)) {
                        $statementFiles[$statement].Add($entry)
                    }
                }
            }
        }
        $found.Add([pscustomobject]@{ Label = 'copyright lines of its source files'; Text = (@($copyrights) -join "`n") })
        foreach ($statement in $statements) {
            $where = $statementFiles[$statement]
            $label = "licence statement in $($where[0].Substring($prefix.Length))"
            if ($where.Count -gt 1) {
                $label += " and $($where.Count - 1) more source files"
            }
            $found.Add([pscustomobject]@{ Label = $label; Text = $statement })
        }
    }

    $files = New-Object System.Collections.Generic.List[object]
    foreach ($item in $found) {
        $relative = $item.Label
        $text = $item.Text
        if (-not $text) {
            Write-Warning "$id/$relative is empty; skipped."
            continue
        }
        if (-not $textIndex.ContainsKey($text)) {
            $textIndex[$text] = $texts.Count
            $texts.Add([pscustomobject]@{ Text = $text; Sources = (New-Object System.Collections.Generic.List[string]) })
        }
        $textNumber = $textIndex[$text] + 1
        $texts[$textNumber - 1].Sources.Add("$($crate.Name) $($crate.Version) ($relative)")
        $files.Add([pscustomobject]@{ Path = $relative; Text = $textNumber })
    }
    Remove-Item -LiteralPath $dest -Recurse -Force

    $results.Add([pscustomobject]@{
            Name       = $crate.Name
            Version    = $crate.Version
            Licence    = $licence
            LicenceFile = $licenceFile
            Repository = $repository
            Files      = $files
        })
}

# ---- Rust standard library --------------------------------------------------------------------------

$rustFiles = New-Object System.Collections.Generic.List[object]
foreach ($name in 'COPYRIGHT', 'LICENSE-APACHE', 'LICENSE-MIT') {
    $path = Join-Path $rustCache $name
    if (-not (Test-Path -LiteralPath $path)) {
        Get-Download "https://raw.githubusercontent.com/rust-lang/rust/$RustVersion/$name" $path
    }
    $rustFiles.Add([pscustomobject]@{ Name = $name; Text = (Get-NormalizedText ([IO.File]::ReadAllBytes($path)) "Rust $name") })
}

# ---- Output -----------------------------------------------------------------------------------------

$noFiles = @($results | Where-Object { $_.Files.Count -eq 0 })
$out = New-Object System.Collections.Generic.List[string]
function Add-Lines { foreach ($item in $args) { foreach ($l in @($item)) { $out.Add([string]$l) } } }

Add-Lines 'SoundNation: third-party notices for Velopack''s Rust programs' ('=' * 62) ''
Add-Lines (Format-Wrapped -First '' -Indent '' -Items (
        ("This file is part of SoundNation's third-party notices, with THIRD-PARTY-NOTICES.txt. It covers " +
        "Velopack's programs Setup.exe, Update.exe and the launcher (SoundNation.exe in the install folder), " +
        "which are written in Rust and contain the Rust standard library and Rust crates from crates.io. They " +
        "come with the installer and the installed copy; the portable zip does not contain them.").Split(' ')))
Add-Lines ''
Add-Lines (Format-Wrapped -First '' -Indent '' -Items (
        ("This file covers every crate in Velopack's Cargo.lock at the commit below: $($crates.Count) crates. " +
        "That Cargo.lock lists the crates of all of Velopack's Rust code: its programs for Windows, Linux and " +
        "macOS, its libraries for other languages, its build scripts and its tests. Not every crate is in " +
        "every program, and many are in none of the three programs that SoundNation ships.").Split(' ')))
Add-Lines '' "Velopack:   $VelopackVersion (the vpk package, which holds the three programs)"
Add-Lines "Commit:     $VelopackCommit" "Cargo.lock: $cargoLockUrl"
Add-Lines "Rust:       $RustVersion, for the licence files of the Rust standard library"
Add-Lines 'Generated:  by build/collect-velopack-notices.ps1 in the SoundNation repository. Do not edit by hand.'
Add-Lines '' 'Contents' '  1. The Rust standard library'
Add-Lines '  2. Crates: name, version, licence, repository, and which texts of part 3 apply'
Add-Lines '  3. Licence and notice texts: each different text once, with the crates it comes from'
Add-Lines '' ''

Add-Lines $Rule "1. The Rust standard library $RustVersion" $Rule ''
Add-Lines (Format-Wrapped -First '' -Indent '' -Items (
        ("The programs contain parts of the Rust standard library (https://github.com/rust-lang/rust). Its " +
        "licence files follow, copied from the rust-lang/rust repository at $RustVersion.").Split(' ')))
foreach ($file in $rustFiles) {
    Add-Lines '' $Line $file.Name $Line '' $file.Text
}
Add-Lines '' ''

Add-Lines $Rule '2. Crates' $Rule ''
Add-Lines (Format-Wrapped -First '' -Indent '' -Items (
        ("Licence is the licence expression in the crate's Cargo.toml. Texts are the numbers of the crate's " +
        "licence and notice files in part 3.").Split(' ')))
if ($noFiles.Count -gt 0) {
    Add-Lines '' (Format-Wrapped -First '' -Indent '' -Items (
            ("$($noFiles.Count) crates have no licence file in their archive; they are listed with their " +
            'licence expression and repository: ' + (($noFiles | ForEach-Object { "$($_.Name) $($_.Version)" }) -join ', ') + '.').Split(' ')))
}
foreach ($r in $results) {
    Add-Lines '' "$($r.Name) $($r.Version)"
    $expression = if ($r.Licence) { $r.Licence } elseif ($r.LicenceFile) { "none given; see the file $($r.LicenceFile)" } else { 'none given' }
    Add-Lines "  Licence:    $expression"
    Add-Lines "  Repository: $(if ($r.Repository) { $r.Repository } else { 'none given' })"
    if ($r.Files.Count -gt 0) {
        Add-Lines (Format-Wrapped -First '  Texts:      ' -Indent '              ' -Items @(
                $r.Files | ForEach-Object { "$($_.Text) ($($_.Path))," }))
        $out[$out.Count - 1] = $out[$out.Count - 1].TrimEnd(',')
    }
    else {
        Add-Lines '  Texts:      none in the crate''s archive'
    }
    if ($CrateNotes.ContainsKey($r.Name)) {
        Add-Lines (Format-Wrapped -First '  Note:       ' -Indent '              ' -Items $CrateNotes[$r.Name].Split(' '))
    }
}
Add-Lines '' ''

Add-Lines $Rule '3. Licence and notice texts' $Rule
for ($i = 0; $i -lt $texts.Count; $i++) {
    $sources = $texts[$i].Sources
    $items = @(for ($k = 0; $k -lt $sources.Count; $k++) { if ($k -lt $sources.Count - 1) { "$($sources[$k])," } else { $sources[$k] } })
    Add-Lines '' $Line "Text $($i + 1)"
    Add-Lines (Format-Wrapped -First 'From: ' -Indent '      ' -Items $items)
    Add-Lines $Line '' $texts[$i].Text
}
Add-Lines '' $Rule 'End of the notices for Velopack''s Rust programs' $Rule

# The texts have LF line endings; the file gets CRLF throughout, like the repository's other text files on Windows.
[IO.File]::WriteAllText($OutputFile, (($out -join "`n") + "`n").Replace("`n", "`r`n"), $Utf8)

Write-Host ''
Write-Host "Wrote $OutputFile ($($texts.Count) different texts from $($results.Count) crates)."
Write-Host 'Licence expressions:'
$results | Group-Object { if ($_.Licence) { $_.Licence } else { "(none; license-file $($_.LicenceFile))" } } |
    Sort-Object Count -Descending | ForEach-Object { Write-Host ('  {0,4}  {1}' -f $_.Count, $_.Name) }
if ($noFiles.Count -gt 0) {
    Write-Host 'Crates without a licence file in their archive:'
    $noFiles | ForEach-Object { Write-Host "  $($_.Name) $($_.Version): $($_.Licence), $($_.Repository)" }
}
