// Run only in the isolated verification target with /define:TITLECAD_OFFLINE.
// No AutoCAD process, real DWG or PDF is touched. Affine transforms are 2D.
#if TITLECAD_OFFLINE
using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
namespace Autodesk.AutoCAD.Geometry {
    public struct Matrix3d {
        public double A,B,C,D,X,Y;
        public Matrix3d(double a,double b,double c,double d,double x,double y){A=a;B=b;C=c;D=d;X=x;Y=y;}
        public Matrix3d Inverse(){
            double k=A*D-B*C;
            return new Matrix3d(D/k,-B/k,-C/k,A/k,(B*Y-D*X)/k,(C*X-A*Y)/k);
        }
    }
    public struct Vector3d {
        public double X,Y,Z;
        public static Vector3d XAxis=new Vector3d{X=1},YAxis=new Vector3d{Y=1};
        public double Length {get{return Math.Sqrt(X*X+Y*Y+Z*Z);}}
        public Vector3d TransformBy(Matrix3d m){return new Vector3d{X=m.A*X+m.B*Y,Y=m.C*X+m.D*Y};}
        public static Vector3d operator *(Vector3d v,double f){return new Vector3d{X=v.X*f,Y=v.Y*f};}
    }
    public struct Point3d {
        public double X,Y,Z;
        public Point3d(double x,double y,double z){X=x;Y=y;Z=z;}
        public Point3d TransformBy(Matrix3d m){return new Point3d(m.A*X+m.B*Y+m.X,m.C*X+m.D*Y+m.Y,Z);}
        public static Vector3d operator -(Point3d a,Point3d b){return new Vector3d{X=a.X-b.X,Y=a.Y-b.Y};}
        public static Point3d operator +(Point3d a,Vector3d b){return new Point3d(a.X+b.X,a.Y+b.Y,0);}
    }
}
namespace Autodesk.AutoCAD.Runtime {
    public enum ErrorStatus {UserBreak,NotApplicable}
    public class Exception:System.Exception {
        public ErrorStatus ErrorStatus;
        public Exception(){}
        public Exception(ErrorStatus status){ErrorStatus=status;}
    }
}
namespace Autodesk.AutoCAD.DatabaseServices {
    public class ObjectId {
        public static readonly ObjectId Null=new ObjectId(null){IsNull=true};
        public object Object;
        public bool IsNull,IsErased;
        public ObjectId ObjectClass {get{return this;}}
        public ObjectId Handle {get{return this;}}
        public string DxfName;
        static long next;
        public long Value=++next;
        public ObjectId(object o,string type=""){
            Object=o;DxfName=type;
            if(o is DBObject)((DBObject)o).ObjectId=this;
        }
    }
    public class Extents3d {
        public Point3d MinPoint,MaxPoint;
        public Extents3d(double x,double y){MinPoint=MaxPoint=new Point3d(x,y,0);}
        public Extents3d(Point3d min,Point3d max){MinPoint=min;MaxPoint=max;}
    }
    public class LayerTableRecord {public bool IsOff,IsFrozen;}
    public class DBObject:IDisposable {
        public ObjectId ObjectId=Autodesk.AutoCAD.DatabaseServices.ObjectId.Null;
        public object ComValue;
        public bool NoCom;
        public int Disposals,ComReads;
        public object AcadObject {
            get{
                ComReads++;
                if(NoCom)throw new System.Runtime.InteropServices.COMException("COM unavailable");
                return ComValue;
            }
        }
        public ObjectId GetRXClass(){return ObjectId.ObjectClass;}
        public void Dispose(){Disposals++;}
    }
    public class DBObjectCollection:List<DBObject>,IDisposable {
        // The collection does not dispose the detached native objects.
        public void Dispose(){}
    }
    public class Entity:DBObject {
        public bool Visible=true;
        public ObjectId LayerId=new ObjectId(new LayerTableRecord()), OwnerId;
        public string Layer="0";
        public Extents3d GeometricExtents=new Extents3d(0,0);
        public virtual void Explode(DBObjectCollection result){
            throw new Autodesk.AutoCAD.Runtime.Exception(Autodesk.AutoCAD.Runtime.ErrorStatus.NotApplicable);
        }
    }
    public class ComString {
        readonly string value;
        public ComString(string s){value=s;}
        public string TextString {get{return value;}}
    }
    public class ComText {
        readonly string value;
        public ComText(string s){value=s;}
        public string Text {get{return value;}}
    }
    public class TianZhengText:Entity {
        public int Explosions;
        public string Value;
        public string[] Overprint;
        public bool Multiline,Fail,Split;
        public readonly List<DBObject> Detached=new List<DBObject>();
        void Add(DBObjectCollection output,DBObject item){
            Detached.Add(item);output.Add(item);
        }
        public override void Explode(DBObjectCollection output){
            Explosions++;
            Add(output,new Entity{GeometricExtents=GeometricExtents});
            if(Fail)throw new Autodesk.AutoCAD.Runtime.Exception(Autodesk.AutoCAD.Runtime.ErrorStatus.NotApplicable);
            if(Value==null)return;
            var point=GeometricExtents.MinPoint;
            if(Overprint!=null){
                foreach(string piece in Overprint)
                    Add(output,new DBText{TextString=piece,Position=point,GeometricExtents=GeometricExtents});
            }else if(Split){
                // Reverse order, with a different coordinate origin. Parts
                // establish reading order, the original entity locates the cell.
                Add(output,new MText{Text=Value.Substring(2),Location=new Point3d(10,0,0),GeometricExtents=new Extents3d(10,0)});
                Add(output,new DBText{TextString=Value.Substring(0,2),GeometricExtents=new Extents3d(0,0)});
            }else if(Multiline)Add(output,new MText{Text=Value,Location=point,GeometricExtents=GeometricExtents});
            else Add(output,new DBText{TextString=Value,Position=point,GeometricExtents=GeometricExtents});
            Add(output,new Entity{GeometricExtents=GeometricExtents});
        }
    }
    public class DBText:Entity {
        public string TextString;
        public Point3d Position,AlignmentPoint;
        public bool IsDefaultAlignment;
        public double Height=2;
    }
    public class MText:Entity {
        public string Text;
        public Point3d Location;
        public double TextHeight=2;
    }
    public class AttributeDefinition:DBText {public string Tag;public bool Constant,Invisible;}
    public class AttributeReference:DBText {public bool IsMTextAttribute,Invisible; public MText MTextAttribute; public string Tag;}
    public class BlockReference:Entity {
        public bool IsDynamicBlock;
        public ObjectId BlockTableRecord,DynamicBlockTableRecord;
        public Matrix3d BlockTransform=new Matrix3d(1,0,0,1,0,0);
        public Vector3d ScaleFactors=new Vector3d{X=1,Y=1};
        public List<ObjectId> AttributeCollection=new List<ObjectId>();
    }
    public class MInsertBlock:BlockReference {}
    public class Table:BlockReference {}
    public class BlockTableRecord:List<ObjectId> {public string Name;public bool IsFromExternalReference;}
    public class DBDictionaryEntry {public ObjectId Value;}
    public class DBDictionary:List<DBDictionaryEntry> {}
    public class Layout {public string LayoutName;public bool ModelType;public int TabOrder; public ObjectId BlockTableRecordId;}
    public class Database {
        public ObjectId CurrentSpaceId,LayoutDictionaryId;
        public Transaction TransactionManager=new Transaction();
    }
    public enum OpenMode {ForRead,ForWrite}
    public class Transaction:IDisposable {
        public static int Open,Writes;
        public Transaction StartTransaction(){Open++; return new Transaction();}
        public void Dispose(){Open--;}
        public void Commit(){}
        public object GetObject(ObjectId id,OpenMode flag){
            if(flag!=OpenMode.ForRead)Writes++;
            return id.Object;
        }
    }
}
namespace Autodesk.AutoCAD.EditorInput {
    public enum PromptStatus {OK,None,Cancel}
    public class PromptSelectionOptions {public string MessageForAdding;}
    public class PointResult { public PromptStatus Status;public Point3d Value; public ObjectId ObjectId;}
    public class Editor {
        public PointResult First=new PointResult(),Second=new PointResult();
        public PointResult GetEntity(string s){return First;}
        public PointResult GetPoint(string s){return First;}
        public PointResult GetCorner(string s,Point3d a){return Second;}
        public Matrix3d CurrentUserCoordinateSystem;
        public PromptStatus Status;
        public Editor GetSelection(PromptSelectionOptions o){return this;}
        public Editor Value {get{return this;}}
        public ObjectId[] Selection;
        public ObjectId[] GetObjectIds(){return Selection;}
        public string Messages="";
        public void WriteMessage(string s){Messages+=s;}
    }
}
namespace Autodesk.AutoCAD.ApplicationServices {
    public class Document {public Editor Editor=new Editor();public Database Database=new Database();}
}
#endif
