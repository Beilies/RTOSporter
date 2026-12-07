param([string]$Source = 'D:\MCU\STM32\资料\FreeRTOSv202406.05-LTS')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
& (Join-Path $repo 'build.ps1')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 "/r:$repo\RTOSporter.exe" "/out:$PSScriptRoot\Integration.exe" "$PSScriptRoot\Integration.cs"
if ($LASTEXITCODE -ne 0) { throw '验证程序编译失败' }
Copy-Item -LiteralPath "$repo\RTOSporter.exe" -Destination "$PSScriptRoot\RTOSporter.exe" -Force
$generated = Join-Path $PSScriptRoot ('generated-' + [Guid]::NewGuid().ToString('N'))
& "$PSScriptRoot\Integration.exe" $Source $generated
if ($LASTEXITCODE -ne 0) { throw '移植集成验证失败' }
$gcc = (Get-Command arm-none-eabi-gcc).Source.Replace('\','/')
$ninja = (Get-Command ninja).Source.Replace('\','/')
$cmake = (Get-Command cmake).Source
foreach ($case in Get-ChildItem -LiteralPath $generated -Directory) {
    $build = Join-Path $case.FullName 'build'
    $result = & $cmake -S $case.FullName -B $build -G Ninja "-DCMAKE_MAKE_PROGRAM=$ninja" '-DCMAKE_SYSTEM_NAME=Generic' '-DCMAKE_TRY_COMPILE_TARGET_TYPE=STATIC_LIBRARY' "-DCMAKE_C_COMPILER=$gcc" "-DCMAKE_ASM_COMPILER=$gcc" 2>&1
    if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw "配置失败：$($case.Name)" }
    $result = & $cmake --build $build 2>&1
    if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw "ARM 编译失败：$($case.Name)" }
    Write-Host "$($case.Name)：ARM 内核、中断桥接编译及可重定位链接通过"
}
Write-Host "验证完成；保留测试工程供检查：$generated"
