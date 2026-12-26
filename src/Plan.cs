using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
namespace AsterPlot
{
    public sealed partial class Sheet
    {
        public readonly Frame Box;
        public readonly int Guess;
        // Keep the measured best match for diagnostics and explicit scale choices.
        // Batch defaults prefer common paper only among credible alternatives.
        public readonly int PreferredPaper;
        public bool PrefersCommonPaper {get{return Guess!=PreferredPaper;}}
        public readonly string PreferredNote;
        public readonly bool Certain;
        public bool Selected = true;
        public int Paper;
        public string Title;
        // Keep the indices A0..A4 stable. The driver code and the familiar "base A
        // sheet + longer edge" name can use different numbers, e.g. ISO A4x3
        // is a 297 x 630 mm sheet, often called A3 加长 on an architectural frame.
        sealed class Format
        {
            public readonly int Base, W, H;
            public readonly string Code;
            public Format(int b,int w,int h,string code){Base=b;W=w;H=h;Code=code;}
        }
        static readonly Format[] Forms = {
            new Format(0,1189,841,"A0"),new Format(1,841,594,"A1"),
            new Format(2,594,420,"A2"),new Format(3,420,297,"A3"),new Format(4,297,210,"A4"),
            new Format(3,630,297,"A4X3"),new Format(2,891,420,"A3X3"),
            new Format(1,1261,594,"A2X3"),new Format(0,1783,841,"A1X3"),
            new Format(3,525,297,null),new Format(3,735,297,null),
            new Format(3,840,297,null),new Format(3,841,297,"A4X4"),
            new Format(3,1051,297,"A4X5"),new Format(3,1261,297,"A4X6"),
            new Format(3,1471,297,"A4X7"),new Format(3,1682,297,"A4X8"),
            new Format(3,1892,297,"A4X9"),
            new Format(2,743,420,null),new Format(2,1040,420,null),
            new Format(2,1188,420,null),new Format(2,1189,420,"A3X4"),
            new Format(2,1486,420,"A3X5"),new Format(2,1783,420,"A3X6"),
            new Format(2,2080,420,"A3X7"),
            new Format(1,1051,594,null),new Format(1,1472,594,null),
            new Format(1,1682,594,"A2X4"),new Format(1,2102,594,"A2X5"),
            new Format(0,1486,841,null),new Format(0,2081,841,null),
            new Format(0,2378,841,"A1X4")
        };
        public static readonly int[] Width=Array.ConvertAll(Forms,p=>p.W), Height=Array.ConvertAll(Forms,p=>p.H);
        public static string PaperName(int index)
        {
            Format p=Forms[index];
            return index<5 ? p.Code : "A"+p.Base+"加长 "+p.W+"×"+p.H;
        }
        public static string[] PaperNames()
        {
            string[] names=new string[Forms.Length];
            for(int i=0;i<names.Length;i++)names[i]=PaperName(i);
            return names;
        }
        public bool IsExtended {get {return Paper>=5;}}
        public readonly bool NeedsReview;
        public string GuessNote {get; private set;}
        static readonly double[] Scales = {0.001,0.005,0.01,0.02,0.025,0.05,0.075,0.1,0.15,0.2,0.25,0.5,1,2,2.5,4,5,10,15,20,25,30,40,50,60,75,80,100,120,125,150,200,250,300,400,500,600,750,800,1000,1500,2000,2500,5000,10000};
        public bool Wide { get {return Box.W >= Box.H;} }
        public double Factor {get {return Math.Max(Math.Max(Box.W,Box.H)/Width[Paper],Math.Min(Box.W,Box.H)/Height[Paper]);}}
        const double MaxError=0.014, TieTolerance=0.0005;
        // Match explicit paper codes, including common block suffixes FRAMEA3H,
        // FRAMEA3V and FRAMEA2TK. An arbitrary name ending in "data1" is not A1.
        static readonly Regex HintCode = new Regex(
            @"(?:^|[^A-Z0-9]|(?=A[0-4](?:TK|[HVLP])(?:$|[^A-Z0-9])))A([0-4])(?!\d)(?:\s*[X×*]\s*(\d+))?",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static int Hint(string name)
        {
            if(String.IsNullOrEmpty(name))return -1;
            Match m=HintCode.Match(name);
            if(!m.Success)return -1;
            if(!m.Groups[2].Success)return m.Groups[1].Value[0]-'0';
            string code="A"+m.Groups[1].Value+"X"+m.Groups[2].Value;
            return Array.FindIndex(Forms,f=>f.Code==code);
        }
        // Chinese CAD block names can use 比 or a full-width ratio mark.
        // An underscore or hyphen on its own is much more likely to be a sheet number.
        static readonly Regex RatioHint = new Regex(
            @"(?:(?<![A-Z0-9.])1\s*[:：∶比/]|(?:比例|SCALE)[ _-]*1\s*[:：∶比/_-])\s*([0-9]{1,6}(?:\.[0-9]{1,6})?)(?![0-9.])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static double ReadRatio(string name)
        {
            if(String.IsNullOrEmpty(name))return 0;
            Match m=RatioHint.Match(name);
            double value;
            return m.Success && Double.TryParse(m.Groups[1].Value,NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out value) ? value : 0;
        }
        static bool MatchesCode(int hint,int paper)
        {
            return hint==paper || (hint>=0 && hint<5 && Forms[paper].Base==hint);
        }
        // A denominator supplied by the user is a physical constraint. For
        // example 84100 x 59400 at 1:200 is 420.5 x 297, too wide for A3.
        internal int FitAtScale(double preferred)
        {
            if(!(preferred>0 && Box.W>0 && Box.H>0) || Double.IsInfinity(preferred))return -1;
            double longEdge=Math.Max(Box.W,Box.H)/preferred,shortEdge=Math.Min(Box.W,Box.H)/preferred;
            double best=Double.PositiveInfinity,second=Double.PositiveInfinity;
            int result=-1;
            for(int i=0;i<Forms.Length;i++){
                double x=longEdge/Width[i],y=shortEdge/Height[i];
                if(x>1.000001 || y>1.000001)continue;
                double error=Math.Max(Math.Abs(x-1),Math.Abs(y-1));
                if(error<best){second=best;best=error;result=i;}
                else if(error<second)second=error;
            }
            return best<=MaxError && second-best>TieTolerance ? result : -1;
        }
        // Match in millimetres on paper, not by rounding the denominator.
        // Both dimensions must agree, regardless of page orientation.
        const double SnapMm=0.5;
        internal bool CloseToStandard(int paper,double n){
            return paper>=0&&paper<5&&n>0&&
                Math.Abs(Math.Max(Box.W,Box.H)/n-Width[paper])<=SnapMm+1e-7&&
                Math.Abs(Math.Min(Box.W,Box.H)/n-Height[paper])<=SnapMm+1e-7;
        }
        internal int NearStandardPaper(double n){
            if(Array.IndexOf(Scales,n)<0)return -1;
            for(int i=0;i<5;i++)if(CloseToStandard(i,n))return i;
            return -1;
        }
        public int PaperForScale(double preferred)
        {
            int index=FitAtScale(preferred);
            return index<0 ? Guess : index;
        }
        readonly int markedPaper;
        readonly double markedRatio;
        double MatchScale(int paper,out double denominator)
        {
            denominator=0;
            if(!(Box.W>0 && Box.H>0))return Double.PositiveInfinity;
            double x=Math.Max(Box.W,Box.H)/Width[paper],y=Math.Min(Box.W,Box.H)/Height[paper];
            if(paper==markedPaper && markedRatio>0){
                denominator=markedRatio;
                return Math.Max(Math.Abs(x/denominator-1),Math.Abs(y/denominator-1));
            }
            double best=Double.PositiveInfinity;
            foreach(double scale in Scales){
                double error=Math.Max(Math.Abs(x/scale-1),Math.Abs(y/scale-1));
                if(error<best){best=error;denominator=scale;}
            }
            return best;
        }
        public double AutoRatio
        {
            get {
                double nominal;
                if(MatchScale(Paper,out nominal)>MaxError)return 0;
                // Snap a slightly short edge up to nominal, never crop a longer one.
                return Math.Max(nominal,Factor);
            }
        }
        // Prefer familiar architectural scales only to break a true geometric
        // tie. A2 at 1:100 and A4 at 1:200 have exactly the same model extents.
        static int ScaleRank(double value)
        {
            if(value==1)return 0;
            if(value==100)return 1;
            if(value==50 || value==150 || value==200 || value==500)return 2;
            return 3;
        }
        sealed class Candidate
        {
            public int Index;
            public double Ratio,Error;
            public bool BetterThan(Candidate other)
            {
                return other==null || Error<other.Error ||
                    (Error==other.Error && ScaleRank(Ratio)<ScaleRank(other.Ratio));
            }
        }
        string Describe(Candidate candidate)
        {
            int index=candidate.Index;
            double needed=Math.Max(Math.Max(Box.W,Box.H)/Width[index],Math.Min(Box.W,Box.H)/Height[index]);
            string text=PaperName(index)+" 1:"+candidate.Ratio.ToString("0.######",CultureInfo.InvariantCulture);
            if(needed>candidate.Ratio*1.000001)
                text+="（完整容纳需 1:"+needed.ToString("0.######",CultureInfo.InvariantCulture)+"）";
            return text;
        }
        public Sheet(Frame f,string title)
        {
            Box=f;
            int block=Hint(f.Label),layer=Hint(f.Layer);
            double blockRatio=ReadRatio(f.Label),layerRatio=ReadRatio(f.Layer);
            int byBlock=FitAtScale(blockRatio),byLayer=FitAtScale(layerRatio);
            // Uniform block scale 1 is common even on full-sized model geometry.
            // Treat it as evidence only when both edges agree with a real page.
            int byDrawing=FitAtScale(f.DrawingScale);
            if(byDrawing<0)byDrawing=NearStandardPaper(f.DrawingScale);
            markedPaper=byDrawing>=0?byDrawing:byBlock>=0?byBlock:byLayer;
            markedRatio=byDrawing>=0?f.DrawingScale:byBlock>=0?blockRatio:layerRatio;
            var candidates=new List<Candidate>();
            Candidate best=null,blockMatch=null,layerMatch=null,scaled=null;
            for(int i=0;i<Forms.Length;i++){
                double scale;
                double error=MatchScale(i,out scale);
                if(error>MaxError)continue;
                var c=new Candidate{Index=i,Ratio=scale,Error=error};
                candidates.Add(c);
                if(c.BetterThan(best))best=c;
                if(MatchesCode(block,i) && c.BetterThan(blockMatch))blockMatch=c;
                if(MatchesCode(layer,i) && c.BetterThan(layerMatch))layerMatch=c;
                if(i==markedPaper)scaled=c;
            }
            Certain=best!=null;
            if(!Certain){
                Paper=Guess=block>=0?block:layer>=0?layer:3;
                NeedsReview=true;
                GuessNote="长宽与常用图幅和比例无法同时匹配，请手动核对。";
            }else{
                // A paper name may resolve a close match. It must not force a
                // clearly incompatible format copied from another drawing.
                Candidate pick=best;
                string reason="按图框长宽推算";
                if(blockMatch!=null && (blockMatch.Error<=best.Error+TieTolerance ||
                    (block==blockMatch.Index && CloseToStandard(block,blockMatch.Ratio)))){
                    pick=blockMatch;reason="按块名与长宽匹配";
                }else if(scaled!=null){
                    pick=scaled;
                    reason=byDrawing>=0?"按图框比例匹配":byBlock>=0?"按块名比例匹配":"按图层比例匹配";
                }
                else if(layerMatch!=null && layerMatch.Error<=best.Error+TieTolerance){
                    pick=layerMatch;reason="按图层与长宽匹配";
                }
                Paper=Guess=pick.Index;
                bool conflict=(block>=0 && !MatchesCode(block,Guess)) ||
                    (layer>=0 && !MatchesCode(layer,Guess)) ||
                    (byDrawing>=0 && byDrawing!=Guess) ||
                    (blockRatio>0 && byBlock!=Guess) || (layerRatio>0 && byLayer!=Guess) ||
                    (blockRatio>0 && markedRatio!=blockRatio) || (layerRatio>0 && markedRatio!=layerRatio);
                Candidate next=null;
                foreach(var c in candidates)
                    if(c!=pick && c.BetterThan(next))next=c;
                bool tied=next!=null && next.Error<=best.Error+TieTolerance &&
                    pick!=scaled && (block<0 || MatchesCode(block,next.Index)) &&
                    (layer<0 || MatchesCode(layer,next.Index));
                NeedsReview=conflict || tied;
                GuessNote=reason+" "+Describe(pick)+"。";
                if(next!=null)GuessNote+="\n另一候选为 "+Describe(next)+"。";
                if(conflict)GuessNote+="\n名称、比例和尺寸提示不一致，请核对。";
                else if(tied)GuessNote+="\n仅凭长宽无法可靠区分，请核对图签比例。";
            }
            PreferredPaper=Guess;
            PreferredNote=GuessNote;
            if(best!=null&&best.Ratio!=1&&blockMatch==null&&layerMatch==null&&scaled==null&&
                (Guess==1||Guess==4)){
                int target=Guess==1?3:2;
                Candidate common=candidates.Find(c=>c.Index==target);
                if(common!=null){
                    PreferredPaper=target;
                    PreferredNote="常用图幅优先，建议 "+Describe(common)+"。\n另一候选为 "+Describe(best)+"。";
                }
            }
            Title=String.IsNullOrEmpty(title) ? (f.Kind=="Block" ? f.Label :
                  f.Kind=="Manual" ? "手动窗口" : (f.Kind=="Line" ? "四条直线" : "矩形") + " · " + f.Layer) : title;
        }
        public static string Safe(string s)
        {
            foreach(char c in Path.GetInvalidFileNameChars())s=s.Replace(c,'-');
            s=s.Trim().TrimEnd('.');
            if(s.Length>48)s=s.Substring(0,48).TrimEnd(' ','.');
            return s.Length>0 ? s : "图纸";
        }
        public static bool IsRect(double[] x,double[] y)
        {
            if(x.Length!=4 && x.Length!=5)return false;
            double l=x[0],r=l,b=y[0],t=b;
            for(int i=1;i<4;i++){l=Math.Min(l,x[i]);r=Math.Max(r,x[i]);b=Math.Min(b,y[i]);t=Math.Max(t,y[i]);}
            double eps=Math.Max(1e-7,Math.Min(r-l,t-b)*1e-6);
            if(r-l<5*eps || t-b<5*eps)return false;
            if(x.Length==5 && (Math.Abs(x[4]-x[0])>eps || Math.Abs(y[4]-y[0])>eps))return false;
            int mask=0;
            for(int i=0;i<4;i++){
                int j=(i+1)%4;
                if(Math.Abs(x[i]-x[j])>eps && Math.Abs(y[i]-y[j])>eps)return false;
                if((Math.Abs(x[i]-l)>eps && Math.Abs(x[i]-r)>eps) ||
                   (Math.Abs(y[i]-b)>eps && Math.Abs(y[i]-t)>eps))return false;
                mask|=1<<((Math.Abs(x[i]-r)<eps?2:0)+(Math.Abs(y[i]-t)<eps?1:0));
            }
            return mask==15;
        }
        // Accept the CAD canonical spellings, and custom driver names that carry
        // their actual millimetre dimensions. A code alone is never a prefix match.
        static readonly Regex MediaSize=new Regex(
            @"(?<![\d.])(\d{3,4}(?:\.\d+)?)[\s_]*(?:MM)?[\s_]*[X×*][\s_]*(\d{3,4}(?:\.\d+)?)(?![\d.])");
        public static int MediaScore(string name,int paper)
        {
            if(String.IsNullOrEmpty(name)||paper<0||paper>=Forms.Length)return -1;
            string s=name.ToUpperInvariant().Replace('×','X');
            if(s.Contains("INCH") || (paper<5 && s.Contains("EXPAND")))return -1;
            string code=Forms[paper].Code;
            bool tagged=code!=null && s.Contains("ISO") &&
                Regex.IsMatch(s,@"(?:^|[^A-Z0-9])"+code+@"(?![A-Z0-9+])");
            Match size=MediaSize.Match(s);
            if(size.Success){
                double w,h;
                if(!Double.TryParse(size.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out w)||
                   !Double.TryParse(size.Groups[2].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out h)||
                   Math.Abs(Math.Max(w,h)-Width[paper])>0.6||Math.Abs(Math.Min(w,h)-Height[paper])>0.6)return -1;
                if(paper<5 && !tagged && s.Contains("ISO"))return -1;
            }else if(!tagged)return -1;
            return (s.Contains("FULL_BLEED") || s.Contains("FULL BLEED")?10:0)+(size.Success?2:0)+(tagged?1:0);
        }
    }
}