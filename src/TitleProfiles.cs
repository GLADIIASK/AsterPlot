using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace AsterPlot
{
    // Coordinates are local to the block definition. Neither a drawing path
    // nor a particular block reference or project title belongs in the library.
    internal sealed class TitleRect
    {
        public double X1,Y1,X2,Y2;
        public TitleRect(double x1,double y1,double x2,double y2){
            X1=Math.Min(x1,x2);X2=Math.Max(x1,x2);
            Y1=Math.Min(y1,y2);Y2=Math.Max(y1,y2);
        }
        public TitleRect Clone(){return (TitleRect)MemberwiseClone();}
        internal void Validate(){
            if(!(X2-X1>1e-10 && Y2-Y1>1e-10) || Double.IsInfinity(X2-X1) || Double.IsInfinity(Y2-Y1))
                throw new InvalidDataException("图框区域无效，请重新指定两个对角点。");
        }
    }
    internal sealed class TitleProfile
    {
        public string Name="",Pattern="A_C";
        public int Paper=3,Priority=2;
        public TitleRect[] Zones=new TitleRect[6];
        public TitleRect Print;
        public TitleProfile Clone(){
            var copy=(TitleProfile)MemberwiseClone();
            copy.Print=Print==null?null:Print.Clone();
            copy.Zones=Array.ConvertAll(Zones,r=>r==null?null:r.Clone());
            return copy;
        }
        public void Validate(){
            if(String.IsNullOrEmpty(Name)||Name.Trim().Length==0||Name.Length>255||Name.IndexOfAny(new[]{'\n','\t','\r'})>=0)
                throw new InvalidDataException("请先选择一个有效的图框块。");
            if(Paper<0||Paper>=Sheet.Width.Length||Priority<1||Priority>9)
                throw new InvalidDataException("图框纸张或排序优先级无效。");
            if(Print==null||Zones==null||Zones.Length!=6)throw new InvalidDataException("请检查图框的打印范围。");
            Print.Validate();
            foreach(var rect in Zones)if(rect!=null)rect.Validate();
            TitleNames.Validate(Pattern);
        }
    }

    internal static class TitleNames
    {
        internal static readonly string[] Labels={"图号","版次","图名","日期","信息1","信息2"};
        internal const string Tokens="ABCDEFT";
        public static string Render(string pattern,string[] values,int paper){
            string missing;
            return Render(pattern,values,paper,out missing);
        }
        internal static string Render(string pattern,string[] values,int paper,out string missing){
            var result=new StringBuilder();
            var absent=new List<string>();
            string rule=pattern??"";
            for(int i=0;i<rule.Length;i++){
                char c=rule[i];
                int pos=Tokens.IndexOf(c);
                if(pos<0){result.Append(c);continue;}
                if(i+1<rule.Length && c==rule[i+1]){result.Append(c);i++;continue;}
                if(pos==6){result.Append(Sheet.PaperName(paper));continue;}
                string value=(values!=null&&values.Length>pos?values[pos]:null)??"";
                value=value.Trim();
                if(value.Length==0 && !absent.Contains(Labels[pos]))absent.Add(Labels[pos]);
                result.Append(value);
            }
            missing=String.Join("、",absent.ToArray());
            return result.ToString().Trim();
        }
        internal static void Validate(string rule){
            if(String.IsNullOrEmpty(rule)||rule.Trim().Length==0||rule.Length>251||
                rule.IndexOfAny(Path.GetInvalidFileNameChars())>=0||rule.Trim().EndsWith("."))
                throw new InvalidDataException("请输入有效的文件命名规则，避免使用斜杠、冒号等文件名禁用字符。");
        }
        // Numeric chunks compare without conversion to an integer. This handles
        // arbitrary-length sheet numbers and leaves leading zeroes in filenames.
        internal static int Compare(string a,string b){
            a=a??"";b=b??"";
            if(a.Length==0 || b.Length==0)return b.Length.CompareTo(a.Length);
            int i=0,j=0;
            while(i<a.Length&&j<b.Length){
                if(Char.IsDigit(a[i]) && Char.IsDigit(b[j])){
                    int x=i,y=j;
                    while(i<a.Length&&Char.IsDigit(a[i]))i++;
                    while(j<b.Length&&Char.IsDigit(b[j]))j++;
                    while(x<i-1&&a[x]=='0')x++;
                    while(y<j-1&&b[y]=='0')y++;
                    int n=(i-x).CompareTo(j-y);if(n!=0)return n;
                    n=String.CompareOrdinal(a,x,b,y,i-x);if(n!=0)return n;
                }else{
                    int r=Char.ToUpperInvariant(a[i++]).CompareTo(Char.ToUpperInvariant(b[j++]));
                    if(r!=0)return r;
                }
            }
            return (a.Length-i).CompareTo(b.Length-j);
        }
    }

    internal sealed class TitleData
    {
        public readonly TitleProfile Profile;
        public readonly string[] Values;
        public string Warning="",Missing="";
        public TitleData(TitleProfile profile,string[] values){
            if(profile==null || values==null || values.Length!=6)throw new ArgumentException("图签字段不完整。");
            Profile=profile;
            Values=Array.ConvertAll(values,s=>(s??"").Trim());
        }
        public string FileName(string rule,int paper){
            return TitleNames.Render(String.IsNullOrEmpty(rule)?Profile.Pattern:rule,Values,paper,out Missing);
        }
    }

    internal static class TitleStore
    {
        const int Limit=1024,MaxBytes=8*1024*1024;
        internal static string UserFile(){
            string dir=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(String.IsNullOrEmpty(dir)||!Path.IsPathRooted(dir))throw new IOException("无法定位当前用户的图框库目录。");
            return Path.Combine(Path.Combine(dir,"AsterPlot"),"title-frames.xml");
        }
        static void Check(List<TitleProfile> profiles){
            if(profiles.Count>Limit)throw new InvalidDataException("单个图框库不能超过 1024 种图框。");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in profiles){
                p.Validate();
                if(!names.Add(p.Name))throw new InvalidDataException("图框块名重复，请核对 "+p.Name);
            }
        }
        internal static List<TitleProfile> Load(string path){
            var list=new List<TitleProfile>();
            bool local=path==null;
            path=Path.GetFullPath(path??UserFile());
            try{
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(input.Length>MaxBytes)throw new InvalidDataException("图框库超过 8 MB，请检查文件。");
                    var settings=new XmlReaderSettings {XmlResolver=null,IgnoreComments=true,IgnoreWhitespace=true};
#if CAD2010
                    settings.ProhibitDtd=true;
#else
                    settings.DtdProcessing=DtdProcessing.Prohibit;
#endif
                    using(var r=XmlReader.Create(input,settings)){
                        r.MoveToContent();
                        if(!r.IsStartElement("AsterPlotFrames")||r.GetAttribute("version")!="1")
                            throw new InvalidDataException("请选择由星绘导出的图框库 XML。");
                        bool empty=r.IsEmptyElement;
                        r.ReadStartElement();
                        if(!empty){
                            while(r.IsStartElement("Frame")){
                                if(list.Count>=Limit||r.IsEmptyElement)throw new InvalidDataException("图框库数量或记录无效。");
                                var p=new TitleProfile{Name=r.GetAttribute("block"),Pattern=r.GetAttribute("pattern"),
                                    Paper=XmlConvert.ToInt32(r.GetAttribute("paper")),Priority=XmlConvert.ToInt32(r.GetAttribute("priority"))};
                                r.ReadStartElement();
                                while(r.IsStartElement("Rect")){
                                    string key=r.GetAttribute("key")??"";
                                    var area=new TitleRect(XmlConvert.ToDouble(r.GetAttribute("x1")),XmlConvert.ToDouble(r.GetAttribute("y1")),
                                        XmlConvert.ToDouble(r.GetAttribute("x2")),XmlConvert.ToDouble(r.GetAttribute("y2")));
                                    int field=key.Length==1?"ABCDEF".IndexOf(key[0]):-1;
                                    if(key=="print"&&p.Print==null)p.Print=area;
                                    else if(field>=0&&p.Zones[field]==null)p.Zones[field]=area;
                                    else throw new InvalidDataException("图框库区域重复或名称无效。");
                                    bool selfClosing=r.IsEmptyElement;
                                    r.ReadStartElement();
                                    if(!selfClosing)r.ReadEndElement();
                                }
                                r.ReadEndElement();
                                list.Add(p);
                            }
                            r.ReadEndElement();
                        }
                        if(r.MoveToContent()!=XmlNodeType.None)throw new InvalidDataException("图框库文件末尾存在未知内容。");
                    }
                }
            }catch(FileNotFoundException){if(!local)throw;}
             catch(DirectoryNotFoundException){if(!local)throw;}
            Check(list);return list;
        }
        internal static void Save(List<TitleProfile> profiles,string path){
            Check(profiles);
            path=Path.GetFullPath(path??UserFile());
            if(!String.Equals(Path.GetExtension(path),".xml",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("图框库文件请使用 .xml 扩展名。");
            string folder=Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            string tmp=Path.Combine(folder,".asterplot-"+Guid.NewGuid().ToString("N")+".tmp");
            bool owned=false;
            try{
                using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    owned=true;
                    using(var w=XmlWriter.Create(file,new XmlWriterSettings{Indent=true,Encoding=new UTF8Encoding(false)})){
                        w.WriteStartElement("AsterPlotFrames");w.WriteAttributeString("version","1");
                        foreach(var p in profiles){
                            w.WriteStartElement("Frame");
                            w.WriteAttributeString("block",p.Name);w.WriteAttributeString("pattern",p.Pattern);
                            w.WriteAttributeString("paper",XmlConvert.ToString(p.Paper));
                            w.WriteAttributeString("priority",XmlConvert.ToString(p.Priority));
                            for(int k=-1;k<6;k++){
                                var a=k==-1?p.Print:p.Zones[k];
                                if(a==null)continue;
                                w.WriteStartElement("Rect");
                                w.WriteAttributeString("key",k==-1?"print":"ABCDEF"[k].ToString());
                                w.WriteAttributeString("x1",XmlConvert.ToString(a.X1));w.WriteAttributeString("y1",XmlConvert.ToString(a.Y1));
                                w.WriteAttributeString("x2",XmlConvert.ToString(a.X2));w.WriteAttributeString("y2",XmlConvert.ToString(a.Y2));
                                w.WriteEndElement();
                            }
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }
                }
                Load(tmp);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                owned=false;
            }finally{if(owned&&File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
