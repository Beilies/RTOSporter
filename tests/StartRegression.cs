using System;
using System.Reflection;
using System.IO;
using System.Windows.Forms;
using RtosPorter;
class StartRegression
{
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        try {
            foreach(bool expanded in new[]{false,true}) Run(args[0],expanded);
            Console.WriteLine("开始按钮回归验证：全部通过");return 0;
        } catch(Exception e) {Console.WriteLine(e);return 1;}
    }
    static void Check(bool condition,string message) {if(!condition)throw new Exception(message);}
    static object Field(MainForm form,string name) { return typeof(MainForm).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form); }
    static void Run(string source,bool expanded)
    {
        string root=Path.Combine(Path.GetTempPath(),"RTOSporter-GUI-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"Core/Inc"));Directory.CreateDirectory(Path.Combine(root,"Core/Src"));
        File.WriteAllText(Path.Combine(root,"CMakeLists.txt"),"cmake_minimum_required(VERSION 3.22)\nproject(check C)\nadd_executable(check Core/Src/main.c)\n");
        File.WriteAllText(Path.Combine(root,"Core/Src/stm32_test_it.c"),"void SVC_Handler(void) {}\nvoid PendSV_Handler(void) {}\nvoid SysTick_Handler(void) { HAL_IncTick(); }\n");
        File.WriteAllText(Path.Combine(root,"Core/Src/main.c"),"/* USER CODE BEGIN Includes */\n/* USER CODE END Includes */\nint main(void) {\n/* USER CODE BEGIN 2 */\n/* USER CODE END 2 */\nfor (;;) {} }\n");
        Exception failure=null;MainForm form=null;int phase=0,notifications=0;
        Action<Exception> fail=e=>{failure=e;typeof(MainForm).GetField("busy",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(form,false);form.Close();};
        form=new MainForm((message,title,icon)=>{
            try {
                notifications++;
                Check(!(bool)Field(form,"busy") && ((Button)Field(form,"start")).Enabled,"结束后按钮未恢复");
                foreach(Control control in (Control[])Field(form,"configurationSections")) Check(control.Enabled,"结束后配置未恢复");
                Check(((Panel)Field(form,"advancedPanel")).Visible==expanded,"高级配置展开状态改变");
                if(phase==0) {
                    Check(title=="移植未完成" && icon==MessageBoxIcon.Error,"无效工程未显示中文错误");
                    phase=1;
                    form.BeginInvoke(new Action(()=>{
                        try {
                            ((TextBox)Field(form,"project")).Text=root;
                            ((Button)Field(form,"start")).PerformClick();
                            Check((bool)Field(form,"busy"),"重试没有启动");
                            Check(!((Button)Field(form,"start")).Enabled,"启动后按钮未禁用");
                            typeof(MainForm).GetMethod("Start",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(form,new object[]{null,EventArgs.Empty});
                        } catch(Exception e) {fail(e);}
                    }));
                } else {
                    Check(title=="移植成功" && icon==MessageBoxIcon.Information,"重试未成功："+message);
                    Check(File.Exists(Path.Combine(root,"Core/Inc/FreeRTOSConfig.h")),"未生成配置");
                    Check(File.Exists(Path.Combine(root,"FreeRTOS/freertos.cmake")),"未生成构建文件");
                    Check(notifications==2,"重复点击启动了多个后台操作");form.Close();
                }
            } catch(Exception e) {fail(e);}
        });
        using(form) using(var timeout=new Timer{Interval=15000}) {
            timeout.Tick+=(s,e)=>fail(new Exception("后台完成回调超时"));timeout.Start();
            form.Shown+=(s,e)=>form.BeginInvoke(new Action(()=>{
                try {
                    if(expanded) ((Button)Field(form,"advanced")).PerformClick();
                    Check(((Panel)Field(form,"advancedPanel")).Visible==expanded,"初始展开状态错误");
                    if(!expanded) Check(((TableLayoutPanel)Field(form,"layout")).GetControlFromPosition(0,4)==null,"未复现隐藏行条件");
                    ((TextBox)Field(form,"source")).Text=source;
                    ((TextBox)Field(form,"project")).Text=Path.Combine(root,"missing-project");
                    ((Button)Field(form,"start")).PerformClick();
                    Check((bool)Field(form,"busy"),"开始点击没有启动后台操作");
                    foreach(Control control in (Control[])Field(form,"configurationSections")) Check(!control.Enabled,"启动后配置未禁用");
                } catch(Exception ex) {fail(ex);}
            }));Application.Run(form);
        }
        if(failure!=null) throw failure;
        Console.WriteLine((expanded?"展开":"折叠")+"高级配置：启动、错误恢复、重试成功及重复点击保护通过");
    }
}
