param([string]$Source = 'D:\MCU\STM32\资料\FreeRTOSv202406.05-LTS')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
& (Join-Path $repo 'build.ps1')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 "/r:$repo\RTOSporter.exe" "/out:$PSScriptRoot\Integration.exe" "$PSScriptRoot\Integration.cs"
if ($LASTEXITCODE -ne 0) { throw '验证程序编译失败' }
Copy-Item -LiteralPath "$repo\RTOSporter.exe" -Destination "$PSScriptRoot\RTOSporter.exe" -Force
& $compiler /nologo /codepage:65001 "/r:$repo\RTOSporter.exe" "/out:$PSScriptRoot\DemoRegression.exe" "$PSScriptRoot\DemoRegression.cs"
if ($LASTEXITCODE -ne 0) { throw '示例任务验证程序编译失败' }
& $compiler /nologo /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/resource:$repo\src\rtosporter.cmake,rtosporter.cmake" "/resource:$repo\src\rtosporter_check.cmake,rtosporter_check.cmake" "/win32manifest:$repo\src\app.manifest" /main:StartRegression "/out:$PSScriptRoot\StartRegression.exe" "$repo\src\Program.cs" "$PSScriptRoot\StartRegression.cs"
if ($LASTEXITCODE -ne 0) { throw '界面回归程序编译失败' }
Copy-Item -LiteralPath "$repo\src\app.config" -Destination "$PSScriptRoot\StartRegression.exe.config" -Force
& "$PSScriptRoot\StartRegression.exe" $Source
if ($LASTEXITCODE -ne 0) { throw '开始按钮回归验证失败' }
$generated = Join-Path $PSScriptRoot ('generated-' + [Guid]::NewGuid().ToString('N'))
& "$PSScriptRoot\Integration.exe" $Source $generated
if ($LASTEXITCODE -ne 0) { throw '移植集成验证失败' }
$gcc = (Get-Command arm-none-eabi-gcc).Source.Replace('\','/')
$ninja = (Get-Command ninja).Source.Replace('\','/')
$cmake = (Get-Command cmake).Source
foreach ($case in Get-ChildItem -LiteralPath $generated -Directory) {
    $build = Join-Path $case.FullName 'build'
    $result = & $cmake -S $case.FullName -B $build -G Ninja '-DCMAKE_EXPORT_COMPILE_COMMANDS=ON' "-DCMAKE_MAKE_PROGRAM=$ninja" '-DCMAKE_SYSTEM_NAME=Generic' '-DCMAKE_TRY_COMPILE_TARGET_TYPE=STATIC_LIBRARY' "-DCMAKE_C_COMPILER=$gcc" "-DCMAKE_ASM_COMPILER=$gcc" 2>&1
    if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw "配置失败：$($case.Name)" }
    $result = & $cmake --build $build 2>&1
    if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw "ARM 编译失败：$($case.Name)" }
    Write-Host "$($case.Name)：ARM 内核、中断桥接编译及可重定位链接通过"
    # 模拟 CubeMX 恢复完整中断模板；只构建，验证原文件字节完全不变。
    $irq = Join-Path $case.FullName 'Core\Src\stm32_test_it.c'
    $config = Join-Path $case.FullName 'Core\Inc\FreeRTOSConfig.h'
    $configBefore = [IO.File]::ReadAllText($config)
    $regenerated = "#include `"main.h`"`nvoid HardFault_Handler(void) {} void TIM4_IRQHandler(void) {}`nvoid SVC_Handler(void) { /* USER CODE BEGIN SVC_IRQn 0 */ }`nvoid PendSV_Handler(void) { }`nvoid SysTick_Handler(void) { HAL_IncTick(); HAL_SYSTICK_IRQHandler(); }`nvoid OtherIRQ_Handler(void) { /* 保留其他中断 */ }`n"
    [IO.File]::WriteAllText($irq, $regenerated)
    $result = & $cmake --build $build 2>&1
    if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw "再生成后构建失败：$($case.Name)" }
    foreach ($entry in (Get-Content -Raw -LiteralPath (Join-Path $build 'compile_commands.json') | ConvertFrom-Json)) {
        $renamed = $entry.command.Contains('SVC_Handler=RTOSporter_Unused_SVC_Handler')
        if ($entry.file.EndsWith('stm32_test_it.c')) {
            if (-not $renamed) { throw '中断源文件没有获得局部改名定义' }
            if ($case.Name -eq 'case2' -and -not $entry.command.Contains('ORIGINAL_IRQ_FLAG=1')) { throw '覆盖了对象库原有的源文件定义' }
        } elseif ($renamed) { throw '中断改名定义泄漏到其他编译单元' }
    }
    if ([IO.File]::ReadAllText($config) -ne $configBefore) { throw '配置恢复不一致' }
    $patched = [IO.File]::ReadAllText($irq)
    if ($patched -ne $regenerated) { throw '构建改写了 CubeMX 中断文件' }
    $bridge = Join-Path $case.FullName 'FreeRTOS\freertos_interrupts.c'
    if (-not ([IO.File]::ReadAllText($bridge).Contains('HAL_SYSTICK_IRQHandler();'))) { throw '再生成后丢失 HAL 回调' }
    if ($case.Name -eq 'case0') {
        $timebase = Join-Path $case.FullName 'Core\Src\stm32_test_hal_timebase_tim.c'
        [IO.File]::WriteAllText($timebase, '/* 模拟启用 HAL 定时器时基 */')
        $result = & $cmake --build $build 2>&1
        if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw 'HAL 时基切换后构建失败' }
        if (-not [IO.File]::ReadAllText((Join-Path $build 'build.ninja')).Contains('RTOSPORTER_HAL_TIMER=1')) { throw '未按定时器时基更新编译配置' }
        $custom = 'void SVC_Handler(void) { CustomLogic(); }'
        [IO.File]::WriteAllText($irq, $custom)
        $result = & $cmake --build $build 2>&1
        if ($LASTEXITCODE -eq 0 -or [IO.File]::ReadAllText($irq) -ne $custom) { throw '自定义中断未被保护' }
        [IO.File]::WriteAllText($irq, $patched)
        $result = & $cmake --build $build 2>&1
        if ($LASTEXITCODE -ne 0) { $result | Write-Output; throw '恢复标准中断后构建失败' }
    }
    if ((Get-ChildItem -LiteralPath (Join-Path $case.FullName 'FreeRTOS移植备份') -Directory).Count -ne 3) { throw '构建新增了备份目录' }
    Write-Host "$($case.Name)：模拟再生成后通过 ARM 链接，中断文件与配置均未修改，无额外助手或备份"
}
Write-Host "验证完成；保留测试工程供检查：$generated"
& (Join-Path $PSScriptRoot 'link-check.ps1') -Fixtures $generated -Source $Source
if (-not $?) { throw '完整 ELF 自检验证失败' }
