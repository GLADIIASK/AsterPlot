using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace AsterPlot
{
    // Only detached values leave a read transaction. Rectangles are in the
    // definition's coordinates, not WCS, screen pixels or paper millimetres.
    internal sealed class TitleSample
    {
        internal string Name;
        internal TitleRect Bounds;
        internal int Paper;
        internal Matrix3d ToLocal;
        internal ObjectId Space;
    }

    internal sealed class TitleFragments
    {
        private sealed class Part
        {
            internal string Text;
            internal double X,Y,Height;
        }
        private readonly List<Part> parts=new List<Part>();
        private static readonly Regex White=new Regex(@"\s+");
        private static readonly Regex TagSep=new Regex(@"[\s\-_.:：]+");
        private static readonly string[][] Tags={
            new[]{"图号","圖號","图纸编号","图纸号","图样代号","图纸编码","圖紙編號","DRAWINGNO","DRAWINGNUMBER","DWGNO","DWGNUMBER","SHEETNO","SHEETNUMBER","TH"},
            new[]{"版次","版本","版本号","版本號","修订号","修订","修訂","版本编号","REV","REVNO","REVISION","REVISIONNO","REVISIONNUMBER","VERSION","BC"},
            new[]{"图名","圖名","图纸名称","图纸名","图样名称","图纸标题","圖紙名稱","DRAWINGTITLE","DWGNAME","DWGTITLE","TITLE","SHEETTITLE","DRAWINGNAME","SHEETNAME","TM"},
            new[]{"日期","制图日期","出图日期","設計日期","设计日期","DATE","ISSUEDATE","DRAWINGDATE","DWGDATE","RQ"},
            new[]{"信息1","信息一","INFO1","XX1"},new[]{"信息2","信息二","INFO2","XX2"}};
        internal static int TagIndex(string tag){
            if(String.IsNullOrEmpty(tag))return -1;
            string key=TagSep.Replace(tag,"").ToUpperInvariant();
            for(int i=0;i<Tags.Length;i++)if(Array.IndexOf(Tags[i],key)>=0)return i;
            return -1;
        }
        internal static string Plain(string s){return White.Replace(s??""," ").Trim();}
        // Preserve paragraph breaks until the final join. A single MTEXT
        // can share a title cell with ordinary text on either of its lines.
        internal static string Content(string value,bool paragraphs){
            string raw=value??"";
            if(paragraphs)raw=raw.Replace(@"\P","\n");
            string[] lines=raw.Split(new[]{'\r','\n','\u2028','\u2029'},StringSplitOptions.RemoveEmptyEntries);
            var clean=new List<string>();
            foreach(string line in lines){
                string text=Plain(line);
                if(text.Length>0)clean.Add(text);
            }
            return String.Join("\n",clean.ToArray());
        }
        internal bool Overlap;
        internal void Add(string text,double x,double y,double height){
            Add(text,x,y,height,0);
        }
        internal void Add(string text,double x,double y,double height,double span){
            if(String.IsNullOrEmpty(text))return;
            double h=Math.Max(1e-9,height);
            var lines=text.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
            double pitch=lines.Length>1 && span>h ? (span-h)/(lines.Length-1) : h*1.2;
            if(pitch<h*.75)pitch=h*1.2;
            for(int i=0;i<lines.Length;i++){
                string s=Plain(lines[i]);
                if(s.Length!=0)parts.Add(new Part{Text=s,X=x,Y=y+((lines.Length-1)*.5-i)*pitch,Height=h});
            }
        }
        private static int Horizontal(Part a,Part b){
            int order=a.X.CompareTo(b.X);
            if(order==0)order=b.Y.CompareTo(a.Y);
            if(order==0)order=String.CompareOrdinal(a.Text,b.Text);
            return order==0?b.Height.CompareTo(a.Height):order;
        }
        private sealed class Row
        {
            internal Part Anchor;
            internal readonly List<Part> Items=new List<Part>();
        }
        private List<Row> Rows(){
            // Place full-size lettering first. Small suffixes, superscripts
            // and punctuation then join the nearest row, without splitting it
            // or bridging two different lines. All positions are frame-local.
            parts.Sort(delegate(Part a,Part b){
                int order=b.Height.CompareTo(a.Height);
                if(order==0)order=b.Y.CompareTo(a.Y);
                return order==0?Horizontal(a,b):order;
            });
            var rows=new List<Row>();
            foreach(var part in parts){
                double best=Double.PositiveInfinity;
                Row match=null;
                foreach(Row row in rows){
                    double d=Math.Abs(part.Y-row.Anchor.Y);
                    // Bound the reach of unusually tall letters.
                    double tolerance=Math.Min(row.Anchor.Height*.46,part.Height*1.25);
                    if(d<=tolerance && d<best){match=row;best=d;}
                }
                if(match==null){
                    match=new Row{Anchor=part};rows.Add(match);
                }
                match.Items.Add(part);
            }
            rows.Sort((a,b)=>b.Anchor.Y.CompareTo(a.Anchor.Y));
            return rows;
        }
        internal string Read(bool fromTag,out bool conflict){
            if(!fromTag)return ReadRows(" ",out conflict);
            // No rectangle was supplied. Repeated attribute tags with
            // different values cannot be assigned to a particular title cell.
            conflict=false;
            if(parts.Count==0)return "";
            foreach(Part p in parts)if(p.Text!=parts[0].Text){conflict=true;return "";}
            return parts[0].Text;
        }
        internal string ReadRows(string separator,out bool conflict){
            conflict=Overlap;
            var value=new StringBuilder();
            foreach(var row in Rows()){
                var line=row.Items;
                line.Sort(Horizontal);
                if(value.Length>0)value.Append(separator);
                for(int i=0;i<line.Count;i++){
                    Part p=line[i];
                    bool duplicate=false;
                    // Compare positions in both axes. A repeated character
                    // such as the two 1s in 11 is meaningful at a new position.
                    for(int j=i-1;j>=0;j--){
                        Part q=line[j];
                        double dx=p.X-q.X;
                        if(dx>p.Height*.1+1e-9)break;
                        double h=Math.Min(p.Height,q.Height);
                        double delta=Math.Max(dx,Math.Abs(p.Y-q.Y));
                        if(p.Text==q.Text && delta<=1e-9+h*1e-6){duplicate=true;break;}
                        if(p.Text!=q.Text && delta<=h*.1)conflict=true;
                    }
                    if(!duplicate)value.Append(p.Text);
                }
            }
            return value.ToString();
        }
    }

    internal sealed class TitleCad
    {
        private readonly Editor ed;
        private readonly Database db;
        private readonly Dictionary<ObjectId,bool> layers=new Dictionary<ObjectId,bool>();
        private readonly Dictionary<ObjectId,string> names=new Dictionary<ObjectId,string>();
        private int serial,skipped,rotated,tangentRead,unread;

        internal TitleCad(Document doc){
            db=doc.Database;ed=doc.Editor;
        }
        private static bool Valid(double v){return !Double.IsNaN(v)&&!Double.IsInfinity(v);}
        private static TitleRect Rect(Point3d a,Point3d b){
            if(!Valid(a.X)||!Valid(b.X)||!Valid(a.Y)||!Valid(b.Y)||
                Math.Abs(a.X-b.X)<1e-9||Math.Abs(a.Y-b.Y)<1e-9)
                throw new InvalidOperationException("图框或圈选区域没有有效宽高，请重新选择。");
            return new TitleRect(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        }
        private static bool Aligned(Matrix3d matrix){
            Vector3d x=Vector3d.XAxis.TransformBy(matrix),y=Vector3d.YAxis.TransformBy(matrix);
            if(x.Length<1e-12||y.Length<1e-12)return false;
            double ex=x.Length*1e-8,ey=y.Length*1e-8;
            return Math.Abs(x.Z)<=ex&&Math.Abs(y.Z)<=ey&&
                ((Math.Abs(x.Y)<=ex&&Math.Abs(y.X)<=ey)||(Math.Abs(x.X)<=ex&&Math.Abs(y.Y)<=ey));
        }
        private static Frame Project(int id,TitleRect rect,BlockReference br,string name){
            Matrix3d matrix=br.BlockTransform;
            TitleRect world=Rect(new Point3d(rect.X1,rect.Y1,0).TransformBy(matrix),
                                 new Point3d(rect.X2,rect.Y2,0).TransformBy(matrix));
            return new Frame{Id=id,Label=name,Layer=br.Layer,Kind="Block",Named=true,
                DrawingScale=ScaleHint.Resolve(0,br.ScaleFactors.X,br.ScaleFactors.Y),
                X1=world.X1,X2=world.X2,Y1=world.Y1,Y2=world.Y2};
        }
        private bool Visible(Transaction tr,Entity e){
            if(e==null||!e.Visible)return false;
            bool on;
            if(!layers.TryGetValue(e.LayerId,out on)){
                var layer=(LayerTableRecord)tr.GetObject(e.LayerId,OpenMode.ForRead);
                on=!layer.IsOff&&!layer.IsFrozen;
                layers.Add(e.LayerId,on);
            }
            return on;
        }
        private string Name(Transaction tr,BlockReference br){
            if(br==null||br is MInsertBlock||br is Table)return null;
            ObjectId id=br.IsDynamicBlock?br.DynamicBlockTableRecord:br.BlockTableRecord;
            string name;
            if(!names.TryGetValue(id,out name)){
                var block=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
                name=block.IsFromExternalReference?null:block.Name;
                names.Add(id,name);
            }
            return name;
        }
        internal TitleSample PickBlock(){
            var picked=ed.GetEntity("\n选择完整的图框块作为录入样本：");
            if(picked.Status!=PromptStatus.OK)return null;
            using(var tr=db.TransactionManager.StartTransaction()){
                var br=tr.GetObject(picked.ObjectId,OpenMode.ForRead) as BlockReference;
                string name=Name(tr,br);
                if(String.IsNullOrEmpty(name)||br.OwnerId!=db.CurrentSpaceId||!Visible(tr,br))
                    throw new InvalidOperationException("请点选当前空间可见的图框块，不能选线段、表格、阵列或外部参照。");
                Matrix3d matrix=br.BlockTransform;
                if(!Aligned(matrix))throw new InvalidOperationException("仅支持与世界坐标轴平行的图框，可按 90° 倍数旋转或镜像。");
                Matrix3d inverse=matrix.Inverse();
                Extents3d ext=br.GeometricExtents;
                TitleRect box=Rect(ext.MinPoint.TransformBy(inverse),ext.MaxPoint.TransformBy(inverse));
                var sample=new TitleSample{Name=name,Bounds=box,Space=db.CurrentSpaceId,ToLocal=inverse,
                    Paper=new Sheet(Project(0,box,br,name),null).PreferredPaper};
                tr.Commit();
                return sample;
            }
        }
        internal TitleRect PickZone(TitleSample sample,string caption){
            if(sample==null || sample.Space!=db.CurrentSpaceId)
                throw new InvalidOperationException("请在当前空间重新选择图框样本。");
            var a=ed.GetPoint("\n"+caption+"，指定第一个角点：");
            if(a.Status!=PromptStatus.OK)return null;
            var b=ed.GetCorner("\n指定对角点：",a.Value);
            if(b.Status!=PromptStatus.OK)return null;
            Matrix3d u=ed.CurrentUserCoordinateSystem;
            return Rect(a.Value.TransformBy(u).TransformBy(sample.ToLocal),
                        b.Value.TransformBy(u).TransformBy(sample.ToLocal));
        }

        private sealed class Note
        {
            internal Point3d Center;
            internal Vector3d Height,WidthSpan,HeightSpan;
            internal string Text;
            internal int Tag=-1;
            internal List<Note> Pieces;
            internal Note Map(Matrix3d matrix){
                var mapped=new Note{Center=Center.TransformBy(matrix),Height=Height.TransformBy(matrix),
                    WidthSpan=WidthSpan.TransformBy(matrix),HeightSpan=HeightSpan.TransformBy(matrix),Text=Text,Tag=Tag};
                if(Pieces!=null)mapped.Pieces=Pieces.ConvertAll(piece=>piece.Map(matrix));
                return mapped;
            }
            internal void Append(TitleFragments cell,bool byTag){
                if(byTag){
                    cell.Add(TitleFragments.Plain(Text),Center.X,Center.Y,Height.Length);
                    return;
                }
                string value=Text;
                if(Pieces!=null){
                    // Sort transient text only after undoing INSERT rotation
                    // and mirroring. The original TCH_TEXT locates the result.
                    var detached=new TitleFragments();
                    foreach(var piece in Pieces)piece.Append(detached,false);
                    bool overlap;
                    value=detached.ReadRows("\n",out overlap);
                    cell.Overlap|=overlap;
                }
                double span=Math.Abs(WidthSpan.Y)+Math.Abs(HeightSpan.Y);
                double h=Height.Length;
                if(h<1e-9){
                    int count=1;
                    foreach(char c in value)if(c=='\n')count++;
                    h=span/(1+1.2*(count-1));
                }
                cell.Add(value,Center.X,Center.Y,h,span);
            }
        }
        private sealed class Match
        {
            internal TitleProfile Profile;
            internal Matrix3d Inverse;
            internal Frame Box;
            internal double Left=Double.PositiveInfinity,Right=Double.NegativeInfinity;
            internal double Low=Double.PositiveInfinity,High=Double.NegativeInfinity,MaxRight;
            readonly TitleFragments[] cells=new TitleFragments[6];
            internal Match(TitleProfile profile,Frame box,BlockReference br){
                Inverse=br.BlockTransform.Inverse();
                Profile=profile;Box=box;
                for(int i=0;i<6;i++){
                    cells[i]=new TitleFragments();
                    TitleRect z=profile.Zones[i];
                    if(z==null)continue;
                    Frame w=Project(0,z,br,profile.Name);
                    Left=Math.Min(Left,w.X1);Right=Math.Max(Right,w.X2);
                    Low=Math.Min(Low,w.Y1);High=Math.Max(High,w.Y2);
                }
            }
            private static bool Contains(TitleRect z,Point3d p){
                return p.X>=z.X1&&p.X<=z.X2&&p.Y>=z.Y1&&p.Y<=z.Y2;
            }
            internal bool InZone(Point3d center){
                var p=center.TransformBy(Inverse);
                foreach(var z in Profile.Zones)if(z!=null&&Contains(z,p))return true;
                return false;
            }
            internal void Add(Note n,bool allowTags=true){
                for(int i=0;i<6;i++){
                    var z=Profile.Zones[i];
                    if(z==null?allowTags&&n.Tag==i:Contains(z,n.Center))n.Append(cells[i],z==null);
                }
            }
            internal Sheet SheetFor(string layout,ObjectId space,bool other){
                string[] values=new string[6];
                var warnings=new List<string>();
                for(int i=0;i<6;i++){
                    bool conflict;
                    values[i]=cells[i].Read(Profile.Zones[i]==null,out conflict);
                    if(conflict)warnings.Add(TitleNames.Labels[i]+" ("+(char)('A'+i)+")");
                }
                var data=new TitleData(Profile,values);
                if(warnings.Count>0)data.Warning="核对重叠或冲突字段 "+String.Join("、",warnings.ToArray());
                return new Sheet(Box,null){Stamp=data,SpaceHandle=space.Handle.Value,SpaceName=layout,OtherSpace=other};
            }
        }

        // Index the union of user-defined title cells for each INSERT. A
        // separate scan is necessary even for a selection containing only the
        // frames: title text often lives elsewhere in the same space.
        private static void Distribute(List<Match> index,Note text){
            if(text!=null)AtTitle(index,text.Center,text);
        }
        private static int Through(List<Match> index,double x){
            int lo=0,hi=index.Count;
            while(lo<hi){
                int mid=(lo+hi)/2;
                if(index[mid].Left<=x)lo=mid+1;else hi=mid;
            }
            return lo;
        }
        // A null note queries the index before decoding a custom object.
        private static bool AtTitle(List<Match> index,Point3d center,Note text){
            bool found=false;
            double x=center.X,y=center.Y;
            for(int i=Through(index,x)-1;i>=0 && index[i].MaxRight>=x;i--){
                Match m=index[i];
                if(x>m.Right||y<m.Low||y>m.High)continue;
                if(text==null){
                    if(m.InZone(center))return true;
                }else{
                    m.Add(text.Map(m.Inverse),false);
                    found=true;
                }
            }
            return found;
        }

        // The DWG class table identifies TDbText as TCH_TEXT. Only ask this
        // object for content. Never decompose a frame, a whole drawing, or an
        // arbitrary proxy. The world-space scan also skips unrelated labels.
        private static bool Tangent(string dxf){
            return String.Equals(dxf,"TCH_TEXT",StringComparison.OrdinalIgnoreCase);
        }
        private static void CheckCancel(System.Exception ex){
            var cad=ex.GetBaseException() as Autodesk.AutoCAD.Runtime.Exception;
            if(cad!=null&&cad.ErrorStatus==Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)throw cad;
        }
        private static string ObjectText(Entity source){
            // Optional automation interface provided by the object enabler.
            // No enabler reference or COM ownership is taken by the plug-in.
            object obj;
            try{obj=source.AcadObject;}
            catch(System.Exception ex){CheckCancel(ex);return "";}
            if(obj==null)return "";
            const System.Reflection.BindingFlags get=System.Reflection.BindingFlags.Public|
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.GetProperty|
                System.Reflection.BindingFlags.IgnoreCase;
            foreach(string key in new[]{"TextString","Text"}){
                try{
                    string s=TitleFragments.Content(obj.GetType().InvokeMember(key,get,null,obj,null) as string,true);
                    if(s.Length!=0)return s;
                }catch(System.Exception ex){CheckCancel(ex);}
            }
            return "";
        }
        private static List<Note> Fragments(Entity source){
            // Detach only plain values. Discard the temporary CAD entities
            // immediately, including partial results after an exception.
            using(var parts=new DBObjectCollection()){
                try{
                    source.Explode(parts);
                    var text=new List<Note>();
                    foreach(DBObject part in parts){
                        var label=part as DBText;
                        var multi=part as MText;
                        if(label==null&&multi==null)continue;
                        var entity=(Entity)part;
                        if(!entity.Visible)continue;
                        try{
                            var note=NativeText(entity,label,multi,label!=null?label.TextString:multi.Text,multi!=null);
                            if(note!=null)text.Add(note);
                        }catch(Autodesk.AutoCAD.Runtime.Exception ex){CheckCancel(ex);}
                    }
                    return text;
                }finally{
                    foreach(DBObject part in parts)if(part!=null)part.Dispose();
                }
            }
        }
        private static Note Bounds(Extents3d ext){
            var span=ext.MaxPoint-ext.MinPoint;
            return new Note{Center=ext.MinPoint+span*.5,WidthSpan=Vector3d.XAxis*span.X,HeightSpan=Vector3d.YAxis*span.Y};
        }
        private static Note NativeText(Entity entity,DBText dbText,MText multi,string raw,bool paragraphs){
            string value=TitleFragments.Content(raw,paragraphs);
            if(value.Length==0)return null;
            Note note;
            try{note=Bounds(entity.GeometricExtents);}
            catch(Autodesk.AutoCAD.Runtime.Exception ex){
                if(ex.ErrorStatus==Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)throw;
                note=new Note{Center=dbText!=null?(dbText.IsDefaultAlignment?dbText.Position:dbText.AlignmentPoint):multi.Location};
            }
            note.Height=Vector3d.YAxis*(dbText!=null?dbText.Height:multi.TextHeight);
            note.Text=value;
            return note;
        }
        private Note ReadTangent(Transaction tr,Entity entity,List<Match> index){
            if(!Visible(tr,entity))return null;
            var note=Bounds(entity.GeometricExtents);
            if(index!=null&&!AtTitle(index,note.Center,null))return null;
            note.Text=ObjectText(entity);
            if(note.Text.Length==0){
                try{note.Pieces=Fragments(entity);}
                catch(System.Exception ex){CheckCancel(ex);}
                if(note.Pieces==null||note.Pieces.Count==0){unread++;return null;}
            }
            tangentRead++;
            return note;
        }

        private Note ReadNote(Transaction tr,Entity entity){
            if(!Visible(tr,entity))return null;
            var attr=entity as AttributeReference;
            var def=entity as AttributeDefinition;
            if((attr!=null && attr.Invisible)||(def!=null&&(!def.Constant||def.Invisible)))return null;
            var dbText=entity as DBText;
            var multi=entity as MText;
            if(dbText==null&&multi==null)return null;
            string value;
            bool multiline=attr!=null&&attr.IsMTextAttribute;
            if(multiline){
                using(MText mt=attr.MTextAttribute)value=mt.Text;
            }else value=dbText!=null?dbText.TextString:multi.Text;
            var note=NativeText(entity,dbText,multi,value,multi!=null||multiline);
            if(note!=null)note.Tag=TitleFragments.TagIndex(attr!=null?attr.Tag:def!=null?def.Tag:null);
            return note;
        }
        private void Failed(Autodesk.AutoCAD.Runtime.Exception ex){
            if(ex.ErrorStatus==Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak)throw ex;
            skipped++;
        }
        private void Attributes(Transaction tr,BlockReference br,Action<Note> use){
            foreach(ObjectId id in br.AttributeCollection){
                if(id.IsNull||id.IsErased)continue;
                try{
                    var note=ReadNote(tr,tr.GetObject(id,OpenMode.ForRead) as AttributeReference);
                    if(note!=null)use(note);
                }
                catch(Autodesk.AutoCAD.Runtime.Exception ex){Failed(ex);}
            }
        }
        // Cache evaluated definitions by actual BTR, not effective dynamic
        // name. Never explode an INSERT or scan the contents of other frames.
        readonly Dictionary<ObjectId,List<Note>> definitions=new Dictionary<ObjectId,List<Note>>();
        private List<Note> Contents(Transaction tr,ObjectId id,int depth,Dictionary<string,TitleProfile> profiles){
            List<Note> result;
            if(definitions.TryGetValue(id,out result))return result;
            result=new List<Note>();
            if(depth>12){skipped++;return result;}
            definitions[id]=result;
            var record=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
            foreach(ObjectId key in record){
                if(key.IsNull||key.IsErased)continue;
                try{
                    string type=key.ObjectClass.DxfName;
                    if(type!="INSERT"&&type!="TEXT"&&type!="MTEXT"&&type!="ATTDEF"&&!Tangent(type))continue;
                    Entity entity=tr.GetObject(key,OpenMode.ForRead) as Entity;
                    var child=entity as BlockReference;
                    if(child==null){
                        var note=Tangent(type)?ReadTangent(tr,entity,null):ReadNote(tr,entity);
                        if(note!=null)result.Add(note);
                    }else{
                        string name=Name(tr,child);
                        if(name==null||profiles.ContainsKey(name)||!Visible(tr,child))continue;
                        Attributes(tr,child,result.Add);
                        var matrix=child.BlockTransform;
                        foreach(var part in Contents(tr,child.BlockTableRecord,depth+1,profiles))
                            result.Add(part.Map(matrix));
                    }
                }
                catch(Autodesk.AutoCAD.Runtime.Exception ex){Failed(ex);}
            }
            return result;
        }
        // A title strip may be a separate block beside the registered
        // frame. Check INSERT bounds before walking its definition. Attached
        // attributes are already in space coordinates and may be displaced
        // beyond those bounds. They must never supply TAG-only defaults.
        private void Neighbor(Transaction tr,ObjectId id,List<Match> index,Dictionary<string,TitleProfile> profiles){
            var br=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
            string name=Name(tr,br);
            if(name==null||profiles.ContainsKey(name)||!Visible(tr,br))return;
            Attributes(tr,br,n=>Distribute(index,n));
            var ext=br.GeometricExtents;
            var min=ext.MinPoint;var max=ext.MaxPoint;
            for(int i=Through(index,max.X)-1;i>=0&&index[i].MaxRight>=min.X;i--){
                var m=index[i];
                if(m.Right<min.X||m.High<min.Y||max.Y<m.Low)continue;
                var matrix=br.BlockTransform;
                foreach(var part in Contents(tr,br.BlockTableRecord,0,profiles))
                    Distribute(index,part.Map(matrix));
                return;
            }
        }
        private sealed class Space
        {
            internal string Name;
            internal int Order;
            internal ObjectId Id;
        }
        private void Scan(Space space,ObjectId[] selected,Dictionary<string,TitleProfile> profiles,List<Sheet> sheets){
            using(var tr=db.TransactionManager.StartTransaction()){
                var all=(BlockTableRecord)tr.GetObject(space.Id,OpenMode.ForRead);
                System.Collections.IEnumerable ids=selected==null?(System.Collections.IEnumerable)all:selected;
                var frames=new List<Match>();
                var index=new List<Match>();
                foreach(ObjectId id in ids){
                    if(id.IsNull||id.IsErased)continue;
                    try{
                        if(id.ObjectClass.DxfName!="INSERT")continue;
                        var br=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
                        string name=Name(tr,br);
                        TitleProfile profile;
                        if(name==null||!profiles.TryGetValue(name,out profile)||br.OwnerId!=space.Id||!Visible(tr,br))continue;
                        if(!Aligned(br.BlockTransform)){rotated++;continue;}
                        var m=new Match(profile,Project(++serial,profile.Print,br,name),br);
                        if(serial>1500)throw new InvalidOperationException("图框超过 1500 张，请缩小选择范围。");
                        Attributes(tr,br,delegate(Note n){m.Add(n.Map(m.Inverse));});
                        foreach(Note n in Contents(tr,br.BlockTableRecord,0,profiles))m.Add(n);
                        frames.Add(m);
                        if(m.Right>=m.Left)index.Add(m);
                    }
                    catch(Autodesk.AutoCAD.Runtime.Exception ex){Failed(ex);}
                }
                if(index.Count>0){
                    index.Sort((a,b)=>a.Left.CompareTo(b.Left));
                    double right=Double.NegativeInfinity;
                    foreach(Match m in index){right=Math.Max(right,m.Right);m.MaxRight=right;}
                    foreach(ObjectId id in all){
                        if(id.IsNull||id.IsErased)continue;
                        try{
                            string type=id.ObjectClass.DxfName;
                            if(type=="TEXT"||type=="MTEXT")
                                Distribute(index,ReadNote(tr,tr.GetObject(id,OpenMode.ForRead) as Entity));
                            else if(Tangent(type))
                                Distribute(index,ReadTangent(tr,tr.GetObject(id,OpenMode.ForRead) as Entity,index));
                            else if(type=="INSERT")Neighbor(tr,id,index,profiles);
                        }
                        catch(Autodesk.AutoCAD.Runtime.Exception ex){Failed(ex);}
                    }
                }
                foreach(Match frame in frames)sheets.Add(frame.SheetFor(space.Name,space.Id,space.Id!=db.CurrentSpaceId));
                tr.Commit();
            }
        }

        internal List<Sheet> Collect(List<TitleProfile> profiles){
            var byName=new Dictionary<string,TitleProfile>(StringComparer.OrdinalIgnoreCase);
            foreach(var profile in profiles)byName.Add(profile.Name,profile);
            if(byName.Count==0)throw new InvalidOperationException("请先在图框库录入图框块。");
            var options=new PromptSelectionOptions();
            options.MessageForAdding="\n选择已录入的图框，直接回车遍历模型与布局：";
            var selection=ed.GetSelection(options);
            ObjectId[] ids=null;
            if(selection.Status==PromptStatus.OK)ids=selection.Value.GetObjectIds();
            else if(selection.Status!=PromptStatus.None)return null;
            definitions.Clear();layers.Clear();names.Clear();serial=skipped=rotated=tangentRead=unread=0;
            var spaces=new List<Space>();
            using(var tr=db.TransactionManager.StartTransaction()){
                var layouts=(DBDictionary)tr.GetObject(db.LayoutDictionaryId,OpenMode.ForRead);
                foreach(DBDictionaryEntry entry in layouts){
                    var layout=(Layout)tr.GetObject(entry.Value,OpenMode.ForRead);
                    ObjectId id=layout.BlockTableRecordId;
                    if(id.IsNull||(ids!=null&&id!=db.CurrentSpaceId))continue;
                    spaces.Add(new Space{Id=id,Name=layout.LayoutName,Order=layout.ModelType?-1:layout.TabOrder});
                }
                tr.Commit();
            }
            spaces.Sort((a,b)=>a.Order.CompareTo(b.Order));
            var sheets=new List<Sheet>();
            foreach(var space in spaces)Scan(space,ids,byName,sheets);
            if(rotated>0)ed.WriteMessage("\n星绘 | 跳过 "+rotated+" 个与世界坐标轴不平行的图框，仅支持 90° 倍数旋转。");
            if(tangentRead+unread>0)ed.WriteMessage("\n星绘 | 天正文字读取 "+tangentRead+" 项，未读出 "+unread+" 项。"+
                (unread>0?"请在天正环境核对图签，空缺项可双击补填。":""));
            if(skipped>0)ed.WriteMessage("\n星绘 | 读取时跳过 "+skipped+" 项，请核对图框及标题栏内容。");
            ed.WriteMessage("\n星绘 | 在 "+spaces.Count+" 个空间匹配到 "+sheets.Count+" 张已录入图框。");
            return sheets;
        }
    }
}
