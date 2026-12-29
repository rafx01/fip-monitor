# Compila o FIP Monitor com o compilador C# que já vem no Windows (.NET Framework 4.x).
# -OutDir permite compilar em outra pasta (por exemplo, enquanto o app está aberto e o .exe está em uso).
param([string]$OutDir)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe não encontrado em $csc" }

$dist = if ($OutDir) { $OutDir } else { Join-Path $root 'dist' }
New-Item -ItemType Directory -Force $dist | Out-Null

# metadados do WinRT (controle de mídia do Windows, usado no S6) e as fachadas do .NET que eles exigem
$fw = Split-Path $csc
$wm = Join-Path $env:WINDIR 'System32\WinMetadata'

& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /out:"$dist\FipMonitor.exe" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.ServiceProcess.dll /r:System.Xml.dll `
    /r:"$wm\Windows.Foundation.winmd" /r:"$wm\Windows.Media.winmd" /r:"$wm\Windows.Storage.winmd" `
    /r:"$fw\System.Runtime.dll" /r:"$fw\System.Threading.Tasks.dll" /r:"$fw\System.Runtime.InteropServices.WindowsRuntime.dll" `
    "$root\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "a compilação falhou (código $LASTEXITCODE)" }
Write-Host "OK: $dist\FipMonitor.exe"
