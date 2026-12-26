using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.ApplicationServices;
using AApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly:CommandClass(typeof(AsterPlot.Commands))]
[assembly:ExtensionApplication(typeof(AsterPlot.Commands))]
namespace AsterPlot
{
    public sealed class Commands : IExtensionApplication
    {
        public void Initialize(){
            CadEntry.Install();
            var d=AApp.DocumentManager.MdiActiveDocument;
            if(d!=null)d.Editor.WriteMessage("\n星绘 0.3.2 加载完成  |  XDY 通用型  ·  XDYK 图框型  ·  XDYLIB 图框库  ·  XDYT 同款  ·  XDYS 手选  ·  XDYW 逐张框取  ·  XDYSET 过滤设置\n");
        }
        public void Terminate(){CadReviewSession.Shutdown();CadEntry.Uninstall();}
        [CommandMethod(CadReviewSession.ActionName,CommandFlags.Modal|CommandFlags.NoHistory|CommandFlags.NoUndoMarker)]
        public void CompleteReview(){
            Document d=AApp.DocumentManager.MdiActiveDocument;
            if(d==null)return;
            var id=d.Editor.GetString("\n星绘批次：");
            if(id.Status==Autodesk.AutoCAD.EditorInput.PromptStatus.OK)
                CadReviewSession.ExecutePending(d,id.StringResult);
        }
        [CommandMethod("XDYSET",CommandFlags.Modal|CommandFlags.NoUndoMarker)]
        public void FilterSettings(){
            try{
                var d=AApp.DocumentManager.MdiActiveDocument;
                if(d!=null&&CadReviewSession.ConfigureOpenList(d))return;
                using(var options=new BatchOptions(null,false,UiDpi.ScreenDpi(),FilterPreferences.ForUser()))
                    AApp.ShowModalDialog(options);
            }catch(System.Exception ex){AApp.ShowAlertDialog("星绘 | "+ex.Message);}
        }
        [CommandMethod("XDYK",CommandFlags.Modal)]public void FrameBatch(){Run("K");}
        [CommandMethod("XDYLIB",CommandFlags.Modal)]public void FrameLibrary(){Run("L");}
        [CommandMethod("XDY",CommandFlags.Modal)]public void Main(){Run("A");}
        [CommandMethod("XDYT",CommandFlags.Modal)]public void ByTemplate(){Run("T");}
        [CommandMethod("XDYS",CommandFlags.Modal)]public void Explicit(){Run("S");}
        [CommandMethod("XDYW",CommandFlags.Modal)]public void ByWindow(){Run("W");}
        static Document sample;
        static string directory;
        static string DemoFolder(string basepath){
            // The installed bundle must contain only its own files. Keep
            // self-test evidence with the user even if it is later removed.
            var dir=new DirectoryInfo(basepath);
            if(!dir.Name.Equals("Contents",StringComparison.OrdinalIgnoreCase)||dir.Parent==null||
                !dir.Parent.Name.Equals("AsterPlot.bundle",StringComparison.OrdinalIgnoreCase))return basepath;
            string home=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if(BatchRules.IsBlank(home)||!Path.IsPathRooted(home))
                throw new DirectoryNotFoundException("无法定位文档目录，未写入自检文件。");
            return Directory.CreateDirectory(Path.Combine(Path.Combine(home,"AsterPlot"),"自检")).FullName;
        }
        [CommandMethod("XDYCS",CommandFlags.Session)]public void Test(){
            CadReviewSession.Shutdown();
            var docs=AApp.DocumentManager;
            string basepath=Path.GetDirectoryName(typeof(Commands).Assembly.Location);
            string file=Path.Combine(basepath,"AsterPlot-Demo.dxf");
            string evidence=null;
            try{
                evidence=DemoFolder(basepath);
                if(!File.Exists(file))throw new FileNotFoundException("未找到随包样图 AsterPlot-Demo.dxf。请保留 DLL 旁的样图。");
                Document demo=null;
                foreach(Document existing in docs){
                    if(string.Equals(existing.Name,file,StringComparison.OrdinalIgnoreCase)){demo=existing;break;}
                }
                if(demo==null)demo=docs.Open(file,true);
                if(demo==null)throw new InvalidOperationException("无法打开 DXF 样图。");
                docs.MdiActiveDocument=demo;
                sample=demo;directory=evidence;
                demo.SendStringToExecute("XDYDEMO ",true,false,false);
            }catch(System.Exception ex){
                if(evidence!=null)Log(Path.Combine(evidence,"Test-Open-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".txt"),ex.ToString());
                AApp.ShowAlertDialog("未能打开样图，请手动打开 AsterPlot-Demo.dxf 后执行 XDYDEMO。\n"+ex.Message);
            }
        }
        [CommandMethod("XDYDEMO",CommandFlags.Modal)]public void Demo(){CadReviewSession.Shutdown();Run("TEST");}
        static void Log(string file,string value){
            if(String.IsNullOrEmpty(file))return;
            try{File.AppendAllText(file,value+"\r\n",System.Text.Encoding.UTF8);}catch(System.Exception){}
        }
        static object Property(object obj,string key){
            return obj.GetType().InvokeMember(key,System.Reflection.BindingFlags.GetProperty,null,obj,null);
        }
        static void ShowStyle(string name){
            if(!String.Equals(Path.GetFileName(name),name,StringComparison.Ordinal)||
               !(name.EndsWith(".ctb",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".stb",StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("请先选择打印样式。");
            string exe=Path.Combine(Path.GetDirectoryName(typeof(AApp).Assembly.Location),"styexe.exe");
            if(!File.Exists(exe))throw new FileNotFoundException("未找到当前 AutoCAD 版本的打印样式编辑器。");
            string paths=Convert.ToString(Property(Property(AApp.Preferences,"Files"),"PrinterStyleSheetPath"));
            foreach(string baseDir in paths.Split(';')){
                string dir=Environment.ExpandEnvironmentVariables(baseDir.Trim());
                if(!Path.IsPathRooted(dir))continue;
                string path=Path.Combine(dir,name);
                if(!File.Exists(path))continue;
                using(var child=Process.Start(new ProcessStartInfo(exe,"\""+path+"\""){UseShellExecute=false})){}
                return;
            }
            throw new FileNotFoundException("在当前 CAD 打印样式目录中找不到 "+name);
        }
        internal static void Report(Document d,int count,string path,string retained,bool open){
            string done="已完成 "+count+" 张图纸。"+Environment.NewLine+path;
            if(!String.IsNullOrEmpty(retained))done+=Environment.NewLine+"分图保留在 "+retained;
            d.Editor.WriteMessage("\n星绘 | "+done+"\n");
            if(open){
                try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return;}
                catch(System.Exception){}
            }
            AApp.ShowAlertDialog(done);
        }
        static void Run(string mode){
            var d=AApp.DocumentManager.MdiActiveDocument;
            if(d==null)return;
            if(mode!="TEST"&&CadReviewSession.BringToFront(d))return;
            var ed=d.Editor;
            PrintJob job=null;string log=null;
            bool test=mode=="TEST";
            try{
                string name=d.Name;
                string folder=Convert.ToString(AApp.GetSystemVariable("DWGPREFIX"));
                if(test){
                    bool knownDemo=d==sample&&!String.IsNullOrEmpty(directory);
                    string expected=Path.Combine(Path.GetDirectoryName(typeof(Commands).Assembly.Location),"AsterPlot-Demo.dxf");
                    if(knownDemo){folder=directory;sample=null;directory=null;}
                    if(!String.Equals(Path.GetFullPath(name),expected,StringComparison.OrdinalIgnoreCase)&&
                        !(knownDemo&&String.Equals(Path.GetFileNameWithoutExtension(name),"AsterPlot-Demo",StringComparison.OrdinalIgnoreCase)&&
                        String.Equals(Path.GetDirectoryName(name),Path.GetDirectoryName(expected),StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("自检仅适用于随包的 AsterPlot-Demo.dxf。请先打开样图。");
                    if(!knownDemo)folder=DemoFolder(Path.GetDirectoryName(expected));
                    log=Path.Combine(folder,"Test-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".txt");
                    Log(log,"AsterPlot 0.3.2    "+AApp.GetSystemVariable("ACADVER"));
                }
                bool framed=mode=="K"||mode=="L";
                List<TitleProfile> library=framed?TitleCommands.Choose(d,mode=="L"):null;
                if(framed && library==null)return;
                job=new PrintJob(d);
                var sheets=framed?new TitleCad(d).Collect(library):new ReadFrames(d).Collect(mode);
                if(sheets==null)return;
                if(framed&&sheets.Count==0)throw new InvalidOperationException("没有匹配到已录入的图框块。可用 XDYLIB 录入图框，或用 XDY 进行通用型批打印。");
                if(sheets.Count==0)throw new InvalidOperationException("未识别到图框。输入 XDYT 点一个图框作样本，或用 XDYW 逐张指定对角点。");
                if(sheets.Count>1500)throw new InvalidOperationException("候选图框超过 1500 张。请缩小范围，或用 XDYT 点选样本。");
                string[] styles=job.Styles();
                if(!test){
                    var dialog=new Review(sheets,styles,name,mode=="W"||mode=="S",UiDpi.ScreenDpi(),FilterPreferences.ForUser());
                    dialog.EditStyle=ShowStyle;
                    CadReviewSession.Open(d,dialog);
                    return;
                }
                {
                    Log(log,"Frames="+sheets.Count);
                    List<Frame> ordered=Frames.Order(sheets.ConvertAll(s=>s.Box),0);
                    sheets.Sort(delegate(Sheet a,Sheet b){return ordered.IndexOf(a.Box).CompareTo(ordered.IndexOf(b.Box));});
                    foreach(Sheet item in sheets)Log(log,item.Box.Kind+" "+item.Box.W+" x "+item.Box.H+"   A"+item.Paper+" "+item.Wide);
                    if(sheets.Count!=3||sheets[0].Paper!=3||sheets[1].Paper!=4||sheets[2].Paper!=2||
                       !sheets[0].Wide||sheets[1].Wide||!sheets[2].Wide)throw new InvalidOperationException("样图框数、图幅或横竖顺序不符，已停止。");
                    string style=Array.Find(styles,s=>String.Equals(s,"monochrome.ctb",StringComparison.OrdinalIgnoreCase))??"";
                    string dest=Path.ChangeExtension(log,".pdf");
                    for(int i=0;i<sheets.Count;i++){sheets[i].PrintRatio=sheets[i].AutoRatio;Log(log,"比例 "+sheets[i].ActualScaleText);sheets[i].Title=(i+1).ToString("000")+"  "+sheets[i].Title;}
                    Log(log,"Style="+style+" BACKGROUNDPLOT="+AApp.GetSystemVariable("BACKGROUNDPLOT"));
                    string result=job.Run(sheets,dest,style,false,false);
                    string done="已完成 "+sheets.Count+" 张图纸。"+Environment.NewLine+result;
                    ed.WriteMessage("\n星绘 | "+done+"\n");
                    Log(log,"PASS    BACKGROUNDPLOT="+AApp.GetSystemVariable("BACKGROUNDPLOT")+"\r\n"+done);
                }
            }catch(System.Exception ex){
                string error="星绘 | "+ex.Message;
                if(job!=null&&!String.IsNullOrEmpty(job.PagesDir))error+="\n本批次暂存位置\n"+job.PagesDir;
                ed.WriteMessage("\n"+error+"\n");Log(log,error+"\r\n"+ex.ToString());
                if(!test&&!(ex is Autodesk.AutoCAD.Runtime.Exception && ((Autodesk.AutoCAD.Runtime.Exception)ex).ErrorStatus==ErrorStatus.UserBreak))AApp.ShowAlertDialog(error);
            }
        }
    }
}
