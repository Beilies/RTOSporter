using System;
using System.IO;
using RtosPorter;
class DemoRegression
{
    static int Main(string[] args)
    {
        try {
            string root=args[1], main=Path.Combine(root,"Core/Src/main.c");
            string original="/* USER CODE BEGIN Includes */\n/* USER CODE END Includes */\nint main(void) {\n/* USER CODE BEGIN 2 */\n/* USER CODE END 2 */\nfor (;;) {} }\n";
            File.WriteAllText(main,original);
            var o=new Options{Source=args[0],Project=root,Chip=Chip.All[0],Heap=6,WithDemoTask=true};
            o.Tick=500;bool badTick=false;
            try { Porter.Run(o,s=>{}); }catch(Exception e){badTick=e.Message.Contains("1000 Hz");}
            if(!badTick)throw new Exception("未拒绝非毫秒 SysTick 时基");
            o.Tick=1000;
            Porter.Run(o,s=>{});string once=File.ReadAllText(main);
            Porter.Run(o,s=>{});
            if(File.ReadAllText(main)!=once) throw new Exception("示例重复插入不幂等");
            o.WithDemoTask=false;Porter.Run(o,s=>{});
            if(File.ReadAllText(main)!=original || File.Exists(Path.Combine(root,"FreeRTOS/rtosporter_demo.c"))) throw new Exception("关闭示例后未清理自身代码");
            File.WriteAllText(main,original+"void old(void) { vTaskStartScheduler(); }\n");
            o.WithDemoTask=true;bool rejected=false;
            try {Porter.Run(o,s=>{});}catch(Exception e){rejected=e.Message.Contains("已有调度器");}
            if(!rejected)throw new Exception("重复调度器未被拒绝");
            File.WriteAllText(main,original);Porter.Run(o,s=>{});
            Console.WriteLine("示例任务：自动插入、重复运行、关闭清理、调度器冲突保护通过");return 0;
        } catch(Exception e){Console.WriteLine(e.Message);return 1;}
    }
}
