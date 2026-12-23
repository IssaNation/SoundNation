<#
.SYNOPSIS
Writes src\SoundNation.Audio\VoiceInput\Effects\Model\rnnoise-little.bin: the weights of RNNoise's "little" model.

.DESCRIPTION
RNNoise publishes its trained model as C source code in an archive, which RNNoise's own build downloads. This
script checks the archive against the SHA-256 in its name, reads the numbers that the quantized network uses from
src/rnnoise_data_little.c, and writes them one after the other, without a header. The result is the same byte for
byte on every run. The README beside the file describes the format.

Needs Windows PowerShell 5.1 or PowerShell 7 and tar.exe (part of Windows 10 and later).

.PARAMETER Archive
The archive, downloaded from
https://media.xiph.org/rnnoise/models/rnnoise_data-0a8755f8e2d834eff6a54714ecc7d75f9932e845df35f8b59bc52a7cfe6e8b37.tar.gz

.PARAMETER OutputFile
Default: the file in the repository.

.EXAMPLE
.\build\convert-rnnoise-weights.ps1 -Archive $env:TEMP\rnnoise_data-0a8755f8e2d834eff6a54714ecc7d75f9932e845df35f8b59bc52a7cfe6e8b37.tar.gz
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Archive,

    [string] $OutputFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ArchiveHash = '0a8755f8e2d834eff6a54714ecc7d75f9932e845df35f8b59bc52a7cfe6e8b37'

if (-not $OutputFile) {
    $OutputFile = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\SoundNation.Audio\VoiceInput\Effects\Model\rnnoise-little.bin'
}
# .NET has its own current folder, so it gets full paths only.
$OutputFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)

# The arrays in the order the network uses them. 'conv2_index' is not in the C file, see below.
$Arrays = @('conv1_weights_float', 'conv1_bias', 'conv2_subias', 'conv2_scale', 'conv2_index', 'conv2_weights_int8')
foreach ($gru in 'gru1', 'gru2', 'gru3') {
    $Arrays += "${gru}_input_subias", "${gru}_input_scale", "${gru}_input_weights_idx", "${gru}_input_weights_int8"
    $Arrays += "${gru}_recurrent_subias", "${gru}_recurrent_scale", "${gru}_recurrent_weights_diag",
        "${gru}_recurrent_weights_idx", "${gru}_recurrent_weights_int8"
}
$Arrays += 'dense_out_weights_float', 'dense_out_bias', 'vad_dense_weights_float', 'vad_dense_bias'

if ((Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ne $ArchiveHash) {
    throw "$Archive is not the archive with the SHA-256 $ArchiveHash."
}

$work = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
New-Item -ItemType Directory -Path $work | Out-Null
try {
    # By its full path: another tar, such as Git's, reads the C: of a path as the name of a computer.
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xzf $Archive -C $work 'src/rnnoise_data_little.c'
    if ($LASTEXITCODE -ne 0) {
        throw "tar.exe failed with exit code $LASTEXITCODE."
    }

    $converted = @{}
    $name = $null
    foreach ($line in [IO.File]::ReadLines((Join-Path $work 'src\rnnoise_data_little.c'))) {
        if ($null -ne $name) {
            if ($line -ne '};') {
                [void] $text.Append($line)
                continue
            }
            $numbers = $text.ToString().Split([char[]] ", `t", [StringSplitOptions]::RemoveEmptyEntries)
            if ($numbers.Length -ne $count) {
                throw "$name has $($numbers.Length) numbers instead of $count."
            }
            $bytes = New-Object System.IO.MemoryStream
            $writer = New-Object System.IO.BinaryWriter -ArgumentList $bytes
            $culture = [Globalization.CultureInfo]::InvariantCulture
            switch ($type) {
                'float' { foreach ($number in $numbers) { $writer.Write([float]::Parse($number.TrimEnd('f'), $culture)) } }
                'int' { foreach ($number in $numbers) { $writer.Write([uint16]::Parse($number, $culture)) } }
                'opus_int8' { foreach ($number in $numbers) { $writer.Write([sbyte]::Parse($number, $culture)) } }
            }
            $converted[$name] = $bytes.ToArray()
            $name = $null
        }
        elseif ($line -match '^static const (float|int|opus_int8) (\w+)\[(\d+)\] = \{$' -and $Arrays -contains $Matches[2]) {
            $type = $Matches[1]
            $name = $Matches[2]
            $count = [int] $Matches[3]
            $text = New-Object System.Text.StringBuilder
        }
    }

    # The second layer has every weight, the recurrent layers only some blocks of them and an index that says which.
    # With an index that names every block it has the same format, and one function computes them all.
    $bytes = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter -ArgumentList $bytes
    for ($row = 0; $row -lt 384; $row += 8) {
        $writer.Write([uint16] (384 / 4))
        for ($column = 0; $column -lt 384; $column += 4) {
            $writer.Write([uint16] $column)
        }
    }
    $converted['conv2_index'] = $bytes.ToArray()

    $output = New-Object System.IO.MemoryStream
    foreach ($array in $Arrays) {
        if (-not $converted.ContainsKey($array)) {
            throw "The C file has no array $array."
        }
        $output.Write($converted[$array], 0, $converted[$array].Length)
    }
    [IO.File]::WriteAllBytes($OutputFile, $output.ToArray())
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}

Write-Host "$OutputFile, $((Get-Item -LiteralPath $OutputFile).Length) bytes"
Write-Host "SHA-256 $((Get-FileHash -LiteralPath $OutputFile -Algorithm SHA256).Hash.ToLowerInvariant())"
