using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using RtosPorter;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
class DpiInspection
{
    [STAThread] static void Main(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new MainForm()) {
            form.Shown+=(s,e)=>form.BeginInvoke(new Action(()=>{
                var lines=new List<string>();
                Inspect(form,lines,"");File.WriteAllLines(args[0],lines);form.Close();
            }));Application.Run(form);
        }
    }
    static void Inspect(Control c,List<string> lines,string indent)
    {
        lines.Add(indent+c.GetType().Name+" "+c.Text.Replace("\r"," ").Replace("\n"," ")+" dpi="+c.DeviceDpi+" bounds="+c.Bounds+" client="+c.ClientSize+" font="+c.Font.Size);
        foreach(Control child in c.Controls) if(child.Visible) Inspect(child,lines,indent+"  ");
    }
}
