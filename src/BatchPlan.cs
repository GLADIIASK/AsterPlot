using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AsterPlot
{
    public sealed partial class Sheet
    {
        internal TitleData Stamp {get;set;}
        public bool PaperChosen, CustomTitle, OtherSpace;
        // Source geometry, independent of later paper overrides and print settings.
        public bool InModelAuto;
        public double ModelMmPerUnit=1;
        public bool BelowMinimum(double denominator){
            if(!InModelAuto||denominator<=0||!(ModelMmPerUnit>0)||Double.IsInfinity(ModelMmPerUnit))return false;
            double n=Math.Max(Math.Max(Box.W,Box.H)/Width[PreferredPaper],Math.Min(Box.W,Box.H)/Height[PreferredPaper])*ModelMmPerUnit;
            // A slightly short measured frame can still be a nominal 1:N sheet.
            return n>0 && n+denominator*1e-9<denominator*0.99;
        }
        public bool MatchedFixed {get; internal set;}
        public bool ReviewPaper {get{return Stamp==null&&(NeedsReview||PrefersCommonPaper)&&!PaperChosen&&!MatchedFixed;}}
        public string SpaceName;
        public long SpaceHandle;
        public double PrintRatio, MarginMm;
        public double PaperWidth { get {return Wide ? Width[Paper] : Height[Paper];} }
        public double PaperHeight { get {return Wide ? Height[Paper] : Width[Paper];} }
        public double MinimumScale { get {return Math.Max(Box.W/(PaperWidth-2*MarginMm),Box.H/(PaperHeight-2*MarginMm));} }
        internal bool IntegerLabel;
        public bool TooLarge {get{return PrintRatio>0 && MinimumScale>PrintRatio*1.000001;}}
        internal void SetPrintRatio(double raw,bool roundAuto){
            PrintRatio=raw;
            IntegerLabel=roundAuto&&raw>=10&&raw<=1e9;
            if(!IntegerLabel)return;
            // Round only after dividing both source edges by the chosen sheet.
            // If rounding down would lose any of the frame, retain the exact fit.
            double rounded=(double)Math.Round((decimal)raw,2,MidpointRounding.AwayFromZero);
            PrintRatio=Math.Max(Factor,rounded);
        }
        public string ActualScaleText {
            get {return PrintRatio==0 ? "适合纸张" : "1:" + PrintRatio.ToString("0.######",CultureInfo.InvariantCulture);}
        }
        public string ScaleText {
            get {return IntegerLabel?"1:"+Math.Round(PrintRatio,0,MidpointRounding.AwayFromZero)
                .ToString("0",CultureInfo.InvariantCulture):ActualScaleText;}
        }
        public string ScaleDetail {
            get {return "实际出图比例  "+ActualScaleText+(ScaleText!=ActualScaleText?"\n列表取整显示，打印保留完整图框。":"");}
        }
    }

    // A row is a sheet, never a grid index. Reordering or excluding another
    // sheet must not transfer a paper choice or a hand-edited name to this one.
    public sealed class BatchPlan
    {
        public readonly List<Sheet> Items;
        internal readonly bool Framed;
        internal string TitleRule="";
        readonly List<Sheet> all, original;
        readonly HashSet<Sheet> removed = new HashSet<Sheet>();
        readonly Stack<Sheet> undo = new Stack<Sheet>();
        public readonly BatchRules Names = new BatchRules();
        public static readonly string[] OrderNames={
            "从左到右 · 上到下","从上到下 · 左到右","原始顺序","从左到右 · 下到上",
            "从右到左 · 上到下","从右到左 · 下到上","从上到下 · 右到左",
            "从下到上 · 左到右","从下到上 · 右到左"};
        public int Order {get; private set;}
        public double Filter {get; private set;}
        public double Units=1;
        public double Margin;
        // Negative is automatic per sheet, zero is fit, positive is a batch override.
        public double Mode=-1;
        public bool SnapStandard=true;
        public const double DefaultMinimum=10;
        public double MinimumScaleDenominator {get;private set;}
        public int ExcludedByScale {get;private set;}
        public int ExcludedByArea {get; private set;}
        public int CountBelow(double n){
            return all.Count(s=>!removed.Contains(s)&&s.BelowMinimum(n));
        }
        public void SetMinimumScale(double n){
            if(!(n>=0&&n<=1000000))throw new ArgumentOutOfRangeException("n");
            MinimumScaleDenominator=n;Rebuild();
        }
        public int Total {get{return all.Count;}}
        public bool CanUndo {get{return undo.Count>0;}}
        public BatchPlan(List<Sheet> sheets,string dwg,bool manual){
            MinimumScaleDenominator=DefaultMinimum;
            Framed=sheets.Count>0&&sheets[0].Stamp!=null;
            if(sheets.Exists(s=>(s.Stamp!=null)!=Framed))throw new ArgumentException("图框型与通用型不能混合排序。");
            Items=sheets; all=new List<Sheet>(sheets);original=new List<Sheet>(sheets);
            Names.Prefix=BatchRules.DefaultPrefix(dwg);
            Sort(manual?2:0);
        }
        public void Sort(int order){
            if(order<0 || order>=OrderNames.Length+(Framed?2:0))throw new ArgumentOutOfRangeException("order");
            Order=order;
            if(order>=OrderNames.Length)order=0;
            var lookup=new Dictionary<Frame,Sheet>();
            var shapes=new List<Frame>();
            bool flipX=order==4||order==5||order==6||order==8;
            bool flipY=order==5||order==7||order==8;
            foreach(Sheet s in original){
                Frame b=s.Box;
                var f=new Frame{Id=b.Id,X1=flipX?-b.X2:b.X1,X2=flipX?-b.X1:b.X2,
                    Y1=flipY?-b.Y2:b.Y1,Y2=flipY?-b.Y1:b.Y2};
                shapes.Add(f);lookup[f]=s;
            }
            all.Clear();
            foreach(var group in shapes.GroupBy(f=>lookup[f].SpaceName))
                foreach(Frame f in Frames.Order(group.ToList(),order<=3?order:order>=6?1:0))all.Add(lookup[f]);
            if(Framed){
                var position=new Dictionary<Sheet,int>();
                for(int i=0;i<all.Count;i++)position[all[i]]=i;
                all.Sort(delegate(Sheet a,Sheet b){
                    int cmp=a.Stamp.Profile.Priority.CompareTo(b.Stamp.Profile.Priority);
                    if(cmp==0&&Order>=OrderNames.Length){
                        int field=Order==OrderNames.Length?0:2;
                        cmp=TitleNames.Compare(a.Stamp.Values[field],b.Stamp.Values[field]);
                    }
                    return cmp!=0?cmp:position[a].CompareTo(position[b]);
                });
            }
            Rebuild();
        }
        public void SetFilter(double percent){
            if(!(percent>=0 && percent<=100))throw new ArgumentOutOfRangeException("percent");
            Filter=percent; Rebuild();
        }
        public void Drop(int index){
            if(index<0||index>=Items.Count)return;
            Sheet s=Items[index];
            if(removed.Add(s))undo.Push(s);
            Rebuild();
        }
        public int Restore(){
            if(undo.Count==0)return -1;
            var restored=undo.Pop();removed.Remove(restored); Rebuild();return Items.IndexOf(restored);
        }
        public void Shift(int index,int step){
            int target=index+step;
            if(index<0||target<0||index>=Items.Count||target>=Items.Count)return;
            int a=all.IndexOf(Items[index]),b=all.IndexOf(Items[target]);
            Sheet s=all[a];all[a]=all[b];all[b]=s;Rebuild();
        }
        public void SetPaper(int index,int paper){
            if(paper< -1||paper>=Sheet.Width.Length)throw new ArgumentOutOfRangeException("paper");
            foreach(Sheet s in index<0?all:new List<Sheet>{Items[index]}){
                s.PaperChosen=paper>=0;s.Paper=paper<0?s.PreferredPaper:paper;
            }
            Refresh();
        }
        public void Edit(int index,string text){
            Sheet s=Items[index];s.Title=(text??"").Trim(); s.CustomTitle=s.Title.Length!=0;
            Refresh();
        }
        internal void EditStamp(int index,int field,string value){
            Items[index].Stamp.Values[field]=(value??"").Trim();
            Refresh();
        }
        internal string TitleProblem(){
            if(!Framed)return "";
            return CheckTitles(Items);
        }
        static string CheckTitles(List<Sheet> items){
            for(int i=0;i<items.Count;i++){
                Sheet s=items[i];
                if(!s.CustomTitle&&s.Stamp.Missing.Length!=0)
                    return "第 "+(i+1)+" 张缺少"+s.Stamp.Missing+"。请双击补填，或直接修改文件名。";
            }
            try{BatchRules.FileStems(items.ConvertAll(s=>s.Title));}
            catch(ArgumentException ex){return ex.Message;}
            return "";
        }
        void Rebuild(){
            // Paper-space sheets in mm are much smaller than model-space outlines.
            var small=new HashSet<Sheet>();
            if(Filter>0)foreach(var group in all.GroupBy(s=>s.SpaceName)){
                var members=group.ToArray();
                bool[] excluded=BatchRules.Excluded(Array.ConvertAll(members,s=>s.Box.W*s.Box.H),Filter);
                for(int j=0;j<members.Length;j++)if(excluded[j])small.Add(members[j]);
            }
            Items.Clear();ExcludedByArea=ExcludedByScale=0;
            for(int i=0;i<all.Count;i++){
                Sheet s=all[i];s.Selected=false;
                if(removed.Contains(s))continue;
                if(s.BelowMinimum(MinimumScaleDenominator)){ExcludedByScale++;continue;}
                if(small.Contains(s)){ExcludedByArea++;continue;}
                s.Selected=true;Items.Add(s);
            }
            Refresh();
        }
        public void Refresh(){
            for(int i=0;i<Items.Count;i++){
                Sheet s=Items[i];
                if(!Framed&&!s.CustomTitle)s.Title=Names.NameAt(i);
                int fixedPaper=!Framed&&!s.PaperChosen&&Mode>0?s.FitAtScale(Mode):-1;
                s.MatchedFixed=fixedPaper>=0;
                if(!s.PaperChosen)s.Paper=Framed?s.Stamp.Profile.Paper:s.MatchedFixed?fixedPaper:s.PreferredPaper;
                if(Framed&&!s.CustomTitle)s.Title=s.Stamp.FileName(TitleRule,s.Paper);
                s.MarginMm=Margin;
                double auto=s.AutoRatio;
                if(Margin>0){
                    s.SetPrintRatio(Mode>0?Mode:s.MinimumScale,false);
                    continue;
                }
                double raw=Mode>=0?Mode:auto>0?(SnapStandard&&s.Factor>=10?s.Factor:auto):(Framed||s.PaperChosen||s.IsExtended? s.Factor:Units>=s.Factor?Units:0);
                s.SetPrintRatio(raw,SnapStandard&&Mode<0);
            }
        }
        public static string CheckOutput(List<Sheet> items,string folder,string merged,bool single,bool keep){
            string[] pages;
            return ResolveOutput(items,folder,merged,single,keep,false,out pages);
        }
        internal static string ResolveOutput(List<Sheet> items,string folder,string merged,bool single,bool keep,bool selecting,out string[] paths){
            if(items.Count==0)throw new InvalidOperationException("尚未选择图纸。");
            if(items[0].Stamp!=null){
                string problem=CheckTitles(items);
                if(problem.Length>0)throw new ArgumentException(problem);
            }
            if(BatchRules.IsBlank(folder))throw new ArgumentException("请先选择输出目录。");
            paths=BatchRules.PagePaths(folder, single||keep?items.ConvertAll(s=>s.Title):new List<string>(),selecting);
            if(single)return Path.GetFullPath(folder);
            string target=BatchRules.PagePaths(folder,new[]{merged},selecting)[0];
            foreach(string p in paths)if(String.Equals(p,target,StringComparison.OrdinalIgnoreCase))
                throw new IOException("合并文件与分图同名，请更改合并文件名。");
            return target;
        }
    }
}
