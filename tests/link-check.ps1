param([Parameter(Mandatory=$true)][string]$Fixtures,[string]$Source='D:\MCU\STM32\资料\FreeRTOSv202406.05-LTS')
$ErrorActionPreference='Stop'
$gcc=(Get-Command arm-none-eabi-gcc).Source.Replace('\','/')
$ninja=(Get-Command ninja).Source.Replace('\','/')
$objcopy=(Get-Command arm-none-eabi-objcopy).Source
$nm=(Get-Command arm-none-eabi-nm).Source
$root=Join-Path $PSScriptRoot ('generated-link-'+[guid]::NewGuid().ToString('N'))
foreach($mode in @('INTERFACE','OBJECT','STATIC')) {
    $fixtureSource=Join-Path $Fixtures $(if($mode -eq 'INTERFACE'){'case1'}else{'case2'})
    $case=Join-Path $root $mode
    New-Item -ItemType Directory -Path $case -Force | Out-Null
    foreach($name in @('Core','FreeRTOS','cmake','CMakeLists.txt')) { Copy-Item -LiteralPath (Join-Path $fixtureSource $name) -Destination $case -Recurse }
    if($mode -eq 'INTERFACE') {
        & (Join-Path $PSScriptRoot 'DemoRegression.exe') $Source $case
        if($LASTEXITCODE -ne 0) { throw '示例任务回归失败' }
        [IO.File]::AppendAllText((Join-Path $case 'Core/Inc/main.h'), "`nvoid Error_Handler(void);`n")
    }
    $cmakeFile=Join-Path $case 'CMakeLists.txt'
    $cmakeText=[IO.File]::ReadAllText($cmakeFile).Replace('-Wl,-r -Wl,--no-gc-sections','-T${CMAKE_CURRENT_SOURCE_DIR}/memory.ld -Wl,--gc-sections -Wl,-e,Reset_Handler -lgcc')
    $cmakeText += "`ntarget_sources(check PRIVATE startup.S stubs.c)`ntarget_compile_options(check PRIVATE -ffunction-sections -fdata-sections -fno-builtin)`n"
    [IO.File]::WriteAllText($cmakeFile,$cmakeText)
    if($mode -eq 'STATIC') {
        $sub=Join-Path $case 'cmake/stm32cubemx/CMakeLists.txt'
        [IO.File]::WriteAllText($sub,[IO.File]::ReadAllText($sub).Replace(' OBJECT ',' STATIC '))
    }
    [IO.File]::WriteAllText((Join-Path $case 'memory.ld'),@'
MEMORY { FLASH (rx) : ORIGIN = 0x08000000, LENGTH = 128K
         RAM (rwx) : ORIGIN = 0x20000000, LENGTH = 20K }
SECTIONS {
 .isr_vector : { KEEP(*(.isr_vector)) } > FLASH
 .text : { *(.text*) *(.rodata*) } > FLASH
 .data : { *(.data*) } > RAM AT > FLASH
 .bss : { *(.bss*) *(COMMON) } > RAM
}
'@)
    [IO.File]::WriteAllText((Join-Path $case 'startup.S'),@'
.syntax unified
.thumb
.section .isr_vector,"a",%progbits
.word 0x20005000
.word Reset_Handler
.word HardFault_Handler
.word SVC_Handler
.word PendSV_Handler
.word SysTick_Handler
.word TIM4_IRQHandler
.word OtherIRQ_Handler
.text
.global Reset_Handler
.thumb_func
Reset_Handler:
 b main
.thumb_func
Default_Handler:
 b .
.weak HardFault_Handler
.thumb_set HardFault_Handler,Default_Handler
.weak SVC_Handler
.thumb_set SVC_Handler,Default_Handler
.weak PendSV_Handler
.thumb_set PendSV_Handler,Default_Handler
.weak SysTick_Handler
.thumb_set SysTick_Handler,Default_Handler
.weak TIM4_IRQHandler
.thumb_set TIM4_IRQHandler,Default_Handler
.weak OtherIRQ_Handler
.thumb_set OtherIRQ_Handler,Default_Handler
'@)
    [IO.File]::WriteAllText((Join-Path $case 'stubs.c'),@'
#include <stddef.h>
void *memset(void *p,int c,size_t n) { unsigned char *s=p; while(n--) *s++=(unsigned char)c; return p; }
void *memcpy(void *d,const void *s,size_t n) { unsigned char *a=d; const unsigned char *b=s; while(n--) *a++=*b++; return d; }
'@)
    if($mode -eq 'INTERFACE') {
        [IO.File]::AppendAllText((Join-Path $case 'stubs.c'), "`nunsigned long SystemCoreClock=72000000;`nvoid HAL_IncTick(void) {} void HAL_SYSTICK_IRQHandler(void) {} void Error_Handler(void) { for (;;) {} }`n")
    }
    $build=Join-Path $case 'build'
    $result=& cmake -S $case -B $build -G Ninja "-DCMAKE_MAKE_PROGRAM=$ninja" '-DCMAKE_SYSTEM_NAME=Generic' '-DCMAKE_TRY_COMPILE_TARGET_TYPE=STATIC_LIBRARY' "-DCMAKE_C_COMPILER=$gcc" "-DCMAKE_ASM_COMPILER=$gcc" '-DCMAKE_NM=' 2>&1
    if($mode -eq 'STATIC') {
        if($LASTEXITCODE -eq 0 -or -not ($result -join "`n").Contains('静态归档')) { $result; throw '未拒绝静态归档中断对象' }
        Write-Host 'STATIC：配置阶段拒绝中断静态归档，通过'; continue
    }
    if($LASTEXITCODE -ne 0) { $result; throw '完整 ELF 配置失败' }
    $result=& cmake --build $build 2>&1
    if($LASTEXITCODE -ne 0) { $result; throw '完整 ELF 构建失败' }
    $elf=Join-Path $build 'check'
    $symbols=(& $nm $elf) -join "`n"
    $vectors=Join-Path $build 'vectors.bin'
    & $objcopy --dump-section ".isr_vector=$vectors" $elf
    if($LASTEXITCODE -ne 0) { throw '无法导出向量表' }
    $bytes=[IO.File]::ReadAllBytes($vectors)
    $index=2
    foreach($handler in @('HardFault_Handler','SVC_Handler','PendSV_Handler','SysTick_Handler','TIM4_IRQHandler','OtherIRQ_Handler')) {
        if($symbols -notmatch "(?m)^([0-9a-fA-F]+) T $handler`$") { throw "缺失强符号 $handler" }
        $address=[Convert]::ToUInt32($Matches[1],16) -bor 1
        if([BitConverter]::ToUInt32($bytes,4*$index) -ne $address) { throw "向量表入口错误：$handler" }; $index++
    }
    Write-Host "$mode：完整 ELF、强符号、实际向量表地址及 nm 自动定位通过"
    $result=& cmake "-DNM=not-a-real-nm-tool" "-DELF=$elf" '-DREQUIRED_IRQS=SVC_Handler' -P (Join-Path $case 'FreeRTOS/rtosporter_check.cmake') 2>&1
    if($LASTEXITCODE -eq 0) { throw '无效 nm 未触发失败' }
    $irq=Join-Path $case 'Core/Src/stm32_test_it.c'
    [IO.File]::WriteAllText($irq,[IO.File]::ReadAllText($irq).Replace('void HardFault_Handler(void) {}',''))
    $result=& cmake --build $build 2>&1
    if($LASTEXITCODE -eq 0 -or -not ($result -join "`n").Contains('不是强符号')) { $result; throw '弱中断负例未触发构建失败' }
    Write-Host "$mode：移除 HardFault 强定义后，链接后检查阻止构建，通过"
}
