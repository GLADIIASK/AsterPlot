using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AsterPlot
{
    // Called only by the print button. The queued CAD command never opens
    // another picker, and closing the picker does not dismiss the modeless list.
    internal class PdfSaveDialog
    {
        internal virtual string PickFile(IWin32Window owner,SaveFileDialog picker){
            return picker.ShowDialog(owner)==DialogResult.OK?picker.FileName:null;
        }
        internal virtual string PickFolder(IWin32Window owner,string initial){
            using(var picker=new FolderBrowserDialog()){
                picker.Description="选择本批分图 PDF 的保存位置";
                picker.SelectedPath=initial;
                picker.ShowNewFolderButton=true;
                return picker.ShowDialog(owner)==DialogResult.OK?picker.SelectedPath:null;
            }
        }
        internal virtual void Warn(IWin32Window owner,string text){
            MessageBox.Show(owner,text,"选择 PDF 保存位置",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        internal virtual bool Confirm(IWin32Window owner,string[] paths){
            if(paths.Length==1)
                return MessageBox.Show(owner,"下面的 PDF 已存在，是否覆盖？\n\n"+paths[0]+
                    "\n\n选择“否”可改名或更换保存位置。","确认另存为",MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
            using(var window=BatchPrompt(paths))return window.ShowDialog(owner)==DialogResult.Yes;
        }
        internal static Form BatchPrompt(string[] paths){
            var window=new Form{Text="确认覆盖 PDF",StartPosition=FormStartPosition.CenterParent,
                ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,AutoScaleMode=AutoScaleMode.Font,
                Font=SystemFonts.MessageBoxFont,Padding=new Padding(14)};
            int unit=window.Font.Height;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            window.ClientSize=new Size(Math.Min(area.Width-60,unit*39),Math.Min(area.Height-90,unit*19));
            window.MinimumSize=new Size(Math.Min(window.Width,unit*24),Math.Min(window.Height,unit*13));
            var note=new Label{Text="以下 "+paths.Length+" 个 PDF 已存在。要覆盖这些文件吗？",
                Dock=DockStyle.Top,Height=unit*2,TextAlign=ContentAlignment.MiddleLeft};
            var list=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false,HorizontalScrollbar=true};
            list.Items.AddRange(paths);
            var row=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=unit*3,FlowDirection=FlowDirection.RightToLeft,
                Padding=new Padding(0,unit/2,0,0),WrapContents=false};
            var no=new Button{Text="返回修改",DialogResult=DialogResult.No,Size=new Size(unit*6,unit*2)};
            var yes=new Button{Text="确认覆盖",DialogResult=DialogResult.Yes,Size=no.Size};
            row.Controls.AddRange(new Control[]{no,yes});
            window.Controls.AddRange(new Control[]{list,note,row});
            window.CancelButton=no;window.ActiveControl=no;
            return window;
        }
        string StartFolder(IWin32Window owner,string path){
            if(BatchRules.IsBlank(path))return "";
            try{
                Directory.CreateDirectory(path);
                return path;
            }catch(Exception ex){
                if(!(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||
                     ex is NotSupportedException||ex is System.Security.SecurityException))throw;
                Warn(owner,"无法创建或打开默认 PDF 文件夹，请选择其他位置。\n"+path+"\n"+ex.Message);
                return "";
            }
        }
        static string Suggest(string name){
            try{return BatchRules.FileStems(new[]{name})[0]+".pdf";}
            catch(ArgumentException){return "图纸.pdf";}
        }
        internal OutputApproval Choose(IWin32Window owner,BatchPlan plan,string folder,string merged,bool keep,bool single){
            var items=plan.Items;
            if(items.Count==0)throw new InvalidOperationException("尚未选择图纸。");
            bool one=single&&items.Count==1;
            if(keep&&!one)BatchRules.FileStems(items.ConvertAll(s=>s.Title));
            string initial=StartFolder(owner,folder);
            string name=Suggest(one?items[0].Title:merged);
            for(;;){
                string dest;
                if(single&&!one){
                    dest=PickFolder(owner,initial);
                    if(String.IsNullOrEmpty(dest))return null;
                    initial=dest;
                }else{
                    // Disable the OS overwrite question. Confirm the exact set
                    // once, including any retained pages, with a safe default.
                    using(var picker=new SaveFileDialog{
                        Title=one?"将 PDF 另存为":"合并后的 PDF 文件保存为",
                        InitialDirectory=initial,FileName=name,Filter="PDF (*.pdf)|*.pdf",
                        DefaultExt="pdf",AddExtension=true,CheckPathExists=true,ValidateNames=true,
                        CheckFileExists=false,OverwritePrompt=false,CreatePrompt=false,RestoreDirectory=true,
                        DereferenceLinks=false,AutoUpgradeEnabled=true}){
                        dest=PickFile(owner,picker);
                    }
                    if(String.IsNullOrEmpty(dest))return null;
                    if(!Path.IsPathRooted(dest))throw new ArgumentException("请选择完整的 PDF 保存路径。");
                    initial=Path.GetDirectoryName(dest);
                    name=Path.GetFileName(dest);
                    if(!name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)){
                        Warn(owner,"请使用 .pdf 扩展名。");
                        name=Suggest(name);
                        continue;
                    }
                }
                // A one-page separate export has a single editable name. Do
                // not change the list while the user can still cancel.
                var selected=one?new List<Sheet>{new Sheet(items[0].Box,name)}:items;
                OutputApproval choice;
                try{
                    choice=OutputApproval.Select(selected,one?initial:dest,keep,single,
                        delegate(string[] files){return Confirm(owner,files);});
                }catch(Exception ex){
                    if(!(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException))throw;
                    Warn(owner,ex.Message);
                    continue;
                }
                if(choice==null)continue;
                return choice;
            }
        }
    }
}
