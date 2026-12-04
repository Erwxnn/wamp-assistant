param([string]$OutputPath = (Join-Path $PSScriptRoot 'WampAssistant.exe'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Compilateur .NET Framework 4.x introuvable.'
}

$sources = @('WampAssistant.cs', 'WampAssistant.Layout.cs', 'WampAssistant.Core.cs', 'WampAssistant.Options.cs', 'WampAssistant.Sql.cs',
    'WampAssistant.Automatic.cs', 'WampAssistant.AutomaticForm.cs', 'WampAssistant.Apache.cs', 'WampAssistant.Prerequisites.cs',
    'WampAssistant.Restart.cs', 'WampAssistant.Desktop.cs', 'WampAssistant.Addons.cs', 'WampAssistant.AddonsForm.cs',
    'WampAssistant.DialogStyle.cs', 'WampAssistant.Tools.cs', 'WampAssistant.ToolsForm.cs', 'WampAssistant.UpdateDialog.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$outputDirectory = Split-Path -Parent $output
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory | Out-Null
}
$icon = Join-Path $PSScriptRoot 'WampAssistant.ico'
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/win32icon:$icon",
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:Microsoft.CSharp.dll',
    '/r:System.IO.Compression.dll', '/r:System.ServiceProcess.dll', '/r:System.Xml.Linq.dll', '/r:System.Management.dll', "/out:$output")
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation ($LASTEXITCODE)." }
Write-Output $output
