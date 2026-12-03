$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Compilateur .NET Framework 4.x introuvable.'
}

$sources = @('WampAssistant.cs', 'WampAssistant.Layout.cs', 'WampAssistant.Core.cs', 'WampAssistant.Options.cs', 'WampAssistant.Sql.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$output = Join-Path $PSScriptRoot 'WampAssistant.exe'
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:Microsoft.CSharp.dll',
    '/r:System.IO.Compression.dll', "/out:$output")
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation ($LASTEXITCODE)." }
Write-Output $output
