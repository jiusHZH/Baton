[CmdletBinding()]
param(
    [string]$OutputPath = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $PSScriptRoot 'bin/Baton.exe'
}
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$output = [System.IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath))
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($output)) | Out-Null
$markdownAssemblies = @(& (Join-Path $PSScriptRoot 'scripts/RestoreMarkdown.ps1') -Cache (Join-Path $PSScriptRoot 'bin/markdown'))

$sourceFiles = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'scripts/build-sources.txt') |
    ForEach-Object { $_.Trim() } |
    Where-Object { $_ -and -not $_.StartsWith('#') } |
    ForEach-Object { Join-Path $PSScriptRoot $_ }

$arguments = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    "/out:$output",
    ("/reference:" + (Join-Path $wpf 'WindowsBase.dll')),
    ("/reference:" + (Join-Path $wpf 'PresentationCore.dll')),
    ("/reference:" + (Join-Path $wpf 'PresentationFramework.dll')),
    ("/reference:" + (Join-Path $framework 'System.Xaml.dll')),
    ("/reference:" + (Join-Path $framework 'System.Runtime.Serialization.dll')),
    ("/reference:" + (Join-Path $framework 'System.Web.Extensions.dll')),
    ("/reference:" + (Join-Path $framework 'System.Windows.Forms.dll')),
    ("/reference:" + (Join-Path $framework 'System.Drawing.dll')),
    ("/win32manifest:" + (Join-Path $PSScriptRoot 'src/Preview.manifest')),
    ("/win32icon:" + (Join-Path $PSScriptRoot 'assets/Baton.ico')),
    ("/resource:" + (Join-Path $PSScriptRoot 'assets/Baton.ico') + ',Baton.ico'),
    ("/resource:" + (Join-Path $PSScriptRoot 'assets/deepseek.png') + ',DeepSeek.png'),
    ("/resource:" + (Join-Path $PSScriptRoot 'src/Preview.xaml') + ',Preview.xaml'),
    ("/resource:" + (Join-Path $PSScriptRoot 'src/Pane.xaml') + ',Pane.xaml'),
    ("/resource:" + (Join-Path $PSScriptRoot 'src/AgentBridge.cjs') + ',AgentBridge.cjs'),
    ("/resource:" + (Join-Path $PSScriptRoot 'docs/MarkdownNotices.txt') + ',Markdown.Notices.txt')
) + $sourceFiles
foreach ($assembly in $markdownAssemblies) {
    $arguments += "/reference:$assembly"
    $arguments += "/resource:$assembly,Markdown.$([IO.Path]::GetFileName($assembly))"
}
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Compiler exited with code $LASTEXITCODE" }
Get-Item -LiteralPath $output
