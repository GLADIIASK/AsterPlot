using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AsterPlot
{
    // One system-DPI scaling pass, including native controls. Small displays
    // get a scrollable surface instead of overlapping controls.
    internal abstract class TitleDialog : Form
    {
        protected readonly UiDpi ui;
        protected readonly Panel surface = new Panel();
        protected readonly Font body, bold, heading;
        protected readonly Label detail;
        protected readonly ToolTip tips = new ToolTip();
        protected static readonly string[] FieldNames = {"图号","版次","图名","日期","信息 1","信息 2","图幅"};
        protected static readonly Color Mint = Color.FromArgb(223,244,241);

        protected TitleDialog(string title,int width,int height,int dpi)
        {
            SuspendLayout();
            Text="星绘  ·  "+title;
            AutoScaleMode=AutoScaleMode.None;
            ui=new UiDpi(dpi);
            Font=body=ui.Face(9.5F,FontStyle.Regular);
            bold=new Font(body,FontStyle.Bold);
            heading=ui.Face(12F,FontStyle.Bold);
            ForeColor=Review.Ink;
            BackColor=surface.BackColor=Color.White;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            AutoScroll=true;
            surface.Size=ui.SizeOf(width,height);
            Controls.Add(surface);
            ClientSize=surface.Size;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            var band=Review.Put(surface,new Panel{BackColor=Review.Ink},0,0,width,52);
            var brand=Review.LabelAt(band,"星绘   /   "+title,20,0,292,52);
            brand.Font=heading;
            brand.ForeColor=Color.White;
            detail=Review.LabelAt(band,"",320,0,width-341,52);
            detail.ForeColor=Color.FromArgb(209,227,235);
            detail.TextAlign=ContentAlignment.MiddleRight;
            ui.Place(brand);
            ui.Place(detail);
            tips.ShowAlways=true;
        }

        protected void Finish()
        {
            foreach(Control c in surface.Controls)ui.Place(c);
            ResumeLayout(true);
        }
        protected Label Caption(string s,int x,int y,int w)
        {
            var l=Review.LabelAt(surface,s,x,y,w,26);
            l.Font=bold;
            return l;
        }
        protected Label Subtle(string s,int x,int y,int w,int h)
        {
            var l=Review.LabelAt(surface,s,x,y,w,h);
            l.ForeColor=Review.Muted;
            return l;
        }
        protected void Rule(int x,int y,int w,int h)
        {
            Review.Put(surface,new Panel{BackColor=Review.Edge},x,y,w,h);
        }
        protected Button ButtonAt(string label,int x,int y,int w,EventHandler click)
        {
            return Review.Btn(surface,label,x,y,w,click);
        }
        protected bool Confirm(string message,string caption)
        {
            return MessageBox.Show(this,message,caption,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        protected void Warn(Exception ex)
        {
            MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing){
                tips.Dispose();
                heading.Dispose();bold.Dispose();body.Dispose();
            }
        }
    }

    internal sealed class TitleLibraryForm : TitleDialog
    {
        const string Filter="星绘图框库 (*.xml)|*.xml";
        readonly List<TitleProfile> profiles;
        readonly DataGridView grid;
        readonly Label note;
        readonly Button edit,remove,export,print;
        internal TitleProfile Target;
        internal TitleLibraryForm(List<TitleProfile> profiles,int dpi)
            :base("图框信息库",914,484,dpi)
        {
            this.profiles=profiles;
            ButtonAt("录入新图框",20,68,116,delegate{DialogResult=DialogResult.Yes;}).ForeColor=Review.Accent;
            edit=ButtonAt("编辑",146,68,80,delegate{Edit();});
            remove=ButtonAt("删除",236,68,80,delegate{Delete();});
            ButtonAt("导入设置",683,68,100,delegate{Import();});
            export=ButtonAt("导出设置",793,68,100,delegate{Export();});
            grid=Review.Put(surface,new DataGridView{
                AutoGenerateColumns=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
                AllowUserToOrderColumns=false,AllowUserToResizeRows=false,ReadOnly=true,
                RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor=Color.White,BorderStyle=BorderStyle.None,EnableHeadersVisualStyles=false,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,GridColor=Review.Edge,
                ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None
            },20,115,874,280);
            grid.ColumnHeadersHeight=ui.Px(35);
            grid.RowTemplate.Height=ui.Px(34);
            var normal=grid.DefaultCellStyle;
            normal.BackColor=Color.White;
            normal.ForeColor=Review.Ink;
            normal.SelectionBackColor=Mint;
            normal.SelectionForeColor=Review.Ink;
            normal.Alignment=DataGridViewContentAlignment.MiddleCenter;
            normal.WrapMode=DataGridViewTriState.False;
            grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(247,250,251);
            var header=grid.ColumnHeadersDefaultCellStyle;
            header.Alignment=DataGridViewContentAlignment.MiddleCenter;
            header.BackColor=header.SelectionBackColor=Color.FromArgb(224,234,239);
            header.ForeColor=header.SelectionForeColor=Review.Ink;
            header.WrapMode=DataGridViewTriState.False;
            AddColumn("图框块名",147,true);
            AddColumn("纸张",99,false);
            AddColumn("优先级",66,false);
            AddColumn("文件命名规则",197,true);
            for(int i=0;i<6;i++)AddColumn(FieldNames[i],55,false);
            grid.Columns[3].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            grid.CellDoubleClick+=delegate(object sender,DataGridViewCellEventArgs args){if(args.RowIndex>=0)Edit();};
            grid.SelectionChanged+=delegate{UpdateControls();};
            grid.KeyDown+=delegate(object sender,KeyEventArgs args){
                if(args.KeyCode==Keys.Delete||args.KeyCode==Keys.Enter){
                    args.SuppressKeyPress=true;
                    if(args.KeyCode==Keys.Delete)Delete();else Edit();
                }
            };
            Rule(20,397,874,1);
            note=Subtle("",20,417,603,47);
            CancelButton=ButtonAt("关闭",636,427,96,delegate{DialogResult=DialogResult.Cancel;});
            print=ButtonAt("图框型批打印",744,427,149,delegate{DialogResult=DialogResult.OK;});
            Review.Primary(print);
            Finish();
            Reload(null);
        }

        void AddColumn(string text,int width,bool left)
        {
            var c=new DataGridViewTextBoxColumn{HeaderText=text,Width=ui.Px(width),MinimumWidth=ui.Px(width-8),
                SortMode=DataGridViewColumnSortMode.NotSortable};
            if(left){
                c.DefaultCellStyle.Alignment=c.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleLeft;
                c.DefaultCellStyle.Padding=c.HeaderCell.Style.Padding=new Padding(ui.Px(8),0,0,0);
            }
            grid.Columns.Add(c);
        }
        TitleProfile Selection()
        {
            return grid.CurrentRow==null?null:grid.CurrentRow.Tag as TitleProfile;
        }
        void UpdateControls()
        {
            edit.Enabled=remove.Enabled=Selection()!=null;
        }
        void Reload(string message)
        {
            grid.Rows.Clear();
            foreach(var p in profiles){
                var values=new object[10];
                values[0]=p.Name;values[1]=Sheet.PaperName(p.Paper);
                values[2]=p.Priority;values[3]=p.Pattern;
                for(int k=0;k<6;k++)values[k+4]=p.Zones[k]==null?"—":"已选";
                var row=grid.Rows[grid.Rows.Add(values)];
                row.Tag=p;
                for(int k=0;k<6;k++){
                    var cell=row.Cells[k+4];
                    cell.Style.ForeColor=cell.Style.SelectionForeColor=p.Zones[k]==null?Review.Muted:Review.Accent;
                    cell.ToolTipText=FieldNames[k]+(p.Zones[k]==null?"未框选，按属性读取":"已框选范围");
                }
            }
            UpdateControls();
            detail.Text="已录入   "+profiles.Count+"   种图框";
            print.Enabled=export.Enabled=profiles.Count>0;
            note.Text=message??(print.Enabled?"双击编辑图框。已选表示已指定文字范围，未选时按属性读取。":
                "先点「录入新图框」，再到 CAD 中点选一个图框块。也可以导入已有设置。");
        }
        void Edit()
        {
            Target=Selection();
            if(Target!=null)DialogResult=DialogResult.Retry;
        }
        void Commit(List<TitleProfile> next,string message)
        {
            TitleStore.Save(next,null);
            profiles.Clear();
            profiles.AddRange(next);
            Reload(message);
        }
        void Delete()
        {
            var current=Selection();
            if(current==null||!Confirm("从图框库删除「"+current.Name+"」？\n图纸中的图块和已输出的 PDF 会保留。","删除图框设置"))return;
            try{
                var next=new List<TitleProfile>(profiles);
                next.Remove(current);
                Commit(next,"已删除「"+current.Name+"」的设置。");
            }catch(Exception ex){Warn(ex);}
        }
        internal static List<TitleProfile> MergeProfiles(List<TitleProfile> sources,List<TitleProfile> imported,
            bool overwrite,out int conflicts)
        {
            var next=new List<TitleProfile>(sources);
            var byName=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<next.Count;i++)byName.Add(next[i].Name,i);
            conflicts=0;
            foreach(var p in imported){
                int index;
                if(byName.TryGetValue(p.Name,out index)){
                    conflicts++;
                    if(overwrite)next[index]=p;
                }
                else{byName.Add(p.Name,next.Count);next.Add(p);}
            }
            return next;
        }
        void Import()
        {
            using(var dialog=new OpenFileDialog{Title="导入星绘图框库",Filter=Filter,RestoreDirectory=true,CheckFileExists=true}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    var incoming=TitleStore.Load(dialog.FileName);
                    if(incoming.Count==0){note.Text="所选文件中没有图框设置。";return;}
                    int conflicts;
                    var next=MergeProfiles(profiles,incoming,false,out conflicts);
                    int added=next.Count-profiles.Count, replaced=0;
                    if(conflicts>0){
                        var answer=MessageBox.Show(this,"新增 "+added+" 种图框，另有 "+conflicts+" 种同名图框。是否覆盖同名设置？\n\n"+
                            "选「是」覆盖同名设置，选「否」只导入新增图框，选「取消」放弃本次导入。","确认导入",
                            MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
                        if(answer==DialogResult.Cancel)return;
                        if(answer==DialogResult.Yes){next=MergeProfiles(profiles,incoming,true,out conflicts);replaced=conflicts;}
                    }
                    else if(!Confirm("向图框库添加 "+added+" 种图框？原有设置会保留。","确认导入"))return;
                    if(added+replaced==0){note.Text="同名图框均已跳过，原有设置保留。";return;}
                    Commit(next,"已导入。新增 "+added+" 种，覆盖 "+replaced+" 种，跳过 "+(conflicts-replaced)+" 种。");
                }catch(Exception ex){Warn(ex);}
            }
        }
        void Export()
        {
            using(var dialog=new SaveFileDialog{Title="导出星绘图框库",DefaultExt="xml",Filter=Filter,
                AddExtension=true,RestoreDirectory=true,OverwritePrompt=true,FileName="星绘图框库.xml"}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    if(!String.Equals(Path.GetExtension(dialog.FileName),".xml",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请选择 XML 文件名。");
                    TitleStore.Save(profiles,dialog.FileName);
                    note.Text="已导出 "+profiles.Count+" 种图框。  "+dialog.FileName;
                    tips.SetToolTip(note,dialog.FileName);
                }catch(Exception ex){Warn(ex);}
            }
        }
    }

    internal sealed class TitleEditorForm : TitleDialog
    {
        readonly TitleProfile draft;
        readonly TitleRect originalBounds;
        readonly ComboBox paper,copyFrom;
        readonly NumericUpDown priority;
        readonly TextBox pattern;
        readonly Label preview,printState;
        readonly Label[] zones=new Label[6];
        readonly Button[] pick=new Button[6],clear=new Button[6];
        readonly List<TitleProfile> templates=new List<TitleProfile>();
        internal int PickIndex=-1;
        static readonly string[] Sample={"01","A","三层平面布置图","2026.12","建筑","D楼"};

        internal TitleEditorForm(TitleProfile draft,List<TitleProfile> profiles,int dpi)
            :this(draft,profiles,dpi,null){}
        internal TitleEditorForm(TitleProfile draft,List<TitleProfile> profiles,int dpi,TitleRect originalBounds)
            :base("图框信息录入",842,498,dpi)
        {
            this.draft=draft;
            this.originalBounds=originalBounds;
            detail.Text="图框块    "+draft.Name;
            tips.SetToolTip(detail,draft.Name);
            Rule(412,74,1,332);
            Caption("对应纸张",22,68,210);
            Caption("排序优先级",264,68,132);
            var papers=Sheet.PaperNames();
            for(int i=0;i<5;i++)papers[i]+="   ("+Sheet.Width[i]+" × "+Sheet.Height[i]+" mm)";
            paper=Review.Combo(surface,papers,22,98,220);
            paper.SelectedIndex=draft.Paper;
            priority=Review.Put(surface,new NumericUpDown{Minimum=1,Maximum=9,Value=draft.Priority},264,98,126,29);
            tips.SetToolTip(priority,"1 最先打印，9 最后打印。");
            Caption("文件命名规则",22,145,160);
            var legend=Subtle("点击字段可插入",185,145,205,26);
            legend.TextAlign=ContentAlignment.MiddleRight;
            pattern=Review.Put(surface,new TextBox{Text=draft.Pattern,AccessibleName="文件命名规则"},22,175,368,29);
            pattern.SelectionStart=pattern.TextLength;
            for(int i=0;i<7;i++){
                int slot=i;
                string code="ABCDEFT"[slot].ToString();
                var token=ButtonAt(code+"  "+FieldNames[slot],22+(i%4)*94,217+(i/4)*39,86,
                    delegate{pattern.SelectedText=code;pattern.Focus();});
                token.ForeColor=Review.Accent;
                token.BackColor=Review.Pale;
                token.TabStop=false;
            }
            Subtle("连续输入两次代表字母本身，例如 AA 表示 A。",22,294,368,26);
            Caption("文件名示例",22,332,368);
            preview=Review.LabelAt(surface,"",22,361,368,41);
            preview.Padding=new Padding(ui.Px(9),0,ui.Px(7),0);
            pattern.TextChanged+=delegate{Preview();};
            paper.SelectedIndexChanged+=delegate{Preview();};
            Caption("图签文字范围",436,68,181);
            var hint=Subtle("未框选时按属性读取",620,68,199,26);
            hint.TextAlign=ContentAlignment.MiddleRight;
            for(int i=0;i<6;i++){
                int slot=i;
                int y=103+41*i;
                var token=Review.LabelAt(surface,"ABCDEF"[slot].ToString(),436,y,30,30);
                token.TextAlign=ContentAlignment.MiddleCenter;
                token.BackColor=Review.Pale;
                token.ForeColor=Review.Accent;
                token.Font=bold;
                Review.LabelAt(surface,FieldNames[i],477,y,82,30);
                zones[i]=Review.LabelAt(surface,"",562,y,92,30);
                pick[i]=ButtonAt("框选",664,y,77,delegate{Pick(slot);});
                clear[i]=ButtonAt("清除",751,y,68,delegate{draft.Zones[slot]=null;ShowState();});
                pick[i].AccessibleName="框选"+FieldNames[slot];
                tips.SetToolTip(pick[i],"框住"+FieldNames[slot]+"的全部行，避开相邻标签。按从上到下、每行从左到右读取。");
                clear[i].AccessibleName="清除"+FieldNames[slot]+"范围";
            }
            Rule(436,352,383,1);
            Caption("打印范围",436,368,108);
            printState=Review.LabelAt(surface,"",562,366,99,30);
            ButtonAt("调整",664,366,77,delegate{Pick(6);});
            var restore=ButtonAt("重置",751,366,68,delegate{
                if(this.originalBounds!=null){draft.Print=this.originalBounds.Clone();ShowState();}
            });
            restore.Enabled=originalBounds!=null;
            tips.SetToolTip(restore,restore.Enabled?"恢复到所选图块边界":"需要点选图框样本才能重置。");
            Rule(20,423,800,1);
            foreach(var p in profiles)
                if(!String.Equals(p.Name,draft.Name,StringComparison.OrdinalIgnoreCase))templates.Add(p);
            Subtle("从已有图框复制",22,445,121,30);
            copyFrom=Review.Put(surface,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,
                IntegralHeight=false,AccessibleName="来源图框"},147,445,189,30);
            foreach(var p in templates)copyFrom.Items.Add(p.Name);
            if(templates.Count>0)copyFrom.SelectedIndex=0;
            copyFrom.Enabled=templates.Count>0;
            ButtonAt("复制设置",346,445,96,CopyProfile).Enabled=templates.Count>0;
            CancelButton=ButtonAt("取消",597,445,92,delegate{DialogResult=DialogResult.Cancel;});
            var save=ButtonAt("保存图框",701,445,118,Save);
            Review.Primary(save);
            AcceptButton=save;
            Finish();
            ShowState();
            Preview();
        }
        void Preview()
        {
            try{
                string result=TitleNames.Render(pattern.Text,Sample,paper.SelectedIndex);
                preview.ForeColor=Review.Accent;preview.BackColor=Mint;
                preview.Text=String.IsNullOrEmpty(result)?"请输入命名规则":result+".pdf";
            }catch(Exception ex){
                preview.ForeColor=Review.Tangerine;preview.BackColor=Color.FromArgb(255,247,226);
                preview.Text=ex.Message;
            }
            tips.SetToolTip(preview,preview.Text);
        }
        static string RangeText(TitleRect rect)
        {
            if(rect==null)return "未框选，按图框属性读取。";
            return String.Format("图块本地坐标  ({0:0.###}, {1:0.###}) — ({2:0.###}, {3:0.###})",
                rect.X1,rect.Y1,rect.X2,rect.Y2);
        }
        void ShowState()
        {
            for(int i=0;i<6;i++){
                bool defined=draft.Zones[i]!=null;
                zones[i].Text=defined?"已框选":"按属性";
                zones[i].ForeColor=defined?Review.Accent:Review.Muted;
                pick[i].Text=defined?"重选":"框选";
                clear[i].Enabled=defined;
                tips.SetToolTip(zones[i],RangeText(draft.Zones[i]));
            }
            var r=draft.Print;
            bool initial=r!=null && originalBounds!=null && r.X1==originalBounds.X1 &&
                r.Y1==originalBounds.Y1 && r.X2==originalBounds.X2 && r.Y2==originalBounds.Y2;
            printState.Text=initial?"图块边界":r==null?"未设置":"已设置";
            printState.ForeColor=r==null?Review.Tangerine:Review.Accent;
            tips.SetToolTip(printState,RangeText(r));
        }
        void CopyProfile(object sender,EventArgs args)
        {
            if(copyFrom.SelectedIndex<0)return;
            var from=templates[copyFrom.SelectedIndex];
            if(!Confirm("从「"+from.Name+"」复制纸张、优先级、命名规则及六个文字范围？\n\n"+
                "保留当前图框的打印范围。不同图块的基点或尺寸可能不同，复制后请重新核对文字位置。","复制图框设置"))return;
            paper.SelectedIndex=from.Paper;
            priority.Value=from.Priority;
            pattern.Text=from.Pattern;
            pattern.SelectionStart=pattern.TextLength;
            for(int i=0;i<6;i++)draft.Zones[i]=from.Zones[i]==null?null:from.Zones[i].Clone();
            ShowState();
            Preview();
        }
        void UpdateDraft()
        {
            draft.Paper=paper.SelectedIndex;
            draft.Priority=(int)priority.Value;
            draft.Pattern=pattern.Text;
        }
        void Pick(int index)
        {
            UpdateDraft();
            PickIndex=index;
            DialogResult=DialogResult.Yes;
        }
        void Save(object sender,EventArgs args)
        {
            try{
                UpdateDraft();
                draft.Pattern=draft.Pattern.Trim();
                draft.Validate();
                DialogResult=DialogResult.OK;
            }catch(Exception ex){Warn(ex);pattern.Focus();}
        }
    }
    internal sealed class TitleOrderForm : TitleDialog
    {
        internal readonly ComboBox sort;
        internal readonly TextBox pattern;
        readonly BatchPlan plan;
        readonly Label example, issue;
        internal TitleOrderForm(BatchPlan batch,int dpi):base("命名、排序",660,385,dpi)
        {
            plan=batch;
            detail.Text="图框型    /    仅应用于本批";
            Caption("文件命名规则",20,67,270);
            Caption("同一优先级内排序",405,67,229);
            pattern=Review.Put(surface,new TextBox{Text=plan.TitleRule,MaxLength=251},20,99,363,29);
            var choices=new List<string>(BatchPlan.OrderNames);
            choices.Add("按图号");choices.Add("按图名");
            sort=Review.Combo(surface,choices.ToArray(),405,99,232);
            sort.SelectedIndex=plan.Order;
            Subtle("留空沿用各自图框库的规则。手动改过的文件名会保留。",20,132,617,26);
            Subtle("A 图号     B 版次     C 图名     D 日期     E 信息1     F 信息2     T 图幅",20,160,618,26);
            Subtle("示例   建施_A_C_T       同一代号连写两次可输出字母本身，例如 AA 输出 A。",20,187,618,26);
            Rule(20,222,617,1);
            example=Caption("",20,232,617);
            example.ForeColor=Review.Accent;
            issue=Subtle("",20,263,617,48);
            ButtonAt("按图框库",20,331,105,delegate{pattern.Clear();});
            CancelButton=ButtonAt("取消",427,331,95,delegate{DialogResult=DialogResult.Cancel;});
            Button confirm=ButtonAt("应用",535,331,102,Apply);
            Review.Primary(confirm);AcceptButton=confirm;
            pattern.TextChanged+=delegate{Preview();};
            Preview();Finish();
        }
        void Preview(){
            if(plan.Items.Count==0){example.Text="本批暂无可预览的图纸。";return;}
            Sheet sheet=plan.Items[0];
            string rule=pattern.Text.Trim();
            if(rule.Length==0)rule=sheet.Stamp.Profile.Pattern;
            string missing;
            string title=TitleNames.Render(rule,sheet.Stamp.Values,sheet.Paper,out missing);
            example.Text="规则预览    "+title+".pdf";
            tips.SetToolTip(example,example.Text);
            issue.ForeColor=missing.Length==0?Review.Muted:Review.Tangerine;
            issue.Text=missing.Length==0?"以当前首张图签为例。优先级数字小的图框排在前面。":
                "首张图签缺少"+missing+"。可在清单中补填，或调整命名规则。";
        }
        void Apply(object sender,EventArgs args){
            try{
                string rule=pattern.Text.Trim();
                if(rule.Length>0)TitleNames.Validate(rule);
                plan.TitleRule=rule;
                if(plan.Order!=sort.SelectedIndex||plan.Order>=BatchPlan.OrderNames.Length)plan.Sort(sort.SelectedIndex);
                else plan.Refresh();
                DialogResult=DialogResult.OK;
            }catch(Exception ex){Warn(ex);}
        }
    }
}
