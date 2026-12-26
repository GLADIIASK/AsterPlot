using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace AsterPlot
{
    internal sealed class BatchOptions:Form
    {
        readonly BatchPlan plan;
        readonly bool naming;
        readonly FilterPreferences preferences;
        readonly decimal initialMinimum;
        internal readonly NumericUpDown minimum;
        internal readonly Label scaleSample;
        internal readonly TextBox prefix,suffix;
        internal readonly NumericUpDown start,digits,units,percent,margin;
        internal readonly ComboBox order;
        readonly Label preview;
        internal readonly CheckBox roundScale;
        readonly Panel chart, surface=new Panel();
        readonly UiDpi ui;
        readonly Font bodyFont;
        NumericUpDown Num(int x,int y,int w,decimal min,decimal max,decimal value,int digits){
            return Review.Put(surface,new NumericUpDown{Minimum=min,Maximum=max,DecimalPlaces=digits,Value=value},x,y,w,28);
        }
        internal BatchOptions(BatchPlan p,bool names):this(p,names,UiDpi.ScreenDpi()){}
        internal BatchOptions(BatchPlan p,bool names,int dpi):this(p,names,dpi,null){}
        internal BatchOptions(BatchPlan p,bool names,int dpi,FilterPreferences prefs){
            bool framed=p!=null&&p.Framed;
            preferences=framed?null:prefs;
            SuspendLayout();plan=p;naming=names;
            AutoScaleMode=AutoScaleMode.None;ui=new UiDpi(dpi);
            Font=bodyFont=ui.Face(9.5F,FontStyle.Regular);ForeColor=Review.Ink;BackColor=Color.White;
            Text=naming?"文件命名与排序":p==null?"星绘  ·  小图框过滤设置":"打印比例与图纸过滤";
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            int width=naming?736:532, height=naming?335:p==null?196:framed?254:461;
            AutoScroll=true;surface.Size=ui.SizeOf(width,height);
            Controls.Add(surface);
            ClientSize=surface.Size;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            if(naming){
                Review.LabelAt(surface,"前缀",20,16,180,24);
                Review.LabelAt(surface,"起始编号",202,16,90,24);
                Review.LabelAt(surface,"后缀",294,16,95,24);
                Review.LabelAt(surface,"编号位数",408,16,80,24);
                prefix=Review.Put(surface,new TextBox{Text=p.Names.Prefix},20,47,172,26);
                start=Num(202,47,82,0,99999999,p.Names.Start,0);
                suffix=Review.Put(surface,new TextBox{Text=p.Names.Suffix},294,47,104,26);
                digits=Num(408,47,68,1,8,p.Names.Digits,0);
                Review.LabelAt(surface,"排序方式",500,16,207,24);
                order=Review.Combo(surface,BatchPlan.OrderNames,500,47,215);order.SelectedIndex=p.Order;
                chart=Review.Put(surface,new Panel{BackColor=Review.Ink},500,91,215,168);
                chart.Paint+=Chart;
                preview=Review.LabelAt(surface,"",20,89,458,137);preview.ForeColor=Review.Accent;
                Review.LabelAt(surface,"自动编号按当前页序生成，已手改的文件名会保留。",20,230,463,32).ForeColor=Review.Muted;
                prefix.TextChanged+=UpdateSample;suffix.TextChanged+=UpdateSample;
                digits.ValueChanged+=UpdateSample;start.ValueChanged+=UpdateSample;
                order.SelectedIndexChanged+=delegate{chart.Invalidate();};
            }else{
                if(!framed){
                    initialMinimum=(decimal)(p!=null?p.MinimumScaleDenominator:prefs.Load());
                    Review.LabelAt(surface,"模型图框最低识别比例",20,14,180,32).ForeColor=Review.Ink;
                    Review.LabelAt(surface,"1 :",201,14,36,32);
                    minimum=Num(238,16,125,0,FilterPreferences.Maximum,initialMinimum,3);
                    minimum.DecimalPlaces=initialMinimum==Decimal.Truncate(initialMinimum)?0:3;
                    minimum.Enter+=delegate{minimum.Select(0,minimum.Text.Length);};
                    minimum.ValueChanged+=delegate{minimum.DecimalPlaces=minimum.Value==Decimal.Truncate(minimum.Value)?0:3;};
                    minimum.ValueChanged+=UpdateSample;
                    Review.Btn(surface,"恢复默认",378,14,126,delegate{minimum.Value=(decimal)BatchPlan.DefaultMinimum;});
                    scaleSample=Review.LabelAt(surface,"",20,52,494,27);scaleSample.ForeColor=Review.Accent;
                    Review.LabelAt(surface,"只过滤通用型自动识别的模型图框，布局和手选不受影响。",20,79,494,25).ForeColor=Review.Muted;
                    Review.LabelAt(surface,"设为 0 关闭。点确定后记住最低比例，下次打开仍然生效。",20,104,494,25).ForeColor=Review.Muted;
                }
                if(p!=null){
                    if(!framed){
                        Review.Put(surface,new Panel{BackColor=Review.Edge},20,137,484,1);
                        Review.LabelAt(surface,"本批默认比例",20,148,126,32);
                        Review.LabelAt(surface,"1 mm =",154,148,82,32);
                        units=Num(238,150,125,0.001M,1000000,(decimal)p.Units,3);
                        Review.LabelAt(surface,"CAD 单位",377,148,120,32);
                        Review.LabelAt(surface,"未匹配到常用比例时使用，装不下时标记为适合纸张。",20,184,493,25).ForeColor=Review.Muted;
                    }
                    int shift=framed?207:0;
                    Review.LabelAt(surface,"过滤面积小于最大图框的",20,221-shift,206,32);
                    percent=Num(238,223-shift,125,0,100,(decimal)p.Filter,2);
                    Review.LabelAt(surface,"%  的图框",377,221-shift,120,32);
                    preview=Review.LabelAt(surface,"",20,257-shift,493,26);preview.ForeColor=Review.Muted;
                    percent.ValueChanged+=UpdateSample;
                    Review.LabelAt(surface,"周边最小留白",20,295-shift,182,32);
                    margin=Num(238,297-shift,125,0,50,(decimal)p.Margin,1);
                    Review.LabelAt(surface,"mm",377,295-shift,102,32);
                    Review.LabelAt(surface,"留白大于 0 时，自动比例按留白后的可用尺寸重新计算。",20,331-shift,493,25).ForeColor=Review.Muted;
                    roundScale=Review.Put(surface,new CheckBox{Checked=plan.SnapStandard,
                        Text="本批自动比例取整显示，悬停查看实际出图比例"},20,368-shift,493,29);
                }
            }
            UpdateSample(null,EventArgs.Empty);
            int x=width-220,y=height-49;
            var cancel=Review.Btn(surface,"取消",x,y,93,delegate{DialogResult=DialogResult.Cancel;});
            var ok=Review.Btn(surface,"确定",x+108,y,93,Save);Review.Primary(ok);AcceptButton=ok;CancelButton=cancel;
            foreach(Control control in surface.Controls)ui.Place(control);
            ResumeLayout(true);
        }
        protected override void Dispose(bool disposing){
            base.Dispose(disposing);
            if(disposing&&bodyFont!=null)bodyFont.Dispose();
        }
        void UpdateSample(object sender,EventArgs args){
            if(naming){
                var rule=new BatchRules{Prefix=prefix.Text,Suffix=suffix.Text,Start=(int)start.Value,Digits=(int)digits.Value};
                int count=Math.Max(1,plan.Items.Count);
                string msg="文件名示例";
                for(int i=0;i<Math.Min(3,count);i++)msg+="\r\n"+rule.NameAt(i)+".pdf";
                if(count>3)msg+="\r\n…  "+rule.NameAt(count-1)+".pdf";
                preview.Text=msg;
            }else{
                if(minimum!=null){
                    string n=minimum.Value.ToString("0.###");
                    scaleSample.Text=minimum.Value==0?"最低比例过滤已关闭。":
                        minimum.Value==10?"隐藏 1:1、1:5 等小框，保留 1:10、1:50、1:100 等。":
                        "隐藏比例分母小于 "+n+" 的图框。";
                    if(plan!=null)scaleSample.Text+="  预计隐藏 "+plan.CountBelow((double)minimum.Value)+" 张。";
                }
                if(plan!=null){
                    preview.Text=percent.Value==0?"面积过滤已关闭。此项只影响本批，按各空间分别计算。":"只影响本批，设回 0% 可取消面积过滤。";
                }
            }
        }
        void Chart(object sender,PaintEventArgs args){
            var g=args.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int mode=order.SelectedIndex;
            if(mode==2){g.DrawString("按原始选择顺序",Font,Brushes.White,ui.Px(20),ui.Px(60));return;}
            bool col=mode==1||mode>=6,reverseX=mode==4||mode==5||mode==6||mode==8;
            bool reverseY=mode==3||mode==5||mode>=7;
            float w=chart.ClientSize.Width/3f,h=chart.ClientSize.Height/3f;
            var pos=new PointF[9];
            using(var pen=new Pen(Color.FromArgb(139,203,203),1.7f*ui.Value/96f))
            using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
            using(var green=new SolidBrush(Review.Accent)){
                for(int i=0;i<9;i++){
                    int x=col?i/3:i%3, y=col?i%3:i/3;
                    pos[i]=new PointF(((reverseX?2-x:x)+0.5f)*w,((reverseY?2-y:y)+0.5f)*h);
                }
                g.DrawLines(pen,pos);
                for(int i=0;i<9;i++){
                    float d=Math.Min(w,h)*0.56f;
                    g.FillEllipse(i==0?green:Brushes.White,pos[i].X-d/2,pos[i].Y-d/2,d,d);
                    g.DrawString((i+1).ToString(),Font,i==0?Brushes.White:Brushes.Black,pos[i],fmt);
                }
            }
        }
        void Save(object sender,EventArgs args){
            if(naming){
                plan.Names.Prefix=prefix.Text;plan.Names.Suffix=suffix.Text;
                plan.Names.Start=(int)start.Value;plan.Names.Digits=(int)digits.Value;
                if(order.SelectedIndex!=plan.Order)plan.Sort(order.SelectedIndex);
                else plan.Refresh();
            }else{
                if(preferences!=null&&minimum.Value!=initialMinimum){
                    try{preferences.Save(minimum.Value);}
                    catch(Exception ex){
                        if(plan==null){MessageBox.Show(this,"无法保存最低比例。\n"+ex.Message,"星绘");return;}
                        if(MessageBox.Show(this,"本机设置未能保存，是否仅对本批生效？\n"+ex.Message,
                            "星绘",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    }
                }
                if(plan!=null){
                    plan.SnapStandard=roundScale.Checked;
                    plan.Margin=(double)margin.Value;
                    if(!plan.Framed){
                        plan.Units=(double)units.Value;
                        plan.SetMinimumScale((double)minimum.Value);
                    }
                    plan.SetFilter((double)percent.Value);
                }
            }
            DialogResult=DialogResult.OK;
        }
    }
}