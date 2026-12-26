using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly:AssemblyTitle("星绘 AsterPlot 安装与卸载")]
[assembly:AssemblyProduct("星绘 AsterPlot")]
[assembly:AssemblyVersion("0.3.2.0")]
[assembly:AssemblyFileVersion("0.3.2.0")]

namespace AsterPlot.UserSetup
{
    internal static class Program
    {
        private static bool CadRunning()
        {
            foreach (string name in new[] { "acad", "accoreconsole", "acadlt" })
            {
                Process[] list = Process.GetProcessesByName(name);
                foreach (Process process in list) process.Dispose();
                if (list.Length > 0) return true;
            }
            return false;
        }

        // No silent mode and no caller-controlled installation paths.
        [STAThread] private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                var package = new Bundle(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Assembly.GetExecutingAssembly(), CadRunning);
                using (var window = new SetupWindow(package)) Application.Run(window);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "星绘安装器", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }

    internal sealed class SetupWindow : Form
    {
        private readonly CheckBox[] versions = new CheckBox[Bundle.Years.Length];
        private readonly Button copyPath;
        private bool editable;
        private string Selected()
        {
            var items=new System.Collections.Generic.List<string>();
            foreach(var c in versions)if(c.Checked)items.Add((string)c.Tag);
            return String.Join("+",items);
        }
        private static string Describe(string choice)
        {
            return "AutoCAD "+choice.Replace("+","、");
        }
        private readonly Bundle package;
        private readonly Panel body;
        private const string Release = "0.3.2";
        private readonly TextBox status;
        private readonly Label hint;
        private readonly Button install, uninstall;
        private readonly float scale;
        private readonly Color ink = Color.FromArgb(23, 46, 66);
        private readonly Color accent = Color.FromArgb(0, 108, 102);

        private int Px(int n) { return (int)Math.Round(n * scale); }
        private T Add<T>(T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(Px(x),Px(y),Px(w),Px(h));
            body.Controls.Add(c);
            return c;
        }
        private Label Caption(string s, int y)
        {
            return Add(new Label { Text=s, TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false },24,y,570,26);
        }
        private Button Action(string s, int x, int w, EventHandler click)
        {
            var b=Add(new Button {Text=s,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,BackColor=Color.White},x,451,w,36);
            b.FlatAppearance.BorderColor=Color.FromArgb(190,204,214);
            b.Click+=click;
            return b;
        }
        internal SetupWindow(Bundle bundle)
        {
            package=bundle;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))scale=g.DpiX/96f;
            SuspendLayout();
            Text="星绘 AsterPlot "+Release+"  |  安装、升级与卸载";
            FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=false;
            Font=new Font("Microsoft YaHei UI",13f*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            BackColor=Color.White;ForeColor=ink;AutoScroll=true;
            body=new Panel { Size=new Size(Px(620),Px(511)) };
            Controls.Add(body);ClientSize=body.Size;
            var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
            Size=new Size(Math.Min(Width,screen.Width),Math.Min(Height,screen.Height));
            Add(new Label{Text="星绘   /   AsterPlot    "+Release,TextAlign=ContentAlignment.MiddleLeft,
                Font=new Font(Font.FontFamily,21f*scale,FontStyle.Bold,GraphicsUnit.Pixel),ForeColor=Color.White,
                BackColor=ink,Padding=new Padding(Px(21),0,0,0)},0,0,620,64);
            Caption("仅影响当前 Windows 用户。操作前请保存图纸并退出所有 CAD 和天正窗口。",76);
            Caption("启用 AutoCAD 版本（可多选）",110);
            for(int i=0;i<versions.Length;i++)
            {
                string year=Bundle.Years[i];
                versions[i]=Add(new CheckBox{Text=year,Tag=year,Checked=year=="2021",Cursor=Cursors.Hand,
                    AccessibleName="AutoCAD "+year,UseVisualStyleBackColor=true},25+82*i,139,78,28);
                versions[i].CheckedChanged+=delegate {install.Enabled=editable && Selected().Length>0;};
            }
            Caption("2010 需手动 NETLOAD。天正 V7.0 选 2021。2022、2023 共用 2021 版插件。",171).ForeColor=Color.SlateGray;
            Caption("插件目录",202);
            Add(new TextBox{ReadOnly=true,Text=package.Target,BorderStyle=BorderStyle.FixedSingle,
                BackColor=Color.FromArgb(245,248,250),Multiline=true,TabStop=false},24,230,570,52);
            Caption("安装状态",291);
            status=Add(new TextBox{Multiline=true,ReadOnly=true,TabStop=false,BorderStyle=BorderStyle.None,
                BackColor=Color.White,ScrollBars=ScrollBars.Vertical},24,321,570,76);
            hint=Caption("",401);
            hint.ForeColor=Color.SlateGray;
            Action("重新检查",24,88,delegate { Check(); });
            uninstall=Action("卸载",121,92,delegate { Change(false); });
            copyPath=Action("复制 2010 路径",221,128,delegate {
                try
                {
                    Clipboard.SetText(Path.Combine(package.Target,@"Contents\AsterPlot-2010.dll"));
                    hint.Text="已复制路径。在 CAD 2010 运行 NETLOAD 并粘贴路径，加载后输入 XDY 或 XDYK。";
                }
                catch(Exception ex){MessageBox.Show(this,ex.Message,"未能复制路径");}
            });
            var close=Action("关闭",358,72,delegate { Close(); });
            CancelButton=close;
            install=Action("安装",440,154,delegate { Change(true); });
            install.BackColor=accent;install.ForeColor=Color.White;install.FlatAppearance.BorderSize=0;
            ResumeLayout(true);
            Check();
        }
        private void Check()
        {
            editable=install.Enabled=uninstall.Enabled=copyPath.Enabled=false;
            foreach(var c in versions)c.Enabled=false;
            install.Text="安装";uninstall.Text="卸载";
            hint.Text="不会更改 CAD 注册表、信任路径或星绘的个人设置。";
            try
            {
                bool present=package.Inspect();
                bool older=package.CanUpgrade;
                if(present)
                {
                    foreach(var c in versions)c.Checked=Array.IndexOf(package.Installed.Split('+'),(string)c.Tag)>=0;
                    copyPath.Enabled=versions[0].Checked;
                }
                editable=!present || older;
                foreach(var c in versions)c.Enabled=editable;
                install.Enabled=editable && Selected().Length>0;
                uninstall.Enabled=present;
                status.ForeColor=accent;
                if(!present)
                {
                    status.Text="尚未安装。勾选一个或多个版本，点击「安装」。\r\n2010 安装后可点击下方「复制 2010 路径」，在 NETLOAD 中粘贴。";
                    return;
                }
                status.Text="已安装星绘 "+package.InstalledVersion+"    ·    "+Describe(package.Installed)+
                    "\r\n"+package.Count+" 个文件已校验通过。";
                if(older)
                {
                    uninstall.Text="卸载旧版";
                    install.Text="升级至 "+Release;
                    status.Text+="升级默认沿用当前启用版本，也可以在上方改选。";
                    hint.Text="升级会替换旧版。只想移除星绘时，选择「卸载旧版」。无需原安装包。";
                }
                else status.Text+="已是当前版本。更改启用范围请先卸载。";
                if(package.HasCache)status.Text+="\r\n检测到 CAD 菜单缓存，操作后将单独保留。";
            }
            catch(Exception ex){status.ForeColor=Color.Firebrick;status.Text=ex.Message.Replace("\n","\r\n");}
        }

