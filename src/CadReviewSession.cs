using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using AApp=Autodesk.AutoCAD.ApplicationServices.Application;
using CadException=Autodesk.AutoCAD.Runtime.Exception;

namespace AsterPlot
{
    // A single non-modal list owns a single document's transient graphics.
    // No lock or transaction is held while the user navigates. Preview,
    // point acquisition and plotting re-enter the native command context.
    internal sealed class CadReviewSession : IDisposable
    {
        internal const string ActionName="XDY021ACTION";
        static CadReviewSession current;
        readonly Document doc;
        readonly Database db;
        readonly ObjectId space;
        readonly string drawing;
        readonly Review dialog;
        readonly CadOverlay overlay;
#if CAD2010
        // R18.0 notifies through LayoutManager after the space changes.
        readonly LayoutManager layouts=LayoutManager.Current;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SetFocus(IntPtr handle);
#endif
        readonly Timer timeout=new Timer{Interval=15000};
        DialogResult pending;
        OutputApproval pendingOutput;
        string pendingId;
        bool disposed, running, stale;
        int requestedRow=-1;

        internal static bool BringToFront(Document d){
            var s=current;
            if(s==null)return false;
            if(s.doc==d&&!s.disposed&&!s.stale&&!s.dialog.IsDisposed&&s.Valid()){
                if(s.pending==DialogResult.None&&!s.running){
                    if(!s.dialog.Visible)s.dialog.Show();
                    s.dialog.Activate();
                }
                return true;
            }
            s.Dispose();
            return false;
        }
        internal static bool ConfigureOpenList(Document d){
            if(!BringToFront(d))return false;
            var s=current;
            if(s!=null&&s.pending==DialogResult.None&&!s.running)s.dialog.ShowOptions(false);
            return true;
        }
        internal static void Open(Document d,Review window){
            Shutdown();
            var s=new CadReviewSession(d,window);
            current=s;
            try{s.Show();}
            catch{ s.Dispose();throw; }
        }
        internal static void Shutdown(){if(current!=null)current.Dispose();}
        CadReviewSession(Document d,Review window){
            doc=d;db=d.Database;space=db.CurrentSpaceId;drawing=d.Name;
            dialog=window;overlay=new CadOverlay(d);
        }
        void Show(){
            dialog.Request=Queue;
            dialog.Highlight=delegate(int i){if(!disposed&&!running&&Valid())overlay.Highlight(i);};
            dialog.UpdateDrawing=delegate(List<Sheet> rows){if(!disposed&&!running&&Valid())overlay.Update(rows);};
            dialog.FormClosed+=Closed;
            dialog.Disposed+=FormDisposed;
            timeout.Tick+=Expired;
            AApp.DocumentManager.DocumentToBeDestroyed+=Departing;
            AApp.DocumentManager.DocumentToBeDeactivated+=Departing;
#if CAD2010
            layouts.LayoutSwitched+=LayoutChanging;
#else
            doc.LayoutSwitching+=LayoutChanging;
#endif
            db.ObjectModified+=Modified;
            db.ObjectErased+=Erased;
            overlay.Update(dialog.Items);
            // persistSizeAndPosition=false: do not reuse modal dialog coordinates
            // saved by the host under another monitor DPI.
            AApp.ShowModelessDialog(AApp.MainWindow.Handle,dialog,false);
        }
        bool Valid(){
            try{return !disposed&&!doc.IsDisposed&&!db.IsDisposed&&doc.Database==db&&AApp.DocumentManager.MdiActiveDocument==doc
                    &&db.CurrentSpaceId==space&&String.Equals(doc.Name,drawing,StringComparison.OrdinalIgnoreCase);}
            catch(Exception){return false;}
        }
        void Modified(object sender,ObjectEventArgs e){
            if(!running&&!disposed&&MayChangeFrame(e.DBObject))stale=true;
        }
        void Erased(object sender,ObjectErasedEventArgs e){
            if(!running&&!disposed&&(MayChangeFrame(e.DBObject)||e.DBObject is Layout))stale=true;
        }
        static bool MayChangeFrame(DBObject obj){
            // Navigation changes viewport objects, never the source borders.
            return obj is BlockReference||obj is Polyline||obj is Polyline2d||obj is Line;
        }
        void Closed(object sender,FormClosedEventArgs e){DisposeCore(false);}
        void FormDisposed(object sender,EventArgs e){DisposeCore(false);}
        void Departing(object sender,DocumentCollectionEventArgs e){
            if(!disposed&&e.Document==doc)Dispose();
        }
#if CAD2010
        void LayoutChanging(object sender,EventArgs e){
#else
        void LayoutChanging(object sender,LayoutSwitchingEventArgs e){
#endif
            if(!running&&!disposed)Dispose();
        }
        void Note(string text){
            try{if(!doc.IsDisposed)doc.Editor.WriteMessage("\n星绘 | "+text+"\n");}
            catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
        }
        bool Ready(){
            if(!Valid()||stale){
                string msg=stale?"图形对象已更改，图框位置可能失效。请重新运行 XDY 选择范围。":
                    "当前图纸、布局或文件名已改变，请重新选择范围。";
                Dispose();AApp.ShowAlertDialog("星绘 | "+msg);return false;
            }
            return true;
        }
        void Queue(DialogResult action){
            if(disposed||running||pending!=DialogResult.None)return;
            if(action==DialogResult.Cancel){dialog.Close();return;}
            if(action!=DialogResult.Yes&&action!=DialogResult.Retry&&action!=DialogResult.OK)return;
            try{
                if(!Ready())return;
                if(!String.IsNullOrEmpty(doc.CommandInProgress)||doc.Editor.IsDragging){
                    MessageBox.Show(dialog,"请先结束 CAD 当前命令，再操作打印列表。","星绘");return;
                }
                requestedRow=dialog.PreviewIndex;
                if(action==DialogResult.Retry&&(requestedRow<0||requestedRow>=dialog.Items.Count))return;
                pendingOutput=action==DialogResult.OK?dialog.Approval:null;
                pending=action;
                pendingId="R"+Guid.NewGuid().ToString("N");
                dialog.Hover(-1,-1);
                if(action!=DialogResult.Yes)overlay.Clear();
                dialog.Hide();
                timeout.Start();
#if CAD2010
                // The managed Window.Focus() method was added after R18.0.
                IntPtr handle=doc.Window.Handle;
                if(handle!=IntPtr.Zero)SetFocus(handle);
#else
                doc.Window.Focus();
#endif
                doc.SendStringToExecute(ActionName+" "+pendingId+" ",false,false,false);
            }
            catch(Exception ex){
                ReturnToList();
                AApp.ShowAlertDialog("星绘 | 无法提交操作。\n"+ex.Message);
            }
        }
        void Expired(object sender,EventArgs e){
            if(disposed||running||pending==DialogResult.None)return;
            ReturnToList();Note("CAD 未接收请求，本次操作已取消。");
        }
        void ReturnToList(){
            if(disposed)return;
            try{
                timeout.Stop();pending=DialogResult.None;pendingId=null;pendingOutput=null;
                if(!Valid()){Dispose();return;}
                overlay.Update(dialog.Items);
                if(!dialog.Visible)dialog.Show();
                dialog.Activate();
            }catch(Exception ex){Note("列表恢复失败。"+ex.Message);Dispose();}
        }
        // The private command has no effect unless this session queued an action.
        internal static void ExecutePending(Document active,string token){
            var s=current;
            if(s==null||s.doc!=active||s.disposed||s.running||s.pending==DialogResult.None||
                !String.Equals(s.pendingId,token,StringComparison.OrdinalIgnoreCase))return;
            s.Execute();
        }
        void Execute(){
            var action=pending;pending=DialogResult.None;
            var approval=pendingOutput;pendingOutput=null;
            timeout.Stop();running=true;
            PrintJob job=null;
            try{
                if(!Ready())return;
                if(action==DialogResult.Yes){
                    int index=overlay.Pick(dialog.Items);
                    if(!disposed&&index>=0)dialog.Drop(index);
                }else{
                    overlay.Clear();
                    // Re-read the view after every pan or zoom. A cached DCS
                    // matrix from the initial selection would shift plot windows.
                    job=new PrintJob(doc);
                    if(action==DialogResult.Retry)job.Preview(dialog.Items[requestedRow],dialog.Style);
                    else if(action==DialogResult.OK){
                        dialog.PrepareOutput(approval);
                        string output=job.Run(dialog.Items,dialog.Destination,dialog.Style,dialog.Keep,dialog.Single,approval);
                        int count=dialog.Items.Count;bool open=dialog.ShowPdf;
                        string retained=dialog.Keep&&!dialog.Single?job.PagesDir:null;
                        Dispose();
                        Commands.Report(doc,count,output,retained,open);
                    }
                }
            }catch(Exception ex){
                var cad=ex as CadException;
                if(cad==null||cad.ErrorStatus!=Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak){
                    string extra=job!=null&&!String.IsNullOrEmpty(job.PagesDir)?"\n本批次暂存位置\n"+job.PagesDir:"";
                    AApp.ShowAlertDialog("星绘 | "+ex.Message+extra);
                }else Note("已取消操作。");
            }finally{
                running=false;
                if(!disposed)ReturnToList();
            }
        }
        public void Dispose(){DisposeCore(true);}
        static void Release(Action doIt){
            try{doIt();}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
        }
        void DisposeCore(bool close){
            if(disposed)return;
            disposed=true;
            if(current==this)current=null;
            pending=DialogResult.None;pendingOutput=null;
            Release(delegate{timeout.Stop();timeout.Tick-=Expired;timeout.Dispose();});
            Release(delegate{AApp.DocumentManager.DocumentToBeDestroyed-=Departing;});
            Release(delegate{AApp.DocumentManager.DocumentToBeDeactivated-=Departing;});
#if CAD2010
            Release(delegate{layouts.LayoutSwitched-=LayoutChanging;});
#else
            Release(delegate{doc.LayoutSwitching-=LayoutChanging;});
#endif
            Release(delegate{db.ObjectModified-=Modified;});
            Release(delegate{db.ObjectErased-=Erased;});
            Release(delegate{
                dialog.FormClosed-=Closed;dialog.Disposed-=FormDisposed;
                dialog.Request=null;dialog.Highlight=null;dialog.UpdateDrawing=null;
            });
            Release(overlay.Dispose);
            if(close&&!dialog.IsDisposed)Release(dialog.Dispose);
        }
    }
}
