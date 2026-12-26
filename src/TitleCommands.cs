using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using AApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace AsterPlot
{
    // Prompt for CAD input only after the preceding modal window has closed.
    // A draft survives repeated selections and can be discarded without writes.
    internal static class TitleCommands
    {
        internal static List<TitleProfile> Choose(Document doc,bool manage){
            var profiles=TitleStore.Load(null);
            if(!manage && profiles.Count>0)return profiles;
            var cad=new TitleCad(doc);
            int dpi=UiDpi.ScreenDpi();
            for(;;){
                TitleProfile target;
                DialogResult action;
                using(var library=new TitleLibraryForm(profiles,dpi)){
                    action=AApp.ShowModalDialog(library);
                    target=library.Target;
                }
                if(action==DialogResult.OK && profiles.Count>0)return profiles;
                if(action!=DialogResult.Yes && action!=DialogResult.Retry)return null;
                TitleSample sample=null;
                if(action==DialogResult.Yes){
                    try{sample=cad.PickBlock();}
                    catch(InvalidOperationException ex){AApp.ShowAlertDialog(ex.Message);continue;}
                    if(sample==null)continue;
                    target=profiles.Find(p=>String.Equals(p.Name,sample.Name,StringComparison.OrdinalIgnoreCase));
                    if(target!=null)AApp.ShowAlertDialog("已录入图框 "+target.Name+"。将打开已有设置，取消可保留原设置。");
                }
                if(target==null && sample==null)continue;
                var draft=target!=null?target.Clone():new TitleProfile{
                    Name=sample.Name,Print=sample.Bounds.Clone(),Paper=sample.Paper};
                for(;;){
                    int field;
                    using(var editor=new TitleEditorForm(draft,profiles,dpi,sample==null?null:sample.Bounds)){
                        action=AApp.ShowModalDialog(editor);
                        field=editor.PickIndex;
                    }
                    if(action==DialogResult.OK){
                        var next=new List<TitleProfile>(profiles);
                        if(target==null)next.Add(draft);
                        else next[next.IndexOf(target)]=draft;
                        try{TitleStore.Save(next,null);}
                        catch(System.Exception ex){AApp.ShowAlertDialog("图框库未保存。"+ex.Message);continue;}
                        profiles=next;
                        break;
                    }
                    if(action!=DialogResult.Yes||field<0||field>6)break;
                    try{
                        if(sample==null){
                            doc.Editor.WriteMessage("\n请点选图框 "+draft.Name+" 的样本。");
                            var picked=cad.PickBlock();
                            if(picked==null)continue;
                            if(!String.Equals(picked.Name,draft.Name,StringComparison.OrdinalIgnoreCase)){
                                AApp.ShowAlertDialog("需要 "+draft.Name+"，当前选择了 "+picked.Name+"。");
                                continue;
                            }
                            sample=picked;
                        }
                        var rect=cad.PickZone(sample,field==6?"指定图框打印范围":"框选"+TitleNames.Labels[field]+"的内容范围");
                        if(rect==null)continue;
                        rect.Validate();
                        if(field==6)draft.Print=rect;
                        else draft.Zones[field]=rect;
                    }catch(InvalidOperationException ex){AApp.ShowAlertDialog(ex.Message);}
                    catch(System.IO.InvalidDataException ex){AApp.ShowAlertDialog(ex.Message);}
                }
            }
        }
    }
}