        internal bool ConfirmAndApply(bool add, Func<string,string,bool> confirm)
        {
            bool upgrade=add && package.CanUpgrade;
            string choice=Selected();
            if(add && choice.Length==0)throw new IOException("请先勾选需要启用的 CAD 版本。");
            string title=upgrade?"确认升级":add?"确认安装":"确认卸载";
            string prompt=upgrade?"将星绘 "+package.InstalledVersion+" 升级至 "+Release+"？\n升级后启用  "+Describe(choice):
                add?"安装星绘 "+Release+"？\n启用  "+Describe(choice):
                "卸载星绘 "+package.InstalledVersion+"？\n仅移除已核验的插件文件，保留个人设置和图纸。";
            if(add && versions[0].Checked)prompt+="\n2010 需手动 NETLOAD，安装后可复制文件路径。";
            if(add && (choice.Contains("2022") || choice.Contains("2023")))
                prompt+="\n2022、2023 使用 2021 版插件，尚未经过对应 CAD 实测。";
            if(package.HasCache)prompt+="\nCAD 菜单缓存将移至同级的独立目录。";
            if(!confirm(title,prompt+"\n\n"+package.Target))return false;
            UseWaitCursor=true;
            try
            {
                if(!add)package.Uninstall();
                else if(upgrade)package.Upgrade(choice);
                else package.Install(choice);
                return true;
            }
            finally{UseWaitCursor=false;}
        }
        private void Change(bool add)
        {
            string action=!add?"卸载":package.CanUpgrade?"升级":"安装";
            try
            {
                if(!ConfirmAndApply(add,(title,prompt)=>MessageBox.Show(this,prompt,title,
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes))return;
                string result=add?"星绘 "+Release+" "+action+"完成。启动 CAD 后输入 XDY（通用型）或 XDYK（图框型）。\n首次使用图框型，可输入 XDYLIB 录入图框。":"已卸载星绘。";
                if(add && versions[0].Checked)
                    result="星绘 "+Release+" "+action+"完成。\n\n2010 请在关闭此窗口后点击「复制 2010 路径」。\n"
                        +"在 CAD 中输入 NETLOAD，将路径粘贴到文件名栏。加载后输入 XDY 或 XDYK。";
                if(package.RetainedPath!=null)
                    result+="\n\n"+(package.CleanupWarning??"已保留 CAD 菜单缓存。")+"\n"+package.RetainedPath;
                MessageBox.Show(this,result,Text,MessageBoxButtons.OK,package.CleanupWarning==null?
                    MessageBoxIcon.Information:MessageBoxIcon.Warning);
            }
            catch(Exception ex){MessageBox.Show(this,ex.Message,"未完成"+action,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            finally{Check();}
        }
    }
}
