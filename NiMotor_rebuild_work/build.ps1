$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The x64 .NET Framework C# compiler is required.'
}

$binaryRoot = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $binaryRoot -Force | Out-Null

# 源码用 UTF-8 读取，所有程序集按 x64 构建。
function Compile-Assembly(
    [string]$assemblyName,
    [string]$sourceFolder,
    [string[]]$references,
    [string]$target = 'library',
    [string]$mainClass = ''
) {
    $sourceDirectory = Join-Path $PSScriptRoot $sourceFolder
    $sourcePaths = @(Get-ChildItem -LiteralPath $sourceDirectory -Filter '*.cs' |
        ForEach-Object { $_.FullName })
    $extension = if ($target -eq 'exe' -or $target -eq 'winexe') { 'exe' } else { 'dll' }
    $output = Join-Path $binaryRoot ($assemblyName + '.' + $extension)
    $compilerArgs = @(
        '/nologo'
        '/utf8output'
        '/codepage:65001'
        '/platform:x64'
        '/optimize+'
        "/target:$target"
        "/out:$output"
    )
    $compilerArgs += @($references | ForEach-Object { '/reference:' + $_ })

    if ($mainClass) {
        $compilerArgs += "/main:$mainClass"
    }
    if ($target -eq 'winexe' -or $assemblyName -eq 'OriginalLayoutTests') {
        $manifest = Join-Path $PSScriptRoot 'Desktop\app.manifest'
        $compilerArgs += "/win32manifest:$manifest"
    }

    & $compiler @compilerArgs @sourcePaths
    if ($LASTEXITCODE -ne 0) {
        throw ('Build failed: ' + $assemblyName)
    }
}

function Invoke-Verification(
    [string]$testName,
    [string]$errorMessage,
    [string[]]$testArguments = @()
) {
    & (Join-Path $binaryRoot "$testName.exe") @testArguments
    if ($LASTEXITCODE -ne 0) {
        throw $errorMessage
    }
}

# 先生成被引用的基础程序集，再生成客户端及测试程序。
$coreLibrary = Join-Path $binaryRoot 'NiMotor.Core.dll'
Compile-Assembly 'NiMotor.Core' 'Core' @('System.dll', 'System.Core.dll')
Compile-Assembly 'NiMotor.Daq' 'Daq' @('System.dll', $coreLibrary)
Compile-Assembly 'NiMotor.Application' 'Application' @('System.dll', 'System.Core.dll', $coreLibrary)
Compile-Assembly 'NiMotor.Persistence' 'Persistence' @(
    'System.dll'
    'System.Core.dll'
    'System.Runtime.Serialization.dll'
    'System.Web.Extensions.dll'
    $coreLibrary
)
Compile-Assembly 'NiMotor.WinForms' 'WinForms' @(
    'System.dll'
    'System.Core.dll'
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    'System.Windows.Forms.DataVisualization.dll'
    $coreLibrary
)

$testReferences = @(
    'System.dll'
    'System.Core.dll'
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    'System.Windows.Forms.DataVisualization.dll'
    $coreLibrary
    (Join-Path $binaryRoot 'NiMotor.Daq.dll')
    (Join-Path $binaryRoot 'NiMotor.WinForms.dll')
    (Join-Path $binaryRoot 'NiMotor.Application.dll')
    (Join-Path $binaryRoot 'NiMotor.Persistence.dll')
)
$desktopReferences = $testReferences + @('System.Web.Extensions.dll')
Compile-Assembly 'NiMotor控制台' 'Desktop' $desktopReferences 'winexe' 'NiMotor.Desktop.Program'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Desktop\NiMotor控制台.exe.config') -Destination $binaryRoot -Force
$testReferences += (Join-Path $binaryRoot 'NiMotor控制台.exe')
Compile-Assembly 'CoreTests' 'Tests' $testReferences 'exe' 'CoreTests'
Compile-Assembly 'FlowTests' 'Tests' $testReferences 'exe' 'FlowTests'
Compile-Assembly 'DesktopTests' 'Tests' $testReferences 'exe' 'DesktopTests'
Compile-Assembly 'UiTests' 'Tests' $testReferences 'exe' 'UiTests'
Compile-Assembly 'FieldDataTests' 'Tests' ($testReferences + @('System.Web.Extensions.dll')) 'exe' 'FieldDataTests'
Compile-Assembly 'HardwareOnlyTests' 'Tests' $testReferences 'exe' 'HardwareOnlyTests'
Compile-Assembly 'OriginalLayoutTests' 'Tests' $testReferences 'exe' 'OriginalLayoutTests'

# 自动执行的用例不操作真实 NI 设备。现场文件回放需另行传入指定的 CSV。
Invoke-Verification 'CoreTests' 'C# verification failed.'
Invoke-Verification 'FlowTests' 'C# acquisition flow verification failed.'
Invoke-Verification 'DesktopTests' 'C# desktop integration verification failed.'
Invoke-Verification 'UiTests' 'C# user interface verification failed.' @((Join-Path $PSScriptRoot '验证记录'))
Invoke-Verification 'HardwareOnlyTests' 'Hardware-only deployment checks failed.'
Invoke-Verification 'OriginalLayoutTests' 'Original layout checks failed.'
