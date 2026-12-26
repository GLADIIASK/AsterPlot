using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.ApplicationServices;
using AApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace AsterPlot
{
    internal class ReadFrames
    {
        readonly Document doc;
        readonly Editor ed;
        readonly Database db;
        readonly List<Frame> boxes=new List<Frame>();
        readonly List<Edge> lines=new List<Edge>();
        readonly Dictionary<int,ObjectId> blocks=new Dictionary<int,ObjectId>();
        readonly Dictionary<ObjectId,bool> visible=new Dictionary<ObjectId,bool>();
        readonly Dictionary<ObjectId,string> names=new Dictionary<ObjectId,string>();
        int serial,skipped;
        ObjectId scanSpace;
        internal ReadFrames(Document d){doc=d;db=d.Database;ed=d.Editor;}
        static Frame Box(int id,Point3d a,Point3d b,string layer,string kind,string name){
            return new Frame{Id=id,X1=Math.Min(a.X,b.X),Y1=Math.Min(a.Y,b.Y),X2=Math.Max(a.X,b.X),Y2=Math.Max(a.Y,b.Y),
                Layer=layer,Kind=kind,Label=name,Named=Frames.IsFrameName(layer)||Frames.IsFrameName(name)};
        }
        string Name(Transaction tr,BlockReference br){
            ObjectId key=br.IsDynamicBlock?br.DynamicBlockTableRecord:br.BlockTableRecord;
            string s;if(!names.TryGetValue(key,out s)){s=((BlockTableRecord)tr.GetObject(key,OpenMode.ForRead)).Name;names[key]=s;}
            return s;
        }
        static string Title(BlockReference br,Transaction tr,Frame frame){
            var factors=br.ScaleFactors;
            double attrRatio=0;bool conflict=false;
            string title="",num="";
            foreach(ObjectId id in br.AttributeCollection){
                AttributeReference a=tr.GetObject(id,OpenMode.ForRead) as AttributeReference;
                if(a==null||BatchRules.IsBlank(a.TextString))continue;
                string key=Regex.Replace(a.Tag,@"[\s\-_\.]","").ToUpperInvariant();
                double value=ScaleHint.Attribute(key,a.TextString);
                if(value>0){
                    if(attrRatio>0&&Math.Abs(attrRatio-value)>1e-6)conflict=true;
                    attrRatio=value;
                }
                if(Regex.IsMatch(key,@"^(图名|图纸名称|图纸名|图样名称|图纸标题|圖名|DRAWINGTITLE|DWGNAME|TITLE|SHEETTITLE|DRAWINGNAME|SHEETNAME|TM)$"))title=a.TextString.Trim();
                if(Regex.IsMatch(key,@"^(图号|图纸编号|图纸号|圖號|图样代号|DRAWINGNO|SHEETNO|DWGNO|SHEETNUMBER|DRAWINGNUMBER|TH)$"))num=a.TextString.Trim();
            }
            frame.DrawingScale=ScaleHint.Resolve(conflict?0:attrRatio,factors.X,factors.Y);
            return (num+" "+title).Trim();
        }
        bool Visible(Transaction tr,Entity e){
            if(!e.Visible)return false;
            bool v;if(!visible.TryGetValue(e.LayerId,out v)){
                var l=(LayerTableRecord)tr.GetObject(e.LayerId,OpenMode.ForRead);
                v=!l.IsOff&&!l.IsFrozen;visible[e.LayerId]=v;
            }
            return v;
        }
        static bool Rectangle(Entity e,Transaction tr){
            Polyline p=e as Polyline;
            Polyline2d old=e as Polyline2d;
            if(p!=null){
                int n=p.NumberOfVertices;if((n!=4||!p.Closed)&&n!=5)return false;
                double[] x=new double[n],y=new double[n];
                for(int i=0;i<n;i++){
                    if(Math.Abs(p.GetBulgeAt(i))>1e-9)return false;
                    Point3d a=p.GetPoint3dAt(i);x[i]=a.X;y[i]=a.Y;
                }
                return Sheet.IsRect(x,y);
            }
            if(old!=null&&old.PolyType==Poly2dType.SimplePoly){
                var x=new List<double>();var y=new List<double>();
                foreach(ObjectId key in old){
                    var v=(Vertex2d)tr.GetObject(key,OpenMode.ForRead);
                    if(Math.Abs(v.Bulge)>1e-9||x.Count==5)return false;
                    Point3d a=old.VertexPosition(v);x.Add(a.X);y.Add(a.Y);
                }
                return (old.Closed||x.Count==5)&&Sheet.IsRect(x.ToArray(),y.ToArray());
            }
            return false;
        }
        void Read(ObjectId id,Transaction tr,string sampleType,string sampleName){
            if(id.IsNull||id.IsErased)return;
            string type=id.ObjectClass.DxfName;
            if(type!="INSERT"&&type!="LWPOLYLINE"&&type!="POLYLINE"&&type!="LINE")return;
            Entity e=tr.GetObject(id,OpenMode.ForRead) as Entity;
            if(e==null||e.OwnerId!=scanSpace||!Visible(tr,e))return;
            BlockReference br=e as BlockReference;
            if(e is MInsertBlock||e is Table)return;
            string layer=e.Layer;
            if(sampleType=="B"&&(br==null||!String.Equals(Name(tr,br),sampleName,StringComparison.OrdinalIgnoreCase)))return;
            if(sampleType=="R"&&(br!=null||!String.Equals(layer,sampleName,StringComparison.OrdinalIgnoreCase)))return;
            serial++;
            if(br!=null){
                string name=Name(tr,br);
                Extents3d ext=br.GeometricExtents;
                boxes.Add(Box(serial,ext.MinPoint,ext.MaxPoint,layer,"Block",name));blocks[serial]=id;return;
            }
            Line line=e as Line;
            if(line!=null){
                Point3d a=line.StartPoint,b=line.EndPoint;
                if(Math.Abs(a.X-b.X)>0.01&&Math.Abs(a.Y-b.Y)>0.01)return;
                lines.Add(new Edge{Id=serial,X1=a.X,Y1=a.Y,X2=b.X,Y2=b.Y,Layer=layer,Named=Frames.IsFrameName(layer)});return;
            }
            if(Rectangle(e,tr)){
                Extents3d ext=e.GeometricExtents;
                boxes.Add(Box(serial,ext.MinPoint,ext.MaxPoint,layer,"Rect",""));
            }
        }
        List<Sheet> Windows(){
            var result=new List<Sheet>();var u=ed.CurrentUserCoordinateSystem;
            while(true){
                var opt=new PromptPointOptions("\n指定第 "+(result.Count+1)+" 张的第一个角点，回车结束："){AllowNone=true};
                var a=ed.GetPoint(opt);if(a.Status==PromptStatus.None)break;
                if(a.Status!=PromptStatus.OK)return null;
                var b=ed.GetCorner("\n指定对角点：",a.Value);if(b.Status!=PromptStatus.OK)return null;
                Frame f=Box(++serial,a.Value.TransformBy(u),b.Value.TransformBy(u),"窗口","Manual","");
                if(f.W>1e-6&&f.H>1e-6)result.Add(new Sheet(f,"图纸 "+(result.Count+1).ToString("00")));
            }
            return result;
        }
        public List<Sheet> Collect(string mode){
            if(mode=="W")return Windows();
            string sampleName=null,sampleType=null;
            ObjectId[] ids=null;
            if(mode=="T"){
                var sel=ed.GetEntity("\n点一个图框块，或点图框矩形以匹配同层矩形：");
                if(sel.Status!=PromptStatus.OK)return null;
                using(Transaction tr=db.TransactionManager.StartTransaction()){
                    Entity e=(Entity)tr.GetObject(sel.ObjectId,OpenMode.ForRead);
                    var br=e as BlockReference;
                    if(br!=null){sampleType="B";sampleName=Name(tr,br);}
                    else if(Rectangle(e,tr)||e is Line){sampleType="R";sampleName=e.Layer;}
                    else throw new InvalidOperationException("请点图框块或图框矩形。也可以使用 XDYW 逐张框出范围。");
                    tr.Commit();
                }
            }
            else if(mode!="TEST"){
                var opt=new PromptSelectionOptions();
                opt.MessageForAdding=mode=="S"?"\n只选需要的图框对象，回车确认：":"\n选择打印范围，直接回车遍历模型与布局：";
                var sel=ed.GetSelection(opt);
                if(sel.Status==PromptStatus.OK)ids=sel.Value.GetObjectIds();
                else if(sel.Status!=PromptStatus.None||mode=="S")return null;
            }
            if(mode!="A"||ids!=null)return Scan(db.CurrentSpaceId,mode,ids,sampleType,sampleName);
            // Each layout owns a separate coordinate system. Never deduplicate frames
            // from different spaces. No tab switch or DB write during discovery.
            var spaces=new List<Space>();
            using(Transaction tr=db.TransactionManager.StartTransaction()){
                var dict=(DBDictionary)tr.GetObject(db.LayoutDictionaryId,OpenMode.ForRead);
                foreach(DBDictionaryEntry entry in dict){
                    var lay=(Layout)tr.GetObject(entry.Value,OpenMode.ForRead);
                    if(!lay.BlockTableRecordId.IsNull)spaces.Add(new Space{Id=lay.BlockTableRecordId,Name=lay.LayoutName,Order=lay.ModelType?-1:lay.TabOrder});
                }
                tr.Commit();
            }
            spaces.Sort(delegate(Space a,Space b){
                int byTab=a.Order.CompareTo(b.Order);
                return byTab!=0?byTab:String.CompareOrdinal(a.Name,b.Name);
            });
            var result=new List<Sheet>();
            foreach(Space sp in spaces){
                var part=new ReadFrames(doc).Scan(sp.Id,mode,null,null,null);
                foreach(Sheet s in part){s.SpaceName=sp.Name;s.SpaceHandle=sp.Id.Handle.Value;s.OtherSpace=sp.Id!=db.CurrentSpaceId;}
                result.AddRange(part);
                if(result.Count>1500)break;
            }
            return result;
        }
        sealed class Space{internal ObjectId Id;internal string Name;internal int Order;}
        List<Sheet> Scan(ObjectId space,string mode,ObjectId[] ids,string sampleType,string sampleName){
            scanSpace=space;
            using(Transaction tr=db.TransactionManager.StartTransaction()){
                var all=(BlockTableRecord)tr.GetObject(space,OpenMode.ForRead);
                System.Collections.IEnumerable seq=ids!=null?(System.Collections.IEnumerable)ids:all;
                foreach(ObjectId id in seq){
                    try{Read(id,tr,sampleType,sampleName);}
                    catch(Autodesk.AutoCAD.Runtime.Exception){skipped++;}
                }
                var hits=Frames.Detect(boxes,lines,mode!="S"&&mode!="T");
                var sheets=new List<Sheet>();
                bool autoModel=mode=="A"&&space==SymbolUtilityServices.GetBlockModelSpaceId(db);
                double unit=autoModel?ScaleHint.MmPerUnit((int)db.Insunits):1;
                foreach(Frame f in hits){
                    string title=null;
                    if(blocks.ContainsKey(f.Id)){
                        try{title=Title((BlockReference)tr.GetObject(blocks[f.Id],OpenMode.ForRead),tr,f);}
                        catch(Autodesk.AutoCAD.Runtime.Exception){skipped++;}
                    }
                    sheets.Add(new Sheet(f,title){InModelAuto=autoModel,ModelMmPerUnit=unit});
                }
                tr.Commit();
                ed.WriteMessage("\n星绘 | 候选矩形与块 "+boxes.Count+"，水平/垂直线 "+lines.Count+"，识别 "+hits.Count+" 张，读取异常 "+skipped+" 项。");
                return sheets;
            }
        }
    }
}
