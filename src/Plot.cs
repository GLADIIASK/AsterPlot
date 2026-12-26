using System;
using System.IO;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using AApp=Autodesk.AutoCAD.ApplicationServices.Application;
using PType=Autodesk.AutoCAD.DatabaseServices.PlotType;
namespace AsterPlot
{
    internal sealed class PrintJob
    {
        readonly Document doc;
        readonly Database db;
        readonly PlotSettingsValidator validator;
        readonly ObjectId layout;
        readonly Matrix3d toDcs;
        readonly Dictionary<int,string> media=new Dictionary<int,string>();
        const string Driver="DWG To PDF.pc3";
        public string PagesDir,Step;
        public PrintJob(Document d){
            doc=d;db=doc.Database;
            if(!db.TileMode && Convert.ToInt32(AApp.GetSystemVariable("CVPORT"))!=1)
                throw new InvalidOperationException("请先双击视口外的布局纸面，再运行命令。");
            using(var v=doc.Editor.GetCurrentView()){
                if(v.PerspectiveEnabled||!v.ViewDirection.GetNormal().IsEqualTo(Vector3d.ZAxis,new Tolerance(1e-6,1e-6))||Math.Abs(Math.IEEERemainder(v.ViewTwist,Math.PI*2))>1e-6)
                    throw new InvalidOperationException("请先切换到无旋转的世界俯视平面，再运行命令。");
                Matrix3d m=Matrix3d.PlaneToWorld(v.ViewDirection);
                m=Matrix3d.Displacement(v.Target-Point3d.Origin)*m;
                m=Matrix3d.Rotation(-v.ViewTwist,v.ViewDirection,v.Target)*m;
                toDcs=m.Inverse();
            }
            using(Transaction tr=db.TransactionManager.StartTransaction()){
                layout=((BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead)).LayoutId;
                tr.Commit();
            }
            validator=PlotSettingsValidator.Current;
        }
        public string[] Styles(){
            var list=new List<string>();
            using(PlotSettings ps=new PlotSettings(db.TileMode)){
                validator.RefreshLists(ps);
                string suffix=Convert.ToInt32(AApp.GetSystemVariable("PSTYLEMODE"))==1?".ctb":".stb";
                foreach(string s in validator.GetPlotStyleSheetList())if(s.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))list.Add(s);
            }
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            list.Insert(0,"沿用当前布局");
            return list.ToArray();
        }
        string Match(PlotSettings ps,int paper){
            if(media.ContainsKey(paper))return media[paper];
            int best=-1;string match=null;
            foreach(string item in validator.GetCanonicalMediaNameList(ps)){
                int n=Sheet.MediaScore(item,paper);
                if(n>best){best=n;match=item;}
            }
            media[paper]=match;return match;
        }
        // The PDF driver can lack some longer sheets. Draw the same window at
        // exactly the requested scale on a larger, symmetrically printable sheet.
        // Only the blank, centred excess is removed by ValidatePages.
        bool Prepare(PlotSettings ps,Sheet s,string style){
            Step="选择 DWG To PDF.pc3";
            validator.SetPlotConfigurationName(ps,Driver,null);
            validator.RefreshLists(ps);
            int actual=s.Paper;
            Step="匹配 "+Sheet.PaperName(s.Paper)+" 纸张";
            string match=Match(ps,actual);
            double ratio=s.PrintRatio;
            // For full-scale sheets, prefer a truly borderless driver entry.
            if(s.IsExtended && (match==null || (ratio>0 && Sheet.MediaScore(match,actual)<10))){
                int area=int.MaxValue;
                for(int i=0;i<Sheet.Width.Length;i++){
                    int size=Sheet.Width[i]*Sheet.Height[i];
                    if(i==s.Paper || size>=area||Sheet.Width[i]<Sheet.Width[s.Paper]||
                       Sheet.Height[i]<Sheet.Height[s.Paper])continue;
                    string next=Match(ps,i);
                    if(next==null||Sheet.MediaScore(next,i)<10)continue;
                    match=next;actual=i;area=size;
                }
            }
            if(match==null)throw new InvalidOperationException(Driver+" 没有可容纳 "+Sheet.PaperName(s.Paper)+" 的纸张。请更改纸型。");
            bool crop=actual!=s.Paper;
            if(crop&&ratio==0)ratio=s.Factor;
            validator.SetCanonicalMediaName(ps,match);
            validator.SetPlotPaperUnits(ps,PlotPaperUnit.Millimeters);
            validator.SetPlotRotation(ps,PlotRotation.Degrees000);
            Point2d paper=ps.PlotPaperSize;
            if(Math.Abs(Math.Max(paper.X,paper.Y)-Sheet.Width[actual])>0.6 ||
               Math.Abs(Math.Min(paper.X,paper.Y)-Sheet.Height[actual])>0.6)
                throw new InvalidOperationException("驱动返回的实际纸张与选定图幅不同。");
            bool rotate=s.Wide!=(paper.X>paper.Y);
            validator.SetPlotRotation(ps,rotate?PlotRotation.Degrees090:PlotRotation.Degrees000);
            Step="设置打印窗口";
            // Never use a rounded display denominator to shrink the source window.
            Frame b=s.Box;
            Point3d a=new Point3d(b.X1,b.Y1,0).TransformBy(toDcs);
            Point3d c=new Point3d(b.X2,b.Y2,0).TransformBy(toDcs);
            validator.SetPlotWindowArea(ps,new Extents2d(Math.Min(a.X,c.X),Math.Min(a.Y,c.Y),Math.Max(a.X,c.X),Math.Max(a.Y,c.Y)));
            validator.SetPlotType(ps,PType.Window);
            if(ratio==0){
                validator.SetUseStandardScale(ps,true);validator.SetStdScaleType(ps,StdScaleType.ScaleToFit);
            }else{
                var m=ps.PlotPaperMargins;
                if(crop&&(Math.Abs(m.MinPoint.X-m.MaxPoint.X)>0.001||Math.Abs(m.MinPoint.Y-m.MaxPoint.Y)>0.001))
                    throw new InvalidOperationException("驱动纸张的页边距不对称，无法保证加长图居中。");
                double w=paper.X-m.MinPoint.X-m.MaxPoint.X;
                double h=paper.Y-m.MinPoint.Y-m.MaxPoint.Y;
                if(!(ratio>0)||s.TooLarge||b.W/ratio>(rotate?h:w)+0.0005 || b.H/ratio>(rotate?w:h)+0.0005)
                    throw new InvalidOperationException("图面超过实际可打印范围，请换大纸或改用适合纸张。");
                validator.SetUseStandardScale(ps,false);
                validator.SetCustomPrintScale(ps,new CustomScale(1,ratio));
            }
            validator.SetPlotCentered(ps,true);
            if(!String.IsNullOrEmpty(style)){
                Step="设置打印样式 "+style;
                validator.SetCurrentStyleSheet(ps,style);ps.PlotPlotStyles=true;
            }
            ps.PrintLineweights=true;return crop;
        }
        static void CheckValidated(PlotSettings request,PlotSettings actual){
            if(actual==null||actual.PlotPaperUnits!=PlotPaperUnit.Millimeters||
                actual.PlotRotation!=request.PlotRotation||actual.PlotType!=PType.Window||
                Math.Abs(request.PlotPaperSize.X-actual.PlotPaperSize.X)>0.6||
                Math.Abs(request.PlotPaperSize.Y-actual.PlotPaperSize.Y)>0.6||
                !actual.PlotCentered)
                throw new InvalidOperationException("CAD 校验后更改了纸张、方向或居中方式，已停止。");
            if(!request.UseStandardScale){
                var a=actual.CustomPrintScale;
                var r=request.CustomPrintScale;
                double expected=r.Denominator/r.Numerator;
                double confirmed=a.Denominator/a.Numerator;
                if(!(a.Numerator>0&&a.Denominator>0&&Math.Abs(confirmed-expected)<=1e-6*expected))
                    throw new InvalidOperationException("CAD 校验后的打印比例与列表不同，已停止。");
            }
        }
        // Only activate another layout for plotting. Collecting, reviewing and
        // cancelling a selection never require changing the user's active tab.
        void EnsureHost(){
            if(doc.IsDisposed||AApp.DocumentManager.MdiActiveDocument!=doc||doc.Database!=db)
                throw new InvalidOperationException("当前 DWG 已切换，停止本次出图。");
        }
        PrintJob ForSheet(Sheet s){
            EnsureHost();
            if(String.IsNullOrEmpty(s.SpaceName))return this;
            var layouts=LayoutManager.Current;
            if(!String.Equals(layouts.CurrentLayout,s.SpaceName,StringComparison.OrdinalIgnoreCase)){
                Step="切换到 "+s.SpaceName;layouts.CurrentLayout=s.SpaceName;
                EnsureHost();
                if(!String.Equals(layouts.CurrentLayout,s.SpaceName,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("未能激活指定布局，已停止出图。");
            }
            if(s.SpaceHandle!=0&&db.CurrentSpaceId.Handle.Value!=s.SpaceHandle)
                throw new InvalidOperationException("目标布局已被替换，请重新选图。");
            return s.OtherSpace?new PrintJob(doc):this;
        }
        void RestoreSpace(string initial){
            EnsureHost();
            if(!String.IsNullOrEmpty(initial)&&!String.Equals(LayoutManager.Current.CurrentLayout,initial,StringComparison.OrdinalIgnoreCase))
                LayoutManager.Current.CurrentLayout=initial;
        }
        bool One(Sheet sheet,string path,string style){
            bool preview=path==null;
            using(var tr=db.TransactionManager.StartTransaction())
            using(var pi=new PlotInfo())
            using(var piv=new PlotInfoValidator()){
                Layout lay=(Layout)tr.GetObject(layout,OpenMode.ForRead);
                using(PlotSettings ps=new PlotSettings(lay.ModelType)){
                    ps.CopyFrom(lay);
                    bool crop=Prepare(ps,sheet,style);
                    Step="校验打印参数";
                    pi.Layout=layout;pi.OverrideSettings=ps;
                    piv.MediaMatchingPolicy=MatchingPolicy.MatchEnabled;
                    piv.Validate(pi);
                    CheckValidated(ps,pi.ValidatedSettings);
                    if(PlotFactory.ProcessPlotState!=ProcessPlotState.NotPlotting)throw new InvalidOperationException("CAD 正在打印，请稍候重试。");
                    if(!preview&&(File.Exists(path)||Directory.Exists(path)))throw new IOException("目标文件已存在。");
                    if(preview&&crop)doc.Editor.WriteMessage("\n星绘 | 预览显示承载纸的完整范围，正式 PDF 将居中去除外围留白。");
                    Step=preview?"预览":"生成 PDF";
                    using(PlotEngine engine=preview?PlotFactory.CreatePreviewEngine(0):PlotFactory.CreatePublishEngine())
                    using(PlotPageInfo page=new PlotPageInfo()){
                        engine.BeginPlot(null,null);
                        engine.BeginDocument(pi,doc.Name,null,1,!preview,path);
                        engine.BeginPage(page,pi,true,null);
                        engine.BeginGenerateGraphics(null);
                        engine.EndGenerateGraphics(null);
                        engine.EndPage(null);
                        engine.EndDocument(null);
                        if(preview){using(var end=new PreviewEndPlotInfo())engine.EndPlot(end);}
                        else engine.EndPlot(null);
                    }
                    tr.Commit();return crop;
                }
            }
        }
        public void Preview(Sheet s,string style){
            if(PlotFactory.ProcessPlotState!=ProcessPlotState.NotPlotting)throw new InvalidOperationException("CAD 正在打印，请稍候重试。");
            string initial=s.OtherSpace?LayoutManager.Current.CurrentLayout:null;
            var bg=AApp.GetSystemVariable("BACKGROUNDPLOT");
            try{AApp.SetSystemVariable("BACKGROUNDPLOT",(short)0);ForSheet(s).One(s,null,style);}
            finally{try{RestoreSpace(initial);}finally{AApp.SetSystemVariable("BACKGROUNDPLOT",bg);}}
        }
        public string Run(List<Sheet> sheets,string target,string style,bool keep,bool separate,OutputApproval approval=null){
            if(PlotFactory.ProcessPlotState!=ProcessPlotState.NotPlotting)throw new InvalidOperationException("请等待正在运行的打印任务结束。");
            Step="校验输出位置";
            var items=sheets.FindAll(s=>s.Selected);
            using(var progress=new PrintProgress(items.Count,separate,target)){
                try{progress.Start(AApp.MainWindow.Handle);}
                catch(System.Exception error){System.Diagnostics.Debug.WriteLine(error);}
                string result=PrintSelected(items,target,style,keep,separate,approval,progress);
                progress.Stage(PrintStage.Completed);
                return result;
            }
        }
        string PrintSelected(List<Sheet> items,string target,string style,bool keep,bool separate,OutputApproval approval,PrintProgress progress){
            string initial=items.Exists(x=>x.OtherSpace)?LayoutManager.Current.CurrentLayout:null;
            var output=new BatchOutput(items,target,keep,separate,approval);
            output.OnStage=progress.Stage;
            PagesDir=output.DirectoryPath;
            object bg=AApp.GetSystemVariable("BACKGROUNDPLOT");
            try{
                AApp.SetSystemVariable("BACKGROUNDPLOT",(short)0);
                for(int i=0;i<items.Count;i++){
                    Sheet s=items[i];
                    progress.Printing(i+1,s.Title);
                    doc.Editor.WriteMessage("\n星绘 | "+(i+1)+"/"+items.Count+"  "+Sheet.PaperName(s.Paper)+(s.Wide?" 横  ":" 竖  ")+s.ActualScaleText+"  "+s.Title);
                    PrintJob job=this;
                    try{job=ForSheet(s);output.Crop[i]=job.One(s,output.Page(i),style);}
                    catch(System.Exception ex){
                        var cad=ex as Autodesk.AutoCAD.Runtime.Exception;
                        if(cad!=null&&cad.ErrorStatus==Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)throw;
                        throw new InvalidOperationException("第 "+(i+1)+" 页 · "+job.Step+" 失败\n"+ex.Message,ex);
                    }
                }
            }finally{try{RestoreSpace(initial);}finally{AApp.SetSystemVariable("BACKGROUNDPLOT",bg);}}
            Step="核验并保存 PDF";
            string result=output.Publish();
            if(output.Leftovers)doc.Editor.WriteMessage("\n输出完成，部分暂存页仍在 "+PagesDir);
            PagesDir=separate?target:Path.GetDirectoryName(target);
            return result;
        }
    }
}