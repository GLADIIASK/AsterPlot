using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Drawing.Drawing2D;
namespace AsterPlot
{
    // Keep one set of design coordinates at 96 DPI. Always scale the original
    // edges, never the bounds from a previous resize. Native editors control
    // their own heights, so centre each one in its allotted row.
    internal sealed class UiDpi
    {
        internal readonly int Value;
        internal static int ScreenDpi(){
            using(var g=Graphics.FromHwnd(IntPtr.Zero))return (int)Math.Round(g.DpiX);
        }
        internal UiDpi(int dpi){Value=Math.Max(72,dpi);}
        internal int Px(int dip){return (int)Math.Round(dip*Value/96.0);}
        internal int Dip(int px){return (int)Math.Floor(px*96.0/Value);}
        internal Size SizeOf(int w,int h){return new Size(Px(w),Px(h));}
        internal Font Face(float points,FontStyle style){
            return new Font("Microsoft YaHei UI",points*Value/72f,style,GraphicsUnit.Pixel);
        }
        internal void Place(Control c,int x,int y,int w,int h){
            int top=Px(y),height=Px(y+h)-top;
            c.SetBounds(Px(x),top,Px(x+w)-Px(x),height);
            if(c is ComboBox||c is TextBox||c is NumericUpDown)
                c.Top=top+(height-c.Height)/2;
        }
        internal void Place(Control c){
            var b=(Rectangle)c.Tag;
            Place(c,b.X,b.Y,b.Width,b.Height);
            if(c is ComboBox)((ComboBox)c).DropDownHeight=Px(350);
        }
    }

    public sealed class Review:Form
    {
        public readonly BatchPlan Plan;
        readonly FilterPreferences preferences;
        public readonly List<Sheet> Items;
        internal readonly DataGridView grid=new FastGrid();
        internal readonly ComboBox style, scale, paper, output;
        internal readonly TextBox merged;
        readonly Button undo,go,pick,cancel,browse,filter,naming,source;
        readonly CheckBox open;
        readonly Label count,note,path,fileCaption,paperCaption,scaleCaption,hint,mergedCaption,pathCaption;
        readonly Font strong,heading,bodyFont;
        readonly UiDpi ui;
        readonly Panel surface=new Panel(),top=new Panel(),strip=new Panel(),bottom=new Panel();
        bool ready,reflowing;
        readonly string defaultDir;
        internal string folder;
        internal int hot=-1,hotCol=-1;
        internal bool loading;
        public string Destination;
        internal OutputApproval Approval {get;private set;}
        internal PdfSaveDialog Saver=new PdfSaveDialog();
        public bool Single {get{return output.SelectedIndex==2;}}
        public bool Keep {get{return output.SelectedIndex!=0;}}
        public bool ShowPdf {get{return open.Checked;}}
        public string Style {get{return style.SelectedIndex==0?"":style.Text;}}
        public int PreviewIndex=-1;
        public Action<int> Highlight;
        public Action<string> EditStyle;
        public Action<List<Sheet>> UpdateDrawing;
        public Action<DialogResult> Request;
        internal void Submit(DialogResult result){
            if(Request!=null)Request(result);else DialogResult=result;
        }
        internal static readonly Color Ink=Color.FromArgb(26,46,65), Accent=Color.FromArgb(0,109,104), Muted=Color.FromArgb(81,102,122),
            Pale=Color.FromArgb(239,244,247), Edge=Color.FromArgb(202,214,221),Tangerine=Color.FromArgb(158,87,12);
        sealed class FastGrid:DataGridView{internal FastGrid(){DoubleBuffered=true;}}
        internal static T Put<T>(Control p,T c,int x,int y,int w,int h) where T:Control{
            c.Tag=new Rectangle(x,y,w,h);c.SetBounds(x,y,w,h);p.Controls.Add(c);return c;
        }
        internal static Label LabelAt(Control p,string text,int x,int y,int w,int h){
            return Put(p,new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false,BackColor=Color.Transparent},x,y,w,h);
        }
        internal static Button Btn(Control p,string text,int x,int y,int w,EventHandler action){
            var b=Put(p,new Button{Text=text,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,BackColor=Color.White,ForeColor=Ink},x,y,w,31);
            b.FlatAppearance.BorderColor=Edge;b.Click+=action;return b;
        }
        internal static void Primary(Button b){
            b.BackColor=Accent;b.ForeColor=Color.White;b.FlatAppearance.BorderSize=0;
        }
        internal static ComboBox Combo(Control p,string[] items,int x,int y,int w){
            var c=Put(p,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,IntegralHeight=false,DropDownHeight=350},x,y,w,28);
            c.Items.AddRange(items);c.SelectedIndex=0;return c;
        }
        static string PaperLabel(int i){
            return i>=5?Sheet.PaperName(i):Sheet.PaperName(i)+"  ("+Sheet.Width[i]+"×"+Sheet.Height[i]+")";
        }
        static string[] Choices(){
            string[] names=Sheet.PaperNames();
            for(int j=0;j<names.Length;j++)names[j]=PaperLabel(j);
            return names;
        }
        static DataGridViewTextBoxColumn Column(string title,int w){
            return new DataGridViewTextBoxColumn{HeaderText=title,Width=w,ReadOnly=true};
        }
        public Review(List<Sheet> sheets,string[] styles,string dwg,bool manual)
            :this(sheets,styles,dwg,manual,UiDpi.ScreenDpi()){}
        internal Review(List<Sheet> sheets,string[] styles,string dwg,bool manual,int dpi)
            :this(sheets,styles,dwg,manual,dpi,null){}
        internal Review(List<Sheet> sheets,string[] styles,string dwg,bool manual,int dpi,FilterPreferences prefs)
        {
            SuspendLayout();
            AutoScaleMode=AutoScaleMode.None;
            ui=new UiDpi(dpi);
            Items=sheets;Plan=new BatchPlan(sheets,dwg,manual);
            preferences=prefs;
            if(prefs!=null&&!Plan.Framed)Plan.SetMinimumScale(prefs.Load());
            defaultDir=folder=BatchRules.DefaultFolder(dwg);
            string kind=Plan.Framed?"图框型":"通用型";
            Text="星绘  ·  批打印至文件    /    "+kind+"   0.3.2";
            Font=bodyFont=ui.Face(9F,FontStyle.Regular);
            strong=new Font(Font,FontStyle.Bold);
            heading=ui.Face(12,FontStyle.Bold);
            ClientSize=ui.SizeOf(Plan.Framed?1230:1010,610);
            var area=Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            MinimumSize=new Size(Math.Min(ui.Px(500),area.Width),Math.Min(ui.Px(300),area.Height));
            AutoScroll=true;
            BackColor=Pale;ForeColor=Ink;ShowInTaskbar=false;MinimizeBox=false;KeyPreview=true;
            StartPosition=FormStartPosition.CenterScreen;
            top.BackColor=Ink;
            LabelAt(top,"星绘   /   "+kind,18,2,170,45).Font=heading;
            top.ForeColor=Color.White;
            fileCaption=LabelAt(top,Path.GetFileName(dwg),195,3,552,43);
            fileCaption.ForeColor=Color.FromArgb(210,227,235);
            count=LabelAt(top,"",775,3,214,43);count.Font=strong;count.TextAlign=ContentAlignment.MiddleRight;
            Btn(strip,"上移",16,9,58,delegate{Shift(-1);});
            Btn(strip,"下移",80,9,58,delegate{Shift(1);});
            undo=Btn(strip,"撤销删除",146,9,92,delegate{Restore();});
            pick=Btn(strip,"图中移除",246,9,92,delegate{grid.EndEdit();Submit(DialogResult.Yes);});
            paperCaption=LabelAt(strip,"统一纸张",360,9,68,31);paperCaption.ForeColor=Muted;
            var formats=new List<string>(Choices());formats.Insert(0,Plan.Framed?"按图框库":"自动识别");formats.Add("逐张设置");
            paper=Combo(strip,formats.ToArray(),436,12,165);paper.DropDownWidth=ui.Px(225);
            scaleCaption=LabelAt(strip,"打印比例",617,9,68,31);scaleCaption.ForeColor=Muted;
            scale=Combo(strip,new[]{"逐张自动","适合纸张","1:1","1:10","1:20","1:25","1:30","1:40","1:50","1:60","1:75","1:80","1:100","1:120","1:125","1:150","1:200","1:250","1:300","1:400","1:500","1:1000"},690,12,136);
            hint=LabelAt(strip,Plan.Framed?"双击可修改图签":"双击文件名可修改",847,9,149,31);hint.ForeColor=Muted;
            bottom.BackColor=Color.White;
            note=LabelAt(bottom,"",16,0,972,30);note.ForeColor=Muted;
            LabelAt(bottom,"打印样式",16,30,70,29).ForeColor=Muted;
            style=Combo(bottom,styles,88,31,162);style.DropDownWidth=ui.Px(330);
            var edit=Btn(bottom,"编辑",254,30,54,delegate{
                if(EditStyle==null||String.IsNullOrEmpty(Style))return;
                try{EditStyle(Style);}catch(Exception error){MessageBox.Show(this,error.Message,"打印样式");}
            });
            edit.Enabled=false;style.SelectedIndexChanged+=delegate{edit.Enabled=style.SelectedIndex>0;};
            LabelAt(bottom,"PDF 输出",326,30,73,29).ForeColor=Muted;
            output=Combo(bottom,new[]{"合并 PDF · 带书签","合并 PDF 并保留分图","仅分图 PDF"},402,31,188);
            mergedCaption=LabelAt(bottom,"合并文件名",613,30,88,31);mergedCaption.ForeColor=Muted;
            merged=Put(bottom,new TextBox{Text=Plan.Names.Prefix+".pdf"},702,33,290,26);
            pathCaption=LabelAt(bottom,"存储路径",16,66,68,31);pathCaption.ForeColor=Muted;
            source=Btn(bottom,@"源目录\PDF",86,66,115,delegate{ShowFolder(defaultDir);});
            path=LabelAt(bottom,"",213,67,664,30);
            browse=Btn(bottom,"更改…",891,66,101,ChooseFolder);
            ShowFolder(folder);
            filter=Btn(bottom,"比例、过滤",16,108,124,Options);
            naming=Btn(bottom,"命名、排序",150,108,124,Options);
            open=Put(bottom,new CheckBox{Text="完成后打开",Checked=true},301,110,147,28);
            cancel=Btn(bottom,"取消",752,108,98,delegate{Submit(DialogResult.Cancel);});
            CancelButton=cancel;cancel.DialogResult=DialogResult.None;
            go=Btn(bottom,"打印 PDF",862,108,130,Save);Primary(go);
            grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;
            grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;
            grid.RowHeadersVisible=false;grid.MultiSelect=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(222,232,237);
            grid.ColumnHeadersDefaultCellStyle.ForeColor=Ink; grid.ColumnHeadersDefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
            grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight=ui.Px(32);grid.RowTemplate.Height=ui.Px(29);grid.GridColor=Color.FromArgb(226,233,238);
            grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(221,243,240);grid.DefaultCellStyle.SelectionForeColor=Ink;
            grid.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
            grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(247,249,251);
            grid.Columns.Add(Column("序号",ui.Px(53)));grid.Columns.Add(Column("预览",ui.Px(55)));
            var file=Column("文件名",ui.Px(255));file.MaxInputLength=255;file.ReadOnly=false;
            file.MinimumWidth=ui.Px(160);file.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            file.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleLeft;
            grid.Columns.Add(file);grid.Columns.Add(Column("删除",ui.Px(56)));
            var sizes=new DataGridViewComboBoxColumn{HeaderText="纸张尺寸",Width=ui.Px(165),DisplayStyle=DataGridViewComboBoxDisplayStyle.DropDownButton,FlatStyle=FlatStyle.Flat,DropDownWidth=ui.Px(220),MaxDropDownItems=14};
            sizes.Items.AddRange(Choices());grid.Columns.Add(sizes);
            grid.Columns.Add(Column("打印比例",ui.Px(100)));grid.Columns.Add(Column("图面尺寸",ui.Px(148)));
            grid.Columns.Add(Column("备注",ui.Px(95)));
            if(Plan.Framed){
                grid.Columns[6].Visible=false;
                int[] widths={82,55,195,94,102,102};
                for(int i=0;i<6;i++){
                    var c=Column(TitleNames.Labels[i],ui.Px(widths[i]));
                    c.ReadOnly=false;
                    if(i==2)c.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleLeft;
                    if(i>=4)c.Visible=Items.Exists(s=>s.Stamp.Values[i].Length>0||s.Stamp.Profile.Zones[i]!=null||
                        s.Stamp.Profile.Pattern.IndexOf(TitleNames.Tokens[i])>=0);
                    grid.Columns.Add(c);
                }
                grid.Columns[7].DisplayIndex=grid.Columns.Count-1;
            }
            foreach(DataGridViewColumn c in grid.Columns)c.SortMode=DataGridViewColumnSortMode.NotSortable;
            grid.CurrentCellDirtyStateChanged+=delegate{
                if(!loading&&grid.IsCurrentCellDirty&&grid.CurrentCell!=null&&grid.CurrentCell.ColumnIndex==4)
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged+=Changed;
            grid.CellMouseEnter+=delegate(object sender,DataGridViewCellEventArgs e){Hover(e.RowIndex,e.ColumnIndex);};
            grid.MouseMove+=delegate(object sender,MouseEventArgs e){var hit=grid.HitTest(e.X,e.Y);Hover(hit.RowIndex,hit.ColumnIndex);};
            grid.MouseLeave+=delegate{Hover(-1,-1);};
            grid.Scroll+=delegate{
                if(!loading&&grid.IsHandleCreated)grid.BeginInvoke((Action)delegate{
                    if(IsDisposed||!grid.IsHandleCreated)return;
                    var pt=grid.PointToClient(Cursor.Position);
                    var h=grid.HitTest(pt.X,pt.Y);Hover(h.RowIndex,h.ColumnIndex);
                });
            };
            grid.CellPainting+=PaintIcon;
            grid.CellMouseClick+=delegate(object sender,DataGridViewCellMouseEventArgs e){
                if(e.Button==MouseButtons.Left&&e.RowIndex>=0&&e.RowIndex<Items.Count&&e.Clicks==1)Activate(e.RowIndex,e.ColumnIndex);
            };
            Controls.Add(surface);surface.Controls.AddRange(new Control[]{top,strip,grid,bottom});
            foreach(Panel panel in new[]{top,strip,bottom})foreach(Control control in panel.Controls)ui.Place(control);
            paper.SelectedIndexChanged+=delegate{
                if(loading)return;
                if(paper.SelectedIndex<0){paper.SelectedIndex=paper.Items.Count-1;return;}
                if(paper.SelectedIndex==paper.Items.Count-1)return;
                grid.EndEdit();Plan.SetPaper(-1,paper.SelectedIndex-1);Reload(0);
            };
            scale.SelectedIndexChanged+=delegate{
                grid.EndEdit();Plan.Mode=scale.SelectedIndex==0?-1:scale.SelectedIndex==1?0:Double.Parse(scale.Text.Substring(2),CultureInfo.InvariantCulture);
                Plan.Refresh();Reload(Row);
            };
            output.SelectedIndexChanged+=delegate{merged.Enabled=!Single;};
            if(Plan.Framed)output.SelectedIndex=2;
            Reload(0);
            ready=true;
            ResumeLayout(true);
            Arrange();
        }
        protected override void OnClientSizeChanged(EventArgs e){
            base.OnClientSizeChanged(e);
            Arrange();
        }
        void Arrange(){
            if(!ready||reflowing||WindowState==FormWindowState.Minimized||IsDisposed||Disposing)return;
            reflowing=true;
            try{
                // Narrow screens get a second row of settings. Only the grid
                // scrolls horizontally unless the whole form is below 620 DIP.
                int w=Math.Max(620,ui.Dip(ClientSize.Width));
                bool narrow=w<870;
                int stripH=narrow?84:49, extra=narrow?37:0, footerH=153+extra;
                int gridTop=49+stripH, h=Math.Max(gridTop+106+footerH,ui.Dip(ClientSize.Height));
                surface.Size=ui.SizeOf(w,h);
                ui.Place(top,0,0,w,49);
                ui.Place(count,w-232,3,214,43);
                ui.Place(fileCaption,195,3,w-437,43);
                ui.Place(strip,0,49,w,stripH);
                ui.Place(paperCaption,narrow?16:360,narrow?46:9,68,31);
                ui.Place(paper,narrow?88:432,narrow?46:9,165,31);
                ui.Place(scaleCaption,narrow?272:617,narrow?46:9,68,31);
                ui.Place(scale,narrow?344:689,narrow?46:9,136,31);
                hint.Visible=narrow||w>=1000;
                ui.Place(hint,w-166,9,149,31);
                ui.Place(grid,16,gridTop,w-32,h-gridTop-footerH-8);
                ui.Place(bottom,0,h-footerH,w,footerH);
                ui.Place(note,16,0,w-32,29);
                int x=narrow?108:705;
                ui.Place(mergedCaption,narrow?16:613,30+extra,88,31);
                ui.Place(merged,x,30+extra,w-x-18,31);
                int y=66+extra;
                ui.Place(pathCaption,16,y,68,31);ui.Place(source,88,y,115,31);
                ui.Place(path,213,y,w-343,31);ui.Place(browse,w-119,y,101,31);
                y=108+extra;
                ui.Place(filter,16,y,124,31);ui.Place(naming,150,y,124,31);
                ui.Place(open,290,y,120,31);
                ui.Place(cancel,w-(narrow?198:258),y,narrow?74:98,31);
                ui.Place(go,w-(narrow?112:148),y,narrow?94:130,31);
            }finally{reflowing=false;}
        }

        int Row{get{return grid.CurrentCell==null?0:grid.CurrentCell.RowIndex;}}
        void ShowFolder(string dir){
            folder=dir;path.Text=String.IsNullOrEmpty(dir)?"图纸尚未保存，打印时选择位置":dir;
        }
        void ChooseFolder(object sender,EventArgs e){
            using(var dlg=new FolderBrowserDialog()){
                dlg.Description="选择本批 PDF 存储目录";
                if(Directory.Exists(folder))dlg.SelectedPath=folder;
                if(dlg.ShowDialog(this)==DialogResult.OK)ShowFolder(dlg.SelectedPath);
            }
        }
        void PaintIcon(object sender,DataGridViewCellPaintingEventArgs e){
            if(e.RowIndex<0||(e.ColumnIndex!=1&&e.ColumnIndex!=3))return;
            e.Paint(e.CellBounds,DataGridViewPaintParts.All&~DataGridViewPaintParts.ContentForeground);
            Rectangle b=e.CellBounds;
            float x=b.Left+b.Width/2f,y=b.Top+b.Height/2f,k=Font.Height/17f;
            bool over=hot==e.RowIndex&&hotCol==e.ColumnIndex;
            var state=e.Graphics.Save();e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(Pen p=new Pen(e.ColumnIndex==3&&over?Color.Firebrick:over?Color.RoyalBlue:Accent,1.6f)){
                var g=e.Graphics;g.TranslateTransform(x,y);g.ScaleTransform(k,k);
                if(e.ColumnIndex==1){
                    g.DrawBezier(p,-9,0,-4,-7,4,-7,9,0);g.DrawBezier(p,-9,0,-4,7,4,7,9,0);
                    g.FillEllipse(p.Brush,-2.5f,-2.5f,5,5);
                }else if(over){g.DrawLine(p,-5,-5,5,5);g.DrawLine(p,-5,5,5,-5);}
                else{g.DrawLine(p,-5,0,-1,4);g.DrawLine(p,-1,4,5,-5);}
            }
            e.Graphics.Restore(state);e.Handled=true;
        }
        internal void Hover(int row,int col){
            if(loading)return;
            if(row<0||row>=Items.Count||col<0){row=-1;col=-1;}
            if(row==hot&&col==hotCol)return;
            int old=hot;hot=row;hotCol=col;
            grid.Cursor=col==1||col==3?Cursors.Hand:Cursors.Default;
            if(old>=0&&old<grid.Rows.Count){
                var before=grid.Rows[old].Cells[2].Style;
                before.Font=null;before.ForeColor=before.SelectionForeColor=Color.Empty;
                grid.InvalidateRow(old);
            }
            if(row>=0){
                var current=grid.Rows[row].Cells[2].Style;
                current.Font=strong;current.ForeColor=current.SelectionForeColor=Color.FromArgb(24,73,198);
                grid.InvalidateRow(row);
            }
            if(old!=row&&Highlight!=null)Highlight(row);
        }
        internal void Activate(int row,int col){
            if(row<0||row>=Items.Count)return;
            if(col==3)Drop(row);
            else if(col==1){
                grid.EndEdit();PreviewIndex=row;Submit(DialogResult.Retry);
            } else if(col==4){
                grid.CurrentCell=grid.Rows[row].Cells[col];
                if(!grid.IsCurrentCellInEditMode)grid.BeginEdit(true);
                var c=grid.EditingControl as ComboBox;
                if(c!=null)c.DroppedDown=true;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
            if(!grid.IsCurrentCellInEditMode && grid.ContainsFocus){
                if(keyData==Keys.Delete){Drop(Row);return true;}
                if(keyData==(Keys.Control|Keys.Z)){Restore();return true;}
                if(keyData==Keys.Space&&grid.CurrentCell!=null){
                    int col=grid.CurrentCell.ColumnIndex;
                    if(col==1||col==3||col==4){Activate(Row,col);return true;}
                }
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void Changed(object sender,DataGridViewCellEventArgs e){
            if(loading||e.RowIndex<0||e.RowIndex>=Items.Count)return;
            var r=grid.Rows[e.RowIndex];
            if(e.ColumnIndex==2)Plan.Edit(e.RowIndex,Convert.ToString(r.Cells[2].Value));
            else if(e.ColumnIndex==4){
                int selected=((DataGridViewComboBoxColumn)grid.Columns[4]).Items.IndexOf(r.Cells[4].Value);
                if(selected<0)return;
                Plan.SetPaper(e.RowIndex,selected);
                loading=true;paper.SelectedIndex=paper.Items.Count-1;loading=false;
            }else if(Plan.Framed&&e.ColumnIndex>=8){
                Plan.EditStamp(e.RowIndex,e.ColumnIndex-8,Convert.ToString(r.Cells[e.ColumnIndex].Value));
            }else return;
            loading=true;
            try{FillRow(e.RowIndex);UpdateStatus();}finally{loading=false;}
        }
        internal void Drop(int row){
            if(row<0||row>=Items.Count)return;
            grid.EndEdit();Plan.Drop(row);Reload(row);
        }
        internal void Restore(){grid.EndEdit();int i=Plan.Restore();Reload(i<0?Row:i);}
        void Shift(int delta){grid.EndEdit();int n=Row;Plan.Shift(n,delta);Reload(n+delta);}
        void FillRow(int i){
            Sheet s=Items[i];var r=grid.Rows[i];
            bool review=s.ReviewPaper;
            r.Cells[0].Value=i+1;
            r.Cells[1].ToolTipText="预览这一张";
            r.Cells[2].Value=s.Title;
            r.Cells[2].ToolTipText=s.Title+"\n双击改名，清空恢复自动编号";
            r.Cells[3].ToolTipText="从本批移除，保留 DWG 原图";
            string label=PaperLabel(s.Paper);
            if(!Object.Equals(r.Cells[4].Value,label))r.Cells[4].Value=label;
            r.Cells[4].ToolTipText=(s.Wide?"横向":"纵向")+"  "+s.PaperWidth+" × "+s.PaperHeight+" mm";
            if(s.PaperChosen)r.Cells[4].ToolTipText+="\n已手选纸型，修改比例时保留本张纸型。";
            else if(s.MatchedFixed)r.Cells[4].ToolTipText+="\n按指定比例 "+s.ScaleText+" 和图框长宽自动匹配。";
            else if(Plan.Framed)r.Cells[4].ToolTipText+="\n按图框库  "+s.Stamp.Profile.Name;
            else if(!String.IsNullOrEmpty(s.PreferredNote))r.Cells[4].ToolTipText+="\n"+s.PreferredNote;
            r.Cells[5].Value=s.ScaleText;
            r.Cells[5].ToolTipText=s.ScaleDetail;
            r.Cells[6].Value=s.Box.W.ToString("0.##")+"×"+s.Box.H.ToString("0.##");
            r.Cells[7].Value=s.TooLarge?"比例超限":review?"核对纸型":s.PaperChosen?"手选纸型":s.IsExtended?"加长纸":s.Wide?"横向":"纵向";
            if(!String.IsNullOrEmpty(s.SpaceName)){
                string reason=s.TooLarge?"超限 · ":review?"复核 · ":"";
                r.Cells[7].Value=reason+s.SpaceName;
            }
            r.Cells[7].ToolTipText=s.SpaceName+"   "+s.Box.Label+"   "+s.Box.Layer;
            r.Cells[7].Style.ForeColor=r.Cells[7].Style.SelectionForeColor=s.TooLarge?Color.Firebrick:review?Tangerine:Muted;
            if(Plan.Framed){
                var t=s.Stamp;
                bool missing=!s.CustomTitle&&t.Missing.Length>0;
                string rule=Plan.TitleRule.Length==0?t.Profile.Pattern:Plan.TitleRule;
                r.Cells[2].ToolTipText=s.Title+"\n规则  "+rule+"   双击改名，清空恢复按规则命名";
                r.Cells[7].Value=s.TooLarge?"比例超限":missing?"缺"+t.Missing:t.Warning.Length>0?"请核对":
                    s.CustomTitle?"手动命名":s.PaperChosen?"手选纸型":t.Profile.Name;
                r.Cells[7].ToolTipText=t.Profile.Name+"   "+s.SpaceName+"   "+r.Cells[6].Value+"\n"+t.Warning;
                r.Cells[7].Style.ForeColor=r.Cells[7].Style.SelectionForeColor=s.TooLarge||missing?Color.Firebrick:t.Warning.Length>0?Tangerine:Muted;
                for(int j=0;j<6;j++){
                    var cell=r.Cells[8+j];
                    cell.Value=t.Values[j];
                    cell.ToolTipText=t.Values[j]+"\n双击修改本批"+TitleNames.Labels[j]+"，不写回图纸";
                    cell.Style.BackColor=cell.Style.SelectionBackColor=missing&&t.Missing.Contains(TitleNames.Labels[j])?Color.MistyRose:Color.Empty;
                }
            }
        }
        internal void Reload(int index){
            Hover(-1,-1);loading=true;grid.SuspendLayout();
            try{
                grid.Rows.Clear();
                if(Items.Count>0){
                    grid.Rows.Add(Items.Count);
                    for(int i=0;i<Items.Count;i++)FillRow(i);
                    grid.CurrentCell=grid.Rows[Math.Min(Math.Max(index,0),Items.Count-1)].Cells[0];
                }
                UpdateStatus();
            }finally{grid.ResumeLayout();loading=false;}
            if(UpdateDrawing!=null)UpdateDrawing(Items);
        }
        void UpdateStatus(){
            int conflicts=Items.FindAll(s=>s.TooLarge).Count;
            int review=Items.FindAll(s=>s.ReviewPaper).Count;
            count.Text="待打印   "+Items.Count+" / "+Plan.Total+"   张";
            undo.Enabled=Plan.CanUndo;go.Enabled=Items.Count>0&&conflicts==0;pick.Enabled=Items.Count>0;
            pick.Enabled=Items.Exists(s=>!s.OtherSpace);
            note.ForeColor=conflicts>0?Color.Firebrick:review>0?Tangerine:Muted;
            string filtered=Plan.ExcludedByArea>0?"   面积过滤 "+Plan.ExcludedByArea+" 张。":"";
            string skipped=Plan.ExcludedByScale>0?"最低比例 1:"+Plan.MinimumScaleDenominator.ToString("0.###",CultureInfo.InvariantCulture)+
                " 已隐藏 "+Plan.ExcludedByScale+" 张，可在「比例、过滤」中调整。  ":"";
            if(Plan.Margin>0)filtered+="   周边至少留白 "+Plan.Margin.ToString("0.#")+" mm。";
            bool rounded=Items.Exists(s=>s.ScaleText!=s.ActualScaleText);
            if(Plan.Framed&&Items.Count>0&&conflicts==0){
                string problem=Plan.TitleProblem();
                int warnings=Items.FindAll(s=>s.Stamp.Warning.Length>0).Count;
                go.Enabled=problem.Length==0;
                note.ForeColor=!go.Enabled?Color.Firebrick:warnings>0?Tangerine:Muted;
                note.Text=!go.Enabled?problem:(warnings>0?warnings+" 张图签需核对，悬停备注查看原因。  ":"")+
                    "双击图签字段可更新文件名，手动改名后清空可恢复规则。修改仅用于本批。"+filtered;
                return;
            }
            note.Text=skipped+(conflicts>0?conflicts+" 张超出纸张范围，请调整纸型或打印比例。":
              rounded?(review>0?review+" 张需核对纸型。":"")+"比例取整显示，悬停查看实际出图比例。":
              review>0?review+" 张需要核对纸型。可逐行选择纸张，自动比例会同步更新。":
              Items.Count==0?"没有待打印图纸，可撤销删除或调整过滤比例。":
                Plan.ExcludedByScale>0?"":
              Items.Exists(s=>s.OtherSpace)?"跨空间出图。红框仅显示当前空间，其他布局可点击眼睛预览。":
              "悬停定位图框，点击眼睛预览。点击删除列或按 Del 移除本张，Ctrl+Z 可撤销。")+filtered;
        }
        void Options(object sender,EventArgs args){ShowOptions(sender==naming);}
        internal void ShowOptions(bool names){
            grid.EndEdit();
            if(Plan.Framed&&names){
                using(var d=new TitleOrderForm(Plan,ui.Value)){
                    if(d.ShowDialog(this)==DialogResult.OK){
                        for(int j=4;j<6;j++)if(Plan.TitleRule.IndexOf(TitleNames.Tokens[j])>=0)grid.Columns[8+j].Visible=true;
                        Reload(0);
                    }
                }
                return;
            }
            using(var d=new BatchOptions(Plan,names,ui.Value,preferences)){
                if(d.ShowDialog(this)==DialogResult.OK)Reload(0);
            }
        }
        internal void PrepareOutput(OutputApproval selected=null){
            grid.EndEdit();
            string problem=Plan.TitleProblem();
            if(problem.Length>0)throw new InvalidOperationException(problem);
            if(Items.Exists(s=>s.TooLarge))throw new InvalidOperationException("请调整超限纸张的比例。");
            Destination=selected==null?BatchPlan.CheckOutput(Items,folder,merged.Text,Single,Keep):
                OutputApproval.Bind(Items,Single?folder:Path.Combine(folder,merged.Text),Keep,Single,selected).Target;
        }
        internal void ChooseOutput(PdfSaveDialog picker){
            grid.EndEdit();
            string problem=Plan.TitleProblem();
            if(problem.Length>0)throw new InvalidOperationException(problem);
            if(Items.Exists(s=>s.TooLarge))throw new InvalidOperationException("请调整超限纸张的比例。");
            var selected=picker.Choose(this,Plan,folder,merged.Text,Keep,Single);
            if(selected==null||IsDisposed||Disposing)return;
            if(!Single){
                ShowFolder(Path.GetDirectoryName(selected.Target));
                merged.Text=Path.GetFileName(selected.Target);
            }else{
                ShowFolder(selected.Target);
                if(Items.Count==1){
                    string title=Path.GetFileNameWithoutExtension(selected.Pages[0]);
                    if(title.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))title+=".pdf";
                    if(title!=Items[0].Title){Plan.Edit(0,title);Reload(0);}
                }
            }
            PrepareOutput(selected);
            // The session takes a snapshot synchronously, before the CAD
            // command is queued. A failed send, retry or cancel cannot reuse it.
            Approval=selected;
            try{Submit(DialogResult.OK);}
            finally{Approval=null;}
        }
        void Save(object sender,EventArgs args){
            try{
                grid.EndEdit();
                if(!Plan.Framed&&Items.Exists(s=>!s.Certain&&!s.PaperChosen&&!s.MatchedFixed)&&MessageBox.Show(this,
                    "有图框未匹配到标准尺寸。继续会使用表中显示的纸张和比例，可能缩放图面。继续打印？",
                    "核对纸型",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                ChooseOutput(Saver);
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"请核对出图设置");}
        }
        protected override void Dispose(bool disposing){
            ready=false;
            base.Dispose(disposing);
            if(disposing&&strong!=null){strong.Dispose();heading.Dispose();bodyFont.Dispose();}
        }
    }
}