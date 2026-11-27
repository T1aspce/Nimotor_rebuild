# 编译六个正式工程；输出位于本目录 bin，不连接硬件。
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(-not (Test-Path -LiteralPath $compiler)){throw '未找到 64 位 .NET Framework C# 编译器。'}
$binaryRoot=Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $binaryRoot -Force | Out-Null

# 按依赖顺序调用系统编译器，无需下载 NuGet 包。
function Compile-Assembly([string]$assemblyName,[string]$sourceFolder,[string[]]$references,[string]$target='library',[string]$mainClass='') {
    $sourcePaths=@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $sourceFolder) -Filter '*.cs' | ForEach-Object {$_.FullName})
    $extension=if($target -eq 'exe' -or $target -eq 'winexe'){'exe'}else{'dll'}
    $compilerArgs=@('/nologo','/utf8output','/codepage:65001','/platform:x64','/optimize+',('/target:'+$target),('/out:'+(Join-Path $binaryRoot ($assemblyName+'.'+$extension))))
    $compilerArgs+=@($references | ForEach-Object {'/reference:'+$_})
    if($mainClass){$compilerArgs+=('/main:'+$mainClass)}
    if($target -eq 'winexe'){$compilerArgs+=('/win32manifest:'+(Join-Path $PSScriptRoot 'Desktop\app.manifest'))}
    & $compiler @compilerArgs @sourcePaths
    if($LASTEXITCODE -ne 0){throw ('编译失败：'+$assemblyName)}
}
Compile-Assembly 'NiMotor.Core' 'Core' @('System.dll','System.Core.dll')
Compile-Assembly 'NiMotor.Daq' 'Daq' @('System.dll',(Join-Path $binaryRoot 'NiMotor.Core.dll'))
Compile-Assembly 'NiMotor.Application' 'Application' @('System.dll','System.Core.dll',(Join-Path $binaryRoot 'NiMotor.Core.dll'))
Compile-Assembly 'NiMotor.Persistence' 'Persistence' @('System.dll','System.Core.dll','System.Runtime.Serialization.dll','System.Web.Extensions.dll',(Join-Path $binaryRoot 'NiMotor.Core.dll'))
Compile-Assembly 'NiMotor.WinForms' 'WinForms' @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Windows.Forms.DataVisualization.dll',(Join-Path $binaryRoot 'NiMotor.Core.dll'))
$references=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Windows.Forms.DataVisualization.dll',(Join-Path $binaryRoot 'NiMotor.Core.dll'),(Join-Path $binaryRoot 'NiMotor.Daq.dll'),(Join-Path $binaryRoot 'NiMotor.WinForms.dll'),(Join-Path $binaryRoot 'NiMotor.Application.dll'),(Join-Path $binaryRoot 'NiMotor.Persistence.dll'))
Compile-Assembly 'NiMotor控制台' 'Desktop' ($references+@('System.Web.Extensions.dll')) 'winexe' 'NiMotor.Desktop.Program'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Desktop\NiMotor控制台.exe.config') -Destination $binaryRoot -Force

Write-Output "编译完成，运行 bin\NiMotor控制台.exe。"
