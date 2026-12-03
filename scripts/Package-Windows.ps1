[CmdletBinding()]
param([string]$OutputPath)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$destination = $null
if ($OutputPath) {
    $destination = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath))
    if (Test-Path -LiteralPath $destination) { throw 'Choose a ZIP output path that does not already exist.' }
}

$built = Join-Path $root 'bin/Baton.exe'
$binary = $null
foreach ($item in @(& (Join-Path $root 'Build.ps1') -OutputPath $built)) {
    if ($item -is [System.IO.FileInfo]) { $binary = $item }
    elseif ($null -ne $item) { Write-Host $item }
}
if ($null -eq $binary) { $binary = Get-Item -LiteralPath $built }
$productVersion = $binary.VersionInfo.ProductVersion
if ($binary.VersionInfo.ProductName -ne 'Baton' -or [string]::IsNullOrWhiteSpace($productVersion)) {
    throw 'Expected a valid Baton executable.'
}
if (!$destination) {
    $destination = [IO.Path]::GetFullPath((Join-Path $root "bin/Baton-$productVersion-Windows.zip"))
    if (Test-Path -LiteralPath $destination) { throw 'Choose a ZIP output path that does not already exist.' }
}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$stage = [IO.Path]::GetFullPath((Join-Path $tempRoot ('baton-package-' + [Guid]::NewGuid().ToString('N'))))
if ([IO.Path]::GetDirectoryName($stage) -ne $tempRoot) { throw 'Invalid package staging path.' }
$wrapperName = "Baton-$productVersion"
$wrapper = Join-Path $stage $wrapperName
$zip = Join-Path $stage 'package.zip'
[IO.Directory]::CreateDirectory($wrapper) | Out-Null
try {
    [IO.File]::Copy($binary.FullName, (Join-Path $wrapper 'Baton.exe'))
    [IO.File]::Copy((Join-Path $root 'LICENSE'), (Join-Path $wrapper 'LICENSE'))
    [IO.File]::Copy((Join-Path $root 'docs/MarkdownNotices.txt'), (Join-Path $wrapper 'MarkdownNotices.txt'))
    [IO.Compression.ZipFile]::CreateFromDirectory($wrapper, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $expected = @("$wrapperName/Baton.exe","$wrapperName/LICENSE","$wrapperName/MarkdownNotices.txt") | Sort-Object
        $entries = @($archive.Entries | ForEach-Object { $_.FullName.Replace('\','/') } | Sort-Object)
        if (Compare-Object $expected $entries) { throw 'Unexpected package contents.' }
    } finally { $archive.Dispose() }
    [IO.File]::Copy($zip, $destination)
} finally {
    if ([IO.Path]::GetDirectoryName($stage) -eq $tempRoot -and (Test-Path -LiteralPath $stage)) {
        Remove-Item -LiteralPath $stage -Recurse -ErrorAction SilentlyContinue
    }
}
Get-Item -LiteralPath $destination