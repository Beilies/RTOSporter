using System;
using System.IO;
using System.Linq;
using RtosPorter;
class Integration
{
    static void Check(bool b,string message) { if(!b)throw new Exception(message); }
    public static int Main(string[] args)
    {
        try { return Run(args); }
        catch(Exception e) { Console.WriteLine("集成验证失败："+e.GetType().Name+"："+e.Message); if(e.InnerException!=null)Console.WriteLine(e.InnerException.Message); return 1; }
    }
    static int Run(string[] args)
    {
        string source=args[0], root=args[1]; Directory.CreateDirectory(root);
        int count=0;
        foreach(Chip chip in Chip.All) foreach(bool timers in new[]{false,true}) {
            string p=Path.Combine(root,"case"+count++);Directory.CreateDirectory(Path.Combine(p,"Core/Inc"));Directory.CreateDirectory(Path.Combine(p,"Core/Src"));
            string cpu="-mcpu="+(chip.Port=="ARM_CM3"?"cortex-m3":"cortex-m4 -mfpu=fpv4-sp-d16 -mfloat-abi=hard")+" -mthumb";
            File.WriteAllText(Path.Combine(p,"CMakeLists.txt"),"cmake_minimum_required(VERSION 3.22)\nproject(check C ASM)\nadd_executable(check Core/Src/main.c Core/Src/stm32_test_it.c)\ntarget_compile_options(check PRIVATE "+cpu+" -Wall -Wextra -Werror)\ntarget_link_options(check PRIVATE "+cpu+" -nostdlib -Wl,-r -Wl,--no-gc-sections)\n");
            if(count==3) {
                Directory.CreateDirectory(Path.Combine(p,"cmake/stm32cubemx"));
                File.WriteAllText(Path.Combine(p,"cmake/stm32cubemx/CMakeLists.txt"),"add_library(stm32cubemx OBJECT ../../Core/Src/stm32_test_it.c)\ntarget_include_directories(stm32cubemx PRIVATE ../../Core/Inc)\ntarget_compile_options(stm32cubemx PRIVATE "+cpu+" -Wall -Wextra -Werror)\nset_property(SOURCE ../../Core/Src/stm32_test_it.c APPEND PROPERTY COMPILE_DEFINITIONS ORIGINAL_IRQ_FLAG=1)\n");
                string rootCMake=File.ReadAllText(Path.Combine(p,"CMakeLists.txt")).Replace(" Core/Src/stm32_test_it.c)",")");
                File.WriteAllText(Path.Combine(p,"CMakeLists.txt"),rootCMake+"add_subdirectory(cmake/stm32cubemx)\ntarget_link_libraries(check PRIVATE stm32cubemx)\n");
            }
            if(count==2) {
                Directory.CreateDirectory(Path.Combine(p,"cmake/stm32cubemx"));
                File.WriteAllText(Path.Combine(p,"cmake/stm32cubemx/CMakeLists.txt"),"add_library(stm32cubemx INTERFACE)\ntarget_sources(stm32cubemx INTERFACE ${CMAKE_CURRENT_LIST_DIR}/../../Core/Src/stm32_test_it.c)\n");
                string rootCMake=File.ReadAllText(Path.Combine(p,"CMakeLists.txt")).Replace(" Core/Src/stm32_test_it.c)",")");
                File.WriteAllText(Path.Combine(p,"CMakeLists.txt"),rootCMake+"add_subdirectory(cmake/stm32cubemx)\ntarget_link_libraries(check PRIVATE stm32cubemx)\n");
            }
            File.WriteAllText(Path.Combine(p,"Core/Inc/main.h"),"#include <stdint.h>\nvoid HAL_IncTick(void);\nvoid HAL_SYSTICK_IRQHandler(void);\n");
            File.WriteAllText(Path.Combine(p,"Core/Src/main.c"),"#include <stdint.h>\nuint32_t SystemCoreClock=72000000;\nvoid HAL_IncTick(void) {}\nvoid HAL_SYSTICK_IRQHandler(void) {}\nint main(void) {return 0;}\n");
            string irq=Path.Combine(p,"Core/Src/stm32_test_it.c");
            File.WriteAllText(irq,"#include \"main.h\"\nvoid HardFault_Handler(void) {}\nvoid TIM4_IRQHandler(void) {}\nvoid SVC_Handler(void) { /* USER CODE */ }\nvoid PendSV_Handler(void) {}\nvoid SysTick_Handler(void) { HAL_IncTick(); HAL_SYSTICK_IRQHandler(); }\n");
            string originalIrq=File.ReadAllText(irq);
            var o=new Options{Source=source,Project=p,Chip=chip,Heap=chip.Heap,Timers=timers};
            Porter.Run(o,s=>{});
            Check(File.ReadAllText(irq)==originalIrq,"移植修改了 CubeMX 中断文件");
            string dest=Path.Combine(p,"FreeRTOS");
            Check(File.Exists(Path.Combine(dest,"timers.c"))==timers,"定时器裁剪错误");
            Check(Directory.GetFiles(dest,"port.c",SearchOption.AllDirectories).Length==1,"架构裁剪错误");
            Check(!File.Exists(Path.Combine(dest,"portable/MemMang/heap_1.c")),"堆管理裁剪错误");
            File.WriteAllText(Path.Combine(dest,"obsolete.txt"),"old");o.Timers=!timers;
            Porter.Run(o,s=>{});
            Check(File.ReadAllText(irq)==originalIrq,"重复移植修改了 CubeMX 中断文件");
            Check(Directory.GetFiles(dest,"*.exe",SearchOption.AllDirectories).Length==0,"输出中仍有恢复助手");
            Check(!File.Exists(Path.Combine(dest,"obsolete.txt")),"旧文件未清除");
            Check(File.Exists(Path.Combine(dest,"timers.c"))==!timers,"重复运行裁剪错误");
            string cmake=File.ReadAllText(Path.Combine(p,"CMakeLists.txt"));
            Check(cmake.Split(new[]{"# BEGIN FREERTOS_PORTER"},StringSplitOptions.None).Length==2,"重复接入");
            Check(Directory.GetDirectories(Path.Combine(p,"FreeRTOS移植备份")).Length==2,"备份缺失");
            Check(File.ReadAllText(Path.Combine(dest,"freertos_interrupts.c")).Contains("HAL_SYSTICK_IRQHandler();"),"重复运行丢失 HAL 回调");
            string prior=File.ReadAllText(Path.Combine(p,"Core/Inc/FreeRTOSConfig.h"));
            File.WriteAllText(irq,"void SVC_Handler(void) { custom(); }");
            bool rejected=false;try{Porter.Run(o,s=>{});}catch(Exception e){rejected=e.Message.Contains("自定义");}
            Check(rejected,"未拒绝自定义中断");
            Check(File.ReadAllText(Path.Combine(p,"Core/Inc/FreeRTOSConfig.h"))==prior,"校验失败仍修改工程");
            File.WriteAllText(irq,"/* 已由内核提供 */\n");
            string beforeIrq=File.ReadAllText(irq);
            string marker=Path.Combine(dest,"rollback-marker.txt");File.WriteAllText(marker,"保留原目录");
            bool rolledBack=false;
            using(var locked=new FileStream(Path.Combine(p,"CMakeLists.txt"),FileMode.Open,FileAccess.Read,FileShare.Read)) {
                try { Porter.Run(o,s=>{}); } catch(Exception e) { rolledBack=e.Message.Contains("已还原"); }
            }
            Check(rolledBack,"文件占用未正确触发回滚");
            Check(File.Exists(marker) && File.ReadAllText(irq)==beforeIrq,"回滚未恢复旧目录和中断文件");
            Check(Directory.GetDirectories(p,".freertos-porter-*").Length==0,"回滚遗留临时目录");
            File.WriteAllText(irq,originalIrq);
            Console.WriteLine(chip.Name+" 定时器 "+timers+"：通过");
        }
        Console.WriteLine("全部 "+count+" 组通过");return 0;
    }
}
