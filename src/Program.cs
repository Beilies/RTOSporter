using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName=".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("RTOSporter")]
[assembly: System.Reflection.AssemblyProduct("RTOSporter")]
[assembly: System.Reflection.AssemblyVersion("0.0.3.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.0.3.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.0.3")]

namespace RtosPorter
{
    public sealed class Chip
    {
        public string Name, Port; public int Heap, Ram; public bool Timers;
        public Chip(string name, string port, int heap, int ram, bool timers)
        { Name=name; Port=port; Heap=heap; Ram=ram; Timers=timers; }
        public override string ToString() { return Name; }
        // 在此扩充型号：显示名称、移植目录、默认堆(KB)、芯片内存(KB)、软件定时器。
        public static readonly Chip[] All = {
            new Chip("STM32F103C8T6（小内存）", "ARM_CM3", 6, 20, false),
            new Chip("STM32F103RCT6", "ARM_CM3", 16, 48, false),
            new Chip("STM32F401CCU6", "ARM_CM4F", 16, 64, false),
            new Chip("STM32F401RCT6", "ARM_CM4F", 16, 64, false),
            new Chip("STM32F401RET6", "ARM_CM4F", 16, 96, false),
            new Chip("STM32F407VET6", "ARM_CM4F", 32, 128, true),
            new Chip("STM32F407ZGT6", "ARM_CM4F", 32, 128, true)
        };
    }
    public sealed class Options
    {
        public string Source, Project; public Chip Chip;
        public int Heap, Tick=1000, Priorities=7; public bool Timers, WithDemoTask;
    }
    public static class Porter
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        static readonly string[] Core = { "tasks.c", "queue.c", "list.c", "event_groups.c", "stream_buffer.c", "croutine.c" };
        public static string FindKernel(string root)
        {
            if (!Directory.Exists(root)) throw new Exception("源码文件夹不存在，请重新浏览选择。");
            string[] suffixes={ "", "FreeRTOS-Kernel", "FreeRTOS/FreeRTOS-Kernel", "FreeRTOS-LTS/FreeRTOS/FreeRTOS-Kernel", "FreeRTOS/Source" };
            foreach(string s in suffixes) {
                string p=Path.Combine(root,s.Replace('/',Path.DirectorySeparatorChar));
                if(File.Exists(Path.Combine(p,"tasks.c")) && File.Exists(Path.Combine(p,"include/FreeRTOS.h"))) return Path.GetFullPath(p);
            }
            throw new Exception("未找到 FreeRTOS 内核。请选择 LTS 解压文件夹，或包含 tasks.c、include、portable 的内核文件夹。");
        }
        static string Mask(string text)
        {
            return Regex.Replace(text, @"/\*[\s\S]*?\*/|//[^\r\n]*|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'", m => new string(' ',m.Length));
        }
        static void ValidateInterrupts(string text, string path)
        {
            string masked=Mask(text);
            foreach(string name in new[]{"SVC_Handler","PendSV_Handler","SysTick_Handler"}) {
                MatchCollection matches=Regex.Matches(masked,@"\bvoid\s+"+name+@"\s*\(\s*(?:void)?\s*\)\s*\{");
                if(matches.Count>1) throw new Exception("中断函数重复："+path+"，请先整理工程。");
                foreach(Match m in matches) {
                    int start=m.Index+m.Length, end=start, depth=1;
                    while(end<masked.Length && depth>0) { if(masked[end]=='{')depth++; if(masked[end]=='}')depth--; end++; }
                    if(depth!=0) throw new Exception("中断文件括号不完整："+path);
                    string body=masked.Substring(start,end-start-1);
                    if(name=="SysTick_Handler") body=Regex.Replace(body,@"\bHAL_(?:IncTick|SYSTICK_IRQHandler)\s*\(\s*\)\s*;", "");
                    if(!string.IsNullOrWhiteSpace(body)) throw new Exception("检测到自定义中断逻辑："+name+"\n"+path+"\n为保护现有代码，本次未修改工程。请先将该函数的自定义逻辑移至其他位置，再运行工具。");
                }
            }
        }
        static bool Within(string path, string parent)
        { return path.Equals(parent,StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase); }
        static string DemoMain(string text,bool enabled)
        {
            string cleaned=Regex.Replace(text,@"\r?\n?/\* RTOSporter DEMO (Includes|Start) BEGIN \*/[\s\S]*?/\* RTOSporter DEMO \1 END \*/\r?\n?", "");
            if(!enabled) return cleaned;
            if(Regex.IsMatch(Mask(cleaned),@"\bvTaskStartScheduler\s*\(")) throw new Exception("main.c 已有调度器启动代码，请关闭自动示例任务，避免重复启动。");
            foreach(string region in new[]{"Includes","2"}) {
                string pattern=@"(/\* USER CODE BEGIN "+region+@" \*/)([\s\S]*?)(/\* USER CODE END "+region+@" \*/)";
                if(Regex.Matches(cleaned,pattern).Count!=1) throw new Exception("main.c 缺少唯一的 USER CODE "+region+" 区域。请恢复标准模板或关闭自动示例任务。");
                string name=region=="Includes"?"Includes":"Start";
                string code=region=="Includes"?"void RTOSporter_StartDemo(void);":"RTOSporter_StartDemo();";
                cleaned=Regex.Replace(cleaned,pattern,m=>m.Groups[1].Value+m.Groups[2].Value+"\n/* RTOSporter DEMO "+name+" BEGIN */\n"+code+"\n/* RTOSporter DEMO "+name+" END */\n"+m.Groups[3].Value);
            }
            return cleaned;
        }
        const string DemoSource=@"#include ""main.h""
#include ""FreeRTOS.h""
#include ""task.h""
static void DemoTask(void *argument)
{
    (void)argument;
    for (;;) { vTaskDelay(pdMS_TO_TICKS(500)); }
}
void RTOSporter_StartDemo(void)
{
    if (xTaskCreate(DemoTask, ""demo"", 128, NULL,
                    configMAX_PRIORITIES > 1 ? 1 : 0, NULL) != pdPASS) {
        Error_Handler(); return;
    }
    vTaskStartScheduler();
    Error_Handler();
}
";
        public static void Run(Options o, Action<string> log)
        {
            if(o.Chip==null) throw new Exception("请先选择芯片型号。");
            if(o.Heap<2 || o.Heap>o.Chip.Ram-8) throw new Exception("堆大小需为 2～"+(o.Chip.Ram-8)+" KB；需给全局变量和主栈预留内存。");
            if(o.Tick<1 || o.Tick>10000 || o.Priorities<1 || o.Priorities>32) throw new Exception("节拍频率需为 1～10000，优先级数量需为 1～32。");
            string project=Path.GetFullPath(o.Project ?? "");
            string inc=Path.Combine(project,"Core/Inc"), cmake=Path.Combine(project,"CMakeLists.txt");
            if(!Directory.Exists(inc)) throw new Exception("工程路径无效：没有 Core/Inc 文件夹。请选择 STM32 工程根目录。");
            if(!File.Exists(cmake)) throw new Exception("工程根目录缺少 CMakeLists.txt，无法自动接入构建。");
            string kernel=FindKernel(o.Source), output=Path.Combine(project,"FreeRTOS");
            if(Within(kernel,output) || Within(output,kernel)) throw new Exception("源码目录和工程 FreeRTOS 输出目录不能互相包含。请使用独立的 LTS 源码包。");
            string port=Path.Combine(kernel,"portable/GCC/"+o.Chip.Port);
            var core=Core.Concat(o.Timers?new[]{"timers.c"}:new string[0]).ToArray();
            foreach(string f in core.Concat(new[]{"portable/MemMang/heap_4.c","portable/GCC/"+o.Chip.Port+"/port.c","portable/GCC/"+o.Chip.Port+"/portmacro.h","include/task.h","include/queue.h","include/portable.h"}))
                if(!File.Exists(Path.Combine(kernel,f))) throw new Exception("源码包缺少必要文件："+f+"。请检查源码是否完整及芯片移植目录是否存在。");
            log("已识别内核源码，正在检查工程和中断函数……");
            var changes=new Dictionary<string,byte[]>();
            string src=Path.Combine(project,"Core/Src");
            string main=Path.Combine(src,"main.c");
            if(o.WithDemoTask && !File.Exists(main)) throw new Exception("工程缺少 Core/Src/main.c，无法自动接入示例任务。");
            if(File.Exists(main)) {
                string before=File.ReadAllText(main), after=DemoMain(before,o.WithDemoTask);
                if(before!=after) changes[main]=Utf8.GetBytes(after);
            }
            string[] irqs=Directory.Exists(src)?Directory.GetFiles(src,"stm32*_it.c"):new string[0];
            if(irqs.Length!=1) throw new Exception("Core/Src 中应有一个 stm32*_it.c 中断文件。当前工程结构无法安全自动接入。");
            string irqText=File.ReadAllText(irqs[0]);
            string maskedIrq=Mask(irqText);
            string previousBridge=Path.Combine(output,"freertos_interrupts.c");
            bool halCallback=Regex.IsMatch(maskedIrq,@"\bHAL_SYSTICK_IRQHandler\s*\(") ||
                (irqText.Contains("一键移植：SysTick_Handler") && File.Exists(previousBridge) && File.ReadAllText(previousBridge).Contains("HAL_SYSTICK_IRQHandler();"));
            ValidateInterrupts(irqText,irqs[0]); // 仅校验，保留中断文件原始字节。
            bool halTimer=Directory.GetFiles(src,"stm32*_hal_timebase_tim.c").Length>0;
            if(!halTimer && o.Tick!=1000) throw new Exception("HAL 使用系统节拍时，节拍频率必须为 1000 Hz。其他频率请先在 CubeMX 改用定时器时基。");
            string cmakeText=File.ReadAllText(cmake);
            const string begin="# BEGIN FREERTOS_PORTER", end="# END FREERTOS_PORTER";
            if(cmakeText.Contains(begin)!=cmakeText.Contains(end)) throw new Exception("CMake 自动接入标记不完整，请恢复 CMakeLists.txt 后重试。");
            cmakeText=Regex.Replace(cmakeText,Regex.Escape(begin)+@"[\s\S]*?"+Regex.Escape(end)+@"\r?\n?", "");
            // 已手动接入时不追加重复 include。
            bool included=Regex.IsMatch(cmakeText,@"(?im)^\s*include\s*\([^\r\n)]*FreeRTOS[/\\]freertos\.cmake");
            if(!included) cmakeText=cmakeText.TrimEnd()+"\r\n\r\n"+begin+"\r\ninclude(\"${CMAKE_CURRENT_LIST_DIR}/FreeRTOS/freertos.cmake\")\r\n"+end+"\r\n";
            changes[cmake]=Utf8.GetBytes(cmakeText);
            changes[Path.Combine(inc,"FreeRTOSConfig.h")]=Utf8.GetBytes(Config(o));
            string work=Path.Combine(project,".freertos-porter-"+Guid.NewGuid().ToString("N"));
            string staged=Path.Combine(work,"new"), old=Path.Combine(work,"old");
            string backup=Path.Combine(project,"FreeRTOS移植备份",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            var originals=new Dictionary<string,byte[]>(); var written=new List<string>(); bool movedOld=false, installed=false, recoveryNeeded=false;
            try {
                Directory.CreateDirectory(staged);
                foreach(string f in core.Concat(new[]{"portable/MemMang/heap_4.c","portable/GCC/"+o.Chip.Port+"/port.c","portable/GCC/"+o.Chip.Port+"/portmacro.h"})) Copy(kernel,staged,f);
                foreach(string f in Directory.GetFiles(Path.Combine(kernel,"include"),"*.h")) Copy(kernel,staged,"include/"+Path.GetFileName(f));
                foreach(string f in new[]{"LICENSE.md","LICENSE.txt","LICENSE"}) if(File.Exists(Path.Combine(kernel,f))) Copy(kernel,staged,f);
                File.WriteAllText(Path.Combine(staged,"freertos.cmake"),CMake(o,core,halCallback),Utf8);
                File.WriteAllText(Path.Combine(staged,"freertos_interrupts.c"),Interrupts(),Utf8);
                if(o.WithDemoTask) File.WriteAllText(Path.Combine(staged,"rtosporter_demo.c"),DemoSource,Utf8);
                using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("rtosporter.cmake"))
                using(var reader=new StreamReader(stream,Utf8))
                    File.WriteAllText(Path.Combine(staged,"rtosporter.cmake"),reader.ReadToEnd(),Utf8);
                using(var stream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("rtosporter_check.cmake"))
                using(var reader=new StreamReader(stream,Utf8))
                    File.WriteAllText(Path.Combine(staged,"rtosporter_check.cmake"),reader.ReadToEnd(),Utf8);
                File.WriteAllText(Path.Combine(staged,"示例任务.c.txt"),Example,Utf8);
                File.WriteAllText(Path.Combine(staged,"移植说明.txt"),Instructions(o,halTimer),Utf8);
                log("最小内核已准备：仅包含所选架构、堆管理和公共头文件。");
                Directory.CreateDirectory(backup);
                foreach(var entry in changes) {
                    byte[] bytes=File.Exists(entry.Key)?File.ReadAllBytes(entry.Key):null; originals.Add(entry.Key,bytes);
                    if(bytes!=null) { string dest=Path.Combine(backup,entry.Key.Substring(project.Length).TrimStart('\\','/')); Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.WriteAllBytes(dest,bytes); }
                }
                if(Directory.Exists(output)) { MoveDirectory(output,old); movedOld=true; }
                MoveDirectory(staged,output); installed=true;
                foreach(var entry in changes) { WriteAtomic(entry.Key,entry.Value); written.Add(entry.Key); }
                // 旧目录完整保留到备份，重复运行会清除目标内过期的定时器/架构文件。
                if(movedOld) MoveDirectory(old,Path.Combine(backup,"FreeRTOS"));
                log("已生成 Core/Inc/FreeRTOSConfig.h（含中文注释）。");
                log("已接入工程构建，并处理系统节拍、挂起切换和服务调用中断。");
                log("已启用编译期中断隔离：构建不运行外部程序、不改写 CubeMX 文件。");
                log(halTimer?"已检测到定时器 HAL 时基，系统节拍仅服务任务调度。":"HAL 仍使用系统节拍：已保留毫秒计时；建议在 CubeMX 将 HAL 时基改为定时器。");
                log("原文件备份："+backup);
                log("移植完成。请在 VS Code 点击重新配置并编译，随后添加自己的任务。");
            } catch (Exception failure) {
                try {
                    foreach(string path in written.AsEnumerable().Reverse()) { byte[] bytes=originals[path]; if(bytes==null) { if(File.Exists(path))File.Delete(path); } else WriteAtomic(path,bytes); }
                    if(installed && Directory.Exists(output)) Directory.Delete(output,true);
                    if(movedOld && Directory.Exists(old)) MoveDirectory(old,output);
                } catch {
                    recoveryNeeded=true;
                    throw new Exception("移植失败，且部分文件被占用，无法完整自动恢复。请关闭占用程序，通过以下目录恢复原文件：\n"+backup+"\n临时恢复目录："+work);
                }
                if(failure is IOException || failure is UnauthorizedAccessException) throw new Exception("文件写入失败，已还原本次工程改动。请检查文件是否被占用、是否只读或磁盘空间不足，再重试。",failure);
                throw;
            } finally { if(!recoveryNeeded && Directory.Exists(work)) Directory.Delete(work,true); }
        }
        static void MoveDirectory(string source,string destination)
        {
            for(int attempt=0;;attempt++) {
                try { Directory.Move(source,destination); return; }
                catch(UnauthorizedAccessException) { if(attempt>=5)throw; }
                catch(IOException e) { int code=e.HResult&65535; if(attempt>=5 || (code!=32 && code!=33 && code!=5))throw; }
                System.Threading.Thread.Sleep(50);
            }
        }
        static void WriteAtomic(string path,byte[] bytes)
        {
            string temp=path+".porter-"+Guid.NewGuid().ToString("N")+".tmp";
            try { File.WriteAllBytes(temp,bytes); if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path); }
            finally { if(File.Exists(temp))File.Delete(temp); }
        }
        static void Copy(string source,string dest,string relative)
        { string p=Path.Combine(dest,relative); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.Copy(Path.Combine(source,relative),p,true); }
        public static string Config(Options o)
        {
            return @"/* 自动生成："+o.Chip.Name+@"。再次运行工具会覆盖此文件，请通过高级配置调整。
 * 调用任务相关接口的中断，其抢占优先级数值必须 >= 5。
 * 全部优先级位用于抢占优先级，保持 HAL_NVIC_SetPriorityGrouping(NVIC_PRIORITYGROUP_4)。 */
#ifndef FREERTOS_CONFIG_H
#define FREERTOS_CONFIG_H
#include <stdint.h>
#ifdef __cplusplus
extern ""C"" {
#endif
extern uint32_t SystemCoreClock;
#ifdef __cplusplus
}
#endif
/* 时钟由工程 SystemCoreClock 提供，启动调度器前需完成系统时钟配置。 */
#define configCPU_CLOCK_HZ                       (SystemCoreClock)
#define configTICK_RATE_HZ                       "+o.Tick+@"U
#define configUSE_PREEMPTION                     1
#define configUSE_TIME_SLICING                   1
#define configUSE_TICKLESS_IDLE                  0
#define configMAX_PRIORITIES                    "+o.Priorities+@"
/* 栈深度单位是字（每字 4 字节），堆大小单位是字节。 */
#define configMINIMAL_STACK_SIZE                128U
#define configTOTAL_HEAP_SIZE                   ("+o.Heap+@"U * 1024U)
#define configMAX_TASK_NAME_LEN                 16
#define configTICK_TYPE_WIDTH_IN_BITS            TICK_TYPE_WIDTH_32_BITS
#define configIDLE_SHOULD_YIELD                  1
#define configSUPPORT_STATIC_ALLOCATION         0
#define configSUPPORT_DYNAMIC_ALLOCATION        1
#define configUSE_MUTEXES                       1
#define configUSE_RECURSIVE_MUTEXES              1
#define configUSE_COUNTING_SEMAPHORES            1
#define configQUEUE_REGISTRY_SIZE                0
#define configUSE_TASK_NOTIFICATIONS             1
#define configUSE_CO_ROUTINES                   0
#define configMAX_CO_ROUTINE_PRIORITIES          2
/* 默认不要求用户额外实现钩子函数。 */
#define configUSE_IDLE_HOOK                      0
#define configUSE_TICK_HOOK                      0
#define configUSE_MALLOC_FAILED_HOOK             0
#define configCHECK_FOR_STACK_OVERFLOW           0
#define configUSE_TRACE_FACILITY                 0
#define configUSE_STATS_FORMATTING_FUNCTIONS     0
#define configGENERATE_RUN_TIME_STATS            0
/* 关闭时同时从构建和输出目录移除 timers.c。 */
#define configUSE_TIMERS                         "+(o.Timers?1:0)+@"
#if configUSE_TIMERS
#define configTIMER_TASK_PRIORITY                "+Math.Min(2,o.Priorities-1)+@"
#define configTIMER_QUEUE_LENGTH                 5
#define configTIMER_TASK_STACK_DEPTH             256U
#endif
#define INCLUDE_vTaskPrioritySet                1
#define INCLUDE_uxTaskPriorityGet                1
#define INCLUDE_vTaskDelete                      1
#define INCLUDE_vTaskSuspend                     1
#define INCLUDE_vTaskDelayUntil                  1
#define INCLUDE_vTaskDelay                       1
#define INCLUDE_xTaskGetSchedulerState           1
#define INCLUDE_xTaskGetCurrentTaskHandle        1
/* 所列 STM32 均为 4 个优先级位；兼容由设备头文件提供的定义。 */
#ifdef __NVIC_PRIO_BITS
#define configPRIO_BITS                          __NVIC_PRIO_BITS
#else
#define configPRIO_BITS                          4
#endif
#define configLIBRARY_LOWEST_INTERRUPT_PRIORITY  15
#define configLIBRARY_MAX_SYSCALL_INTERRUPT_PRIORITY 5
#define configKERNEL_INTERRUPT_PRIORITY          (15U << (8U - configPRIO_BITS))
#define configMAX_SYSCALL_INTERRUPT_PRIORITY     (5U << (8U - configPRIO_BITS))
/* 服务调用和挂起切换直接由内核端口实现，禁止在工程中再次定义同名函数。
 * 工程模板的系统节拍只在该源文件编译时改名；freertos_interrupts.c 提供实际入口。 */
#define vPortSVCHandler                          SVC_Handler
#define xPortPendSVHandler                       PendSV_Handler
/* 断言失败时关闭中断并停留，方便调试器定位。 */
#define configASSERT(x) do { if ((x) == 0) { __asm volatile (""cpsid i"" ::: ""memory""); for (;;) {} } } while (0)
#endif
";
        }
        static string CMake(Options o,string[] core,bool halCallback)
        {
            return @"# 由一键移植工具生成。在 add_executable 和工程编译选项之后引入。
include_guard(GLOBAL)
if(NOT DEFINED FREERTOS_TARGET)
    if(TARGET ""${CMAKE_PROJECT_NAME}"")
        set(FREERTOS_TARGET ""${CMAKE_PROJECT_NAME}"")
    else()
        get_property(_freertos_targets DIRECTORY PROPERTY BUILDSYSTEM_TARGETS)
        set(_freertos_exes)
        foreach(_target IN LISTS _freertos_targets)
            get_target_property(_type ""${_target}"" TYPE)
            if(_type STREQUAL ""EXECUTABLE"")
                list(APPEND _freertos_exes ""${_target}"")
            endif()
        endforeach()
        list(LENGTH _freertos_exes _count)
        if(NOT _count EQUAL 1)
            message(FATAL_ERROR ""无法唯一确定工程目标，请在引入前设置 FREERTOS_TARGET 为可执行目标名称。"")
        endif()
        list(GET _freertos_exes 0 FREERTOS_TARGET)
    endif()
endif()
if(NOT TARGET ""${FREERTOS_TARGET}"")
    message(FATAL_ERROR ""未找到工程目标，请在 add_executable 之后引入。"")
endif()
set(_freertos_root ""${CMAKE_CURRENT_LIST_DIR}"")
set(RTOSPORTER_LEGACY_HAL_CALLBACK "+(halCallback?1:0)+@")
include(""${_freertos_root}/rtosporter.cmake"")
target_sources(${FREERTOS_TARGET} PRIVATE
"+(o.WithDemoTask?"    \"${_freertos_root}/rtosporter_demo.c\"\n":"")+@"
"+string.Join("\n",core.Select(x=>"    \"${_freertos_root}/"+x+"\""))+@"
    ""${_freertos_root}/portable/GCC/"+o.Chip.Port+@"/port.c""
    ""${_freertos_root}/portable/MemMang/heap_4.c""
    ""${_freertos_root}/freertos_interrupts.c""
)
target_include_directories(${FREERTOS_TARGET} PRIVATE
    ""${_freertos_root}/include""
    ""${_freertos_root}/portable/GCC/"+o.Chip.Port+@"""
    ""${_freertos_root}/../Core/Inc""
)
# 沿用工程已有的 CPU、浮点 ABI、链接脚本；不覆盖芯片启动配置。
";
        }
        static string Interrupts()
        {
            return @"/* 原生桥接：CubeMX 的中断模板只在编译期局部改名。 */
#include ""main.h""
#include ""FreeRTOS.h""
#include ""task.h""
extern void xPortSysTickHandler(void);
void SysTick_Handler(void)
{
#if !RTOSPORTER_HAL_TIMER
    HAL_IncTick();
#endif
#if RTOSPORTER_HAL_CALLBACK
    HAL_SYSTICK_IRQHandler();
#endif
    if (xTaskGetSchedulerState() != taskSCHEDULER_NOT_STARTED) { xPortSysTickHandler(); }
}
";
        }
        public const string Example=@"/* CubeMX 中启用 Keep User Code when re-generating。
 * 两个 include 放入 main.c 的 USER CODE BEGIN Includes 区域。
 * ExampleTask 函数放入 USER CODE BEGIN 0 区域；不要覆盖整个 main.c。 */
