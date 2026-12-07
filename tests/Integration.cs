using System;
using System.IO;
using System.Linq;
using RtosPorter;
class Integration
{
    static void Check(bool b,string message) { if(!b)throw new Exception(message); }
    public static int Main(string[] args)
    {
        string source=args[0], root=args[1]; Directory.CreateDirectory(root);
        int count=0;
        foreach(Chip chip in Chip.All) foreach(bool timers in new[]{false,true}) {
            string p=Path.Combine(root,"case"+count++);Directory.CreateDirectory(Path.Combine(p,"Core/Inc"));Directory.CreateDirectory(Path.Combine(p,"Core/Src"));
            string cpu="-mcpu="+(chip.Port=="ARM_CM3"?"cortex-m3":"cortex-m4 -mfpu=fpv4-sp-d16 -mfloat-abi=hard")+" -mthumb";
            File.WriteAllText(Path.Combine(p,"CMakeLists.txt"),"cmake_minimum_required(VERSION 3.22)\nproject(check C ASM)\nadd_executable(check Core/Src/main.c Core/Src/stm32_test_it.c)\ntarget_compile_options(check PRIVATE "+cpu+" -Wall -Wextra -Werror)\ntarget_link_options(check PRIVATE "+cpu+" -nostdlib -Wl,-r -Wl,--no-gc-sections)\n");
            File.WriteAllText(Path.Combine(p,"Core/Inc/main.h"),"#include <stdint.h>\nvoid HAL_IncTick(void);\nvoid HAL_SYSTICK_IRQHandler(void);\n");
            File.WriteAllText(Path.Combine(p,"Core/Src/main.c"),"#include <stdint.h>\nuint32_t SystemCoreClock=72000000;\nvoid HAL_IncTick(void) {}\nvoid HAL_SYSTICK_IRQHandler(void) {}\nint main(void) {return 0;}\n");
            string irq=Path.Combine(p,"Core/Src/stm32_test_it.c");
            File.WriteAllText(irq,"void SVC_Handler(void) { /* USER CODE */ }\nvoid PendSV_Handler(void) {}\nvoid SysTick_Handler(void) { HAL_IncTick(); HAL_SYSTICK_IRQHandler(); }\n");
            var o=new Options{Source=source,Project=p,Chip=chip,Heap=chip.Heap,Timers=timers};
            Porter.Run(o,s=>{});
            string dest=Path.Combine(p,"FreeRTOS");
            Check(File.Exists(Path.Combine(dest,"timers.c"))==timers,"定时器裁剪错误");
            Check(Directory.GetFiles(dest,"port.c",SearchOption.AllDirectories).Length==1,"架构裁剪错误");
            Check(!File.Exists(Path.Combine(dest,"portable/MemMang/heap_1.c")),"堆管理裁剪错误");
            File.WriteAllText(Path.Combine(dest,"obsolete.txt"),"old");o.Timers=!timers;
            Porter.Run(o,s=>{});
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
            Console.WriteLine(chip.Name+" 定时器 "+timers+"：通过");
        }
        Console.WriteLine("全部 "+count+" 组通过");return 0;
    }
}