#include ""FreeRTOS.h""
#include ""task.h""
static void ExampleTask(void *argument)
{
    (void)argument;
    for (;;) {
        /* 在这里执行任务，例如翻转 LED。任务内使用 vTaskDelay 让出处理器。 */
        vTaskDelay(pdMS_TO_TICKS(500));
    }
}
/* 在 main() 的 USER CODE BEGIN 2 区域，HAL_Init、时钟及外设初始化之后调用：
if (xTaskCreate(ExampleTask, ""demo"", 256, NULL, 1, NULL) != pdPASS) {
    Error_Handler();
}
vTaskStartScheduler();
Error_Handler(); // 调度器返回通常表示内存不足。
*/
/* 如果高级配置中仅有一个优先级，请将上面的任务优先级 1 改成 0。 */
";
        static string Instructions(Options o,bool timer)
        { return "接下来 3 步操作\r\n\r\n1. 引入构建：已自动在根 CMakeLists.txt 接入 FreeRTOS/freertos.cmake。在 VS Code 点击重新配置，再点击构建。无需输入命令。\r\n\r\n2. HAL 时基："+(timer?"已检测到定时器时基。":"当前仍使用系统节拍，已保留 HAL 毫秒计时。建议在 CubeMX 的 SYS → Timebase Source 选择空闲定时器，再生成代码。")+"中断中不要调用 HAL_Delay；任务内使用 vTaskDelay。已启用编译期中断隔离，CubeMX 常规重新生成后直接构建即可。\r\n\r\n3. 示例任务："+(o.WithDemoTask?"已在 main.c 用户区域自动创建任务并启动调度器，任务栈为 128 字。":"已关闭自动示例，请参考 示例任务.c.txt 创建自己的任务并启动调度器。")+"\r\n\r\n所选芯片："+o.Chip.Name+"；堆："+o.Heap+" KB；节拍："+o.Tick+" Hz。\r\n调用中断安全接口的中断抢占优先级数值须 >= 5；保持 4 位抢占优先级分组。\r\nCM4F 工程应已启用 -mfpu=fpv4-sp-d16 并使用一致的 -mfloat-abi；本工具沿用工程选项。\r\n如工程先前已经集成 RTOS，请先移除其构建引用，避免重复链接。\r\n原工程改动和旧 FreeRTOS 目录保存在工程的 FreeRTOS移植备份 文件夹中。\r\n"; }
    }

    public sealed class MainForm : Form
    {
        TextBox source,project; ComboBox chips; NumericUpDown heap,tick,priorities;
        CheckBox timers,demo; RichTextBox logs; Button start,advanced; Panel advancedPanel;
        Label status; TableLayoutPanel layout; bool busy;
        readonly Control[] configurationSections;
        readonly Action<string,string,MessageBoxIcon> notify;
        public MainForm() : this(null) {}
        internal MainForm(Action<string,string,MessageBoxIcon> notification)
        {
            notify=notification ?? ((message,caption,icon)=>MessageBox.Show(this,message,caption,MessageBoxButtons.OK,icon));
            SuspendLayout();
            Text="RTOSporter"; Font=new Font("Microsoft YaHei UI",10F);
            BackColor=Color.FromArgb(243,246,251); ForeColor=Color.FromArgb(31,42,61);
            Size=new Size(860,850); MinimumSize=new Size(760,760); StartPosition=FormStartPosition.CenterScreen;
            AutoScaleDimensions=new SizeF(96F,96F);
            AutoScaleMode=AutoScaleMode.Dpi;
            layout=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(26,16,26,20) };
            layout.SuspendLayout();
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int h in new[]{78,152,100,48,0}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,72));
            Controls.Add(layout);
            var title=new Label { Text="RTOSporter", Font=new Font(Font.FontFamily,23,FontStyle.Bold),Dock=DockStyle.Fill,AutoSize=false };
            var header=new Panel{Dock=DockStyle.Fill}; header.Controls.Add(title);
            var sub=new Label{Text="选择文件夹和芯片，剩下的交给工具。  ·  无需安装任何依赖",Dock=DockStyle.Bottom,Height=26,ForeColor=Color.FromArgb(100,112,132)};
            header.Controls.Add(sub);sub.BringToFront();layout.Controls.Add(header,0,0);
            var paths=Card("01  选择路径"); layout.Controls.Add(paths,0,1);
            source=PathRow(paths,"源码文件夹",42,true); project=PathRow(paths,"工程文件夹",88,false);
            string defaultSource=@"D:\MCU\STM32\资料\FreeRTOSv202406.05-LTS";
            if(Directory.Exists(defaultSource)) source.Text=defaultSource;
            var chipCard=Card("02  选择芯片");layout.Controls.Add(chipCard,0,2);
            chips=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Location=new Point(18,42),Width=360,Anchor=AnchorStyles.Left|AnchorStyles.Top};
            chips.Items.AddRange(Chip.All);chipCard.Controls.Add(chips);
            var hint=new Label{Text="自动匹配内核，按芯片设置默认内存",AutoSize=true,Location=new Point(400,47),ForeColor=Color.FromArgb(105,116,137)};chipCard.Controls.Add(hint);
            advanced=Button("03  高级配置  ▸   已使用适合芯片的默认值",Color.White,ForeColor);
            advanced.TextAlign=ContentAlignment.MiddleLeft;advanced.Dock=DockStyle.Fill;layout.Controls.Add(advanced,0,3);
            advancedPanel=Card(""); layout.Controls.Add(advancedPanel,0,4);advancedPanel.Visible=false;
            configurationSections=new Control[]{paths,chipCard,advanced,advancedPanel};
            heap=Number(advancedPanel,"堆大小（KB）",18,2,120); tick=Number(advancedPanel,"节拍频率（Hz）",260,1,10000); priorities=Number(advancedPanel,"优先级数量",510,1,32);
            timers=new CheckBox{Text="启用软件定时器",Location=new Point(18,78),AutoSize=true};advancedPanel.Controls.Add(timers);
            demo=new CheckBox{Text="自动创建示例任务并启动调度器",Checked=true,Location=new Point(18,108),AutoSize=true};advancedPanel.Controls.Add(demo);
            var advNote=new Label{Text="重新选择芯片将恢复默认参数。堆之外还需预留栈和全局变量空间。",AutoSize=true,Location=new Point(210,80),ForeColor=Color.FromArgb(105,116,137)};advancedPanel.Controls.Add(advNote);
            advanced.Click+=(s,e)=>{advancedPanel.Visible=!advancedPanel.Visible;layout.RowStyles[4].Height=advancedPanel.Visible?Dip(154):0;advanced.Text=advancedPanel.Visible?"03  高级配置  ▾   点击收起":"03  高级配置  ▸   点击展开微调";};
            chips.SelectedIndexChanged+=(s,e)=> {Chip c=(Chip)chips.SelectedItem; heap.Maximum=c.Ram-8;heap.Value=c.Heap;tick.Value=1000;priorities.Value=7;timers.Checked=c.Timers;};chips.SelectedIndex=0;
            var logCard=Card("04  移植日志");layout.Controls.Add(logCard,0,5);
            logs=new RichTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Color.FromArgb(248,250,253),ForeColor=ForeColor,Font=new Font("Microsoft YaHei UI",10F),Location=new Point(18,42),Size=new Size(700,145),Anchor=AnchorStyles.Top|AnchorStyles.Left};logCard.Controls.Add(logs);
            logCard.Resize+=(s,e)=>{logs.Size=new Size(Math.Max(Dip(50),logCard.ClientSize.Width-Dip(36)),Math.Max(Dip(30),logCard.ClientSize.Height-Dip(54)));};
            var bottom=new Panel{Dock=DockStyle.Fill}; layout.Controls.Add(bottom,0,6);
            start=Button("开始一键移植",Color.FromArgb(45,104,235),Color.White); start.Font=new Font(Font.FontFamily,14,FontStyle.Bold);start.Dock=DockStyle.Right;start.Width=280;bottom.Controls.Add(start);
            status=new Label{Text="就绪 · 原文件自动备份",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.FromArgb(105,116,137)};bottom.Controls.Add(status);
            start.Click+=Start; FormClosing+=(s,e)=>{if(busy){e.Cancel=true;MessageBox.Show(this,"正在写入工程，请等待完成后关闭。","正在移植",MessageBoxButtons.OK,MessageBoxIcon.Information);}};
            Log("请选择 STM32 工程根文件夹（包含 Core/Inc 和 CMakeLists.txt）。");
            Log("重复运行将覆盖生成文件；修改前会自动备份原文件和旧内核目录。");
            Log("默认自动创建示例任务并启动调度器，可在高级配置关闭。");
            layout.ResumeLayout(false);
            ResumeLayout(true);
        }
        // Resize 回调中的尺寸也按当前屏幕 DPI 换算，避免原生缩放后又被写回 96 DPI。
        int Dip(int value) { return (int)Math.Round(value * DeviceDpi / 96.0); }
        Panel Card(string title)
        {var p=new Panel{BackColor=Color.White,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,12)};p.Controls.Add(new Label{Text=title,AutoSize=true,Location=new Point(18,12),Font=new Font(Font.FontFamily,10,FontStyle.Bold)});return p;}
        Button Button(string text,Color back,Color fore)
        {return new Button{Text=text,BackColor=back,ForeColor=fore,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,Height=34,FlatAppearance={BorderSize=0},Margin=new Padding(0,0,0,8)};}
        TextBox PathRow(Panel p,string caption,int y,bool isSource)
        {
            p.Controls.Add(new Label{Text=caption,Location=new Point(18,y+5),AutoSize=true});
            var t=new TextBox{ReadOnly=true,ShortcutsEnabled=false,TabStop=false,BackColor=Color.FromArgb(245,247,251),Location=new Point(118,y),Width=480,Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};p.Controls.Add(t);
            var b=Button("浏览文件夹",Color.FromArgb(232,239,255),Color.FromArgb(45,90,180));b.Size=new Size(116,32);b.Location=new Point(p.Width-134,y-1);b.Anchor=AnchorStyles.Top|AnchorStyles.Right;p.Controls.Add(b);
            p.Resize+=(s,e)=>{t.Width=Math.Max(Dip(32),p.ClientSize.Width-Dip(262));b.Left=p.ClientSize.Width-Dip(134);};
            b.Click+=(s,e)=>{using(var d=new FolderBrowserDialog{Description=isSource?"选择 FreeRTOS LTS 源码包或内核文件夹":"选择 STM32 工程根文件夹",ShowNewFolderButton=false,SelectedPath=Directory.Exists(t.Text)?t.Text:""}){if(d.ShowDialog(this)==DialogResult.OK)t.Text=d.SelectedPath;}};
            return t;
        }
        NumericUpDown Number(Panel p,string label,int x,int min,int max)
        {p.Controls.Add(new Label{Text=label,AutoSize=true,Location=new Point(x,14)});var n=new NumericUpDown{Minimum=min,Maximum=max,Value=min,Location=new Point(x,40),Width=180};p.Controls.Add(n);return n;}
        void Log(string message)
        {if(InvokeRequired){BeginInvoke(new Action<string>(Log),message);return;}logs.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+message+Environment.NewLine);logs.SelectionStart=logs.TextLength;logs.ScrollToCaret();}
        void Start(object sender,EventArgs e)
        {
            if(busy) return;
            if(string.IsNullOrWhiteSpace(source.Text)||string.IsNullOrWhiteSpace(project.Text)){notify("请通过“浏览文件夹”选择源码和工程路径。","路径未选择",MessageBoxIcon.Warning);return;}
            var chip=chips.SelectedItem as Chip;
            if(chip==null){notify("请先选择芯片型号。","芯片未选择",MessageBoxIcon.Warning);return;}
            var o=new Options{Source=source.Text,Project=project.Text,Chip=chip,Heap=(int)heap.Value,Tick=(int)tick.Value,Priorities=(int)priorities.Value,Timers=timers.Checked,WithDemoTask=demo.Checked};
            SetRunning(true);Log("开始移植："+o.Chip.Name);
            var worker=new BackgroundWorker();worker.DoWork+=(s,args)=>Porter.Run(o,Log);
            worker.RunWorkerCompleted+=(s,args)=>{
                SetRunning(false);
                if(args.Error!=null){status.Text="未完成 · 请查看提示";string message=ChineseError(args.Error);Log("移植未完成："+message);notify(message,"移植未完成",MessageBoxIcon.Error);}
                else{status.Text="完成 · 已自动接入工程";notify("移植完成！接下来 3 步：\n\n1. 引入构建：已自动接入。请在 VS Code 点击重新配置并构建。\n\n2. HAL 时基：建议在 CubeMX 将 HAL 时基改为定时器；任务延时请使用任务延时接口。详见生成的移植说明。\n\n3. 示例任务："+(o.WithDemoTask?"已在 main.c 用户区域自动接入示例并启动调度器，可修改 rtosporter_demo.c 中的任务。":"请参考 FreeRTOS 中的“示例任务.c.txt”创建任务并启动调度器。")+"\n\n原文件已备份到工程的“FreeRTOS移植备份”文件夹。","移植成功",MessageBoxIcon.Information);}
                worker.Dispose();
            };worker.RunWorkerAsync();
        }
        void SetRunning(bool running)
        {
            busy=running;
            // 隐藏的高级配置在表格布局中不可查询，直接使用创建时保存的引用。
            foreach(Control section in configurationSections) section.Enabled=!running;
            start.Enabled=!running;
            start.Text=running?"正在自动移植……":"开始一键移植";
            if(running) status.Text="执行中 · 请稍候";
        }
        static string ChineseError(Exception e)
        {if(e is UnauthorizedAccessException)return "无法写入文件，请检查工程是否只读或被其他程序占用。";if(e is IOException)return "文件操作失败，请检查磁盘空间、路径长度和文件占用情况。工程如有改动会尝试自动还原。";if(e is ArgumentException || e is NotSupportedException)return "所选路径无效，请重新浏览选择。";return e.GetType()==typeof(Exception)?e.Message:"运行时发生异常，请关闭占用文件的程序并重试。";}
    }
    static class Program
    {
        [STAThread] static int Main(string[] args)
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new MainForm());return 0;
        }
    }
}
