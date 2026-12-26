using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AsterPlot
{
    internal enum PrintStage { Preparing, Printing, Checking, Merging, Saving, Completed }

    // Each finished sheet and each finished publication stage advances the bar
    // once. No elapsed-time estimates. A failed last page cannot fill the bar.
    internal sealed class PrintStatus
    {
        internal readonly PrintStage Stage;
        internal readonly string Detail,Caption,CountText;
        internal readonly double Fraction;
        internal PrintStatus(PrintStage stage,int total,bool separate,int current,string detail){
            Stage=stage;Detail=detail??"";
            CountText=stage==PrintStage.Printing?current+" / "+total+" 张":"共 "+total+" 张";
            int steps=total+(separate?2:3),done;
            switch(stage){
                case PrintStage.Printing: Caption="正在打印";done=current-1;break;
                case PrintStage.Checking: Caption="校验图纸";done=total;break;
                case PrintStage.Merging: Caption="合并 PDF";done=total+1;break;
                case PrintStage.Saving: Caption="保存 PDF";done=steps-1;break;
                case PrintStage.Completed: Caption="打印完成";done=steps;break;
                default: Caption="准备打印";done=0;break;
            }
            Fraction=(double)done/steps;
        }
    }

    // Only immutable data crosses threads. No Autodesk calls, shared WinForms
    // controls, synchronous waits or message pumping on the CAD thread.
    internal sealed class PrintProgress:IDisposable
    {
        readonly int total;
        readonly bool separate;
        readonly string destination;
        readonly Stopwatch clock=Stopwatch.StartNew();
        volatile PrintStatus status;
        volatile bool stopped;

        internal PrintProgress(int count,bool pagesOnly,string target){
            total=count;separate=pagesOnly;
            destination=pagesOnly?"分图 PDF":Path.GetFileName(target);
            Stage(PrintStage.Preparing);
        }
        internal void Start(IntPtr host){
            if(host==IntPtr.Zero||total<=0)return;
            try{
                var thread=new Thread(new ThreadStart(delegate{Run(host);})){
                    IsBackground=true,Name="AsterPlot PDF progress"};
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }catch(Exception ex){Debug.WriteLine(ex);}
        }
        internal void Printing(int current,string name){
            status=new PrintStatus(PrintStage.Printing,total,separate,current,name);
        }
        internal void Stage(PrintStage stage){
            status=new PrintStatus(stage,total,separate,0,destination);
        }
        public void Dispose(){stopped=true;}
        void Run(IntPtr host){
            try{
                if(stopped)return;
                using(var window=new ProgressWindow()){
                    long finish=-1;
                    Pump(delegate{
                        bool closed=stopped;
                        PrintStatus snapshot=status;
                        long now=clock.ElapsedMilliseconds;
                        if(closed){
                            // Briefly show completion only on a window already on
                            // screen. A cancelled or failed job disappears at once.
                            if(snapshot.Stage!=PrintStage.Completed||!window.Visible)return false;
                            if(finish<0)finish=now+400;
                            if(now>=finish)return false;
                        }
                        return window.UpdateForHost(host,snapshot,now);
                    });
                }
            }catch(Exception ex){Debug.WriteLine(ex);}
        }
        internal static void Pump(Func<bool> tick){
            using(var context=new ApplicationContext())
            using(var timer=new System.Windows.Forms.Timer{Interval=80}){
                timer.Tick+=delegate{
                    try{if(tick())return;}
                    catch(Exception ex){Debug.WriteLine(ex);}
                    timer.Stop();
                    context.ExitThread();
                };
                if(!tick())return;
                timer.Start();
                Application.Run(context);
            }
        }
    }

    internal sealed class ProgressWindow:Form
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect {internal int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out NativeRect rect);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr handle);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr handle);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);
        static readonly Color Navy=Color.FromArgb(26,46,65),Mint=Color.FromArgb(78,223,197);
        static readonly Color Soft=Color.FromArgb(196,213,228);
        const int DesignWidth=364, DesignHeight=106;
        PrintStatus info;
        long elapsed;
        int dpi;
        Font heading,body,counter,clockFace;
        bool legacyDpi;

        internal ProgressWindow(){
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;ControlBox=false;ShowIcon=false;
            BackColor=Navy;DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw,true);
            // A layered, transparent-to-input window leaves clicks with CAD.
            Opacity=0.996;
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{
            get{
                var p=base.CreateParams;
                p.ExStyle|=0x08000000|0x80|0x20; // NOACTIVATE, TOOLWINDOW, TRANSPARENT
                return p;
            }
        }
        static int Scale(int dip,int resolution){return (int)Math.Round(dip*resolution/96.0);}
        int Px(int dip){return Scale(dip,dpi);}
        internal static Rectangle Placement(Rectangle host,Rectangle work,int resolution){
            var area=Rectangle.Intersect(host,work);
            int width=Scale(DesignWidth,resolution),height=Scale(DesignHeight,resolution);
            if(area.Width<width||area.Height<height)return Rectangle.Empty;
            int dx=Math.Min(Scale(20,resolution),area.Width-width);
            int dy=Math.Min(Scale(48,resolution),area.Height-height);
            return new Rectangle(area.Right-dx-width,area.Bottom-dy-height,width,height);
        }
        int Resolution(IntPtr host){
            if(!legacyDpi){
                try{uint value=GetDpiForWindow(host);if(value>0)return (int)value;}
                catch(EntryPointNotFoundException){legacyDpi=true;}
            }
            if(dpi>0)return dpi;
            using(var graphics=Graphics.FromHwnd(IntPtr.Zero))return (int)Math.Round(graphics.DpiX);
        }
        internal bool UpdateForHost(IntPtr host,PrintStatus snapshot,long now){
            if(IsDisposed||!IsWindow(host))return false;
            // Never attach the input queues by making the busy CAD window our
            // owner. Restrict visibility to the foreground drawing window.
            if(GetForegroundWindow()!=host||IsIconic(host)){
                if(Visible)Hide();
                return true;
            }
            NativeRect r;
            if(!GetWindowRect(host,out r))return false;
            int resolution=Resolution(host);
            var position=Placement(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),
                Screen.FromHandle(host).WorkingArea,resolution);
            if(position.IsEmpty){if(Visible)Hide();return true;}
            Display(snapshot,now,resolution);
            if(Bounds!=position)Bounds=position;
            if(!Visible){
                Show();
                // HWND_TOP without TOPMOST. Do not take keyboard focus.
                SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x13);
            }
            return true;
        }
        void ReleaseFonts(){
            foreach(var font in new[]{heading,body,counter,clockFace})if(font!=null)font.Dispose();
        }
        protected override void Dispose(bool disposing){
            if(disposing)ReleaseFonts();
            base.Dispose(disposing);
        }
        Font Face(string family,float size,FontStyle style){
            return new Font(family,size*dpi/96f,style,GraphicsUnit.Pixel);
        }
        internal void Display(PrintStatus snapshot,long now,int resolution){
            info=snapshot;elapsed=now;
            if(resolution!=dpi){
                dpi=resolution;
                ReleaseFonts();
                heading=Face("Microsoft YaHei UI",15,FontStyle.Bold);
                body=Face("Microsoft YaHei UI",13,FontStyle.Regular);
                counter=Face("Microsoft YaHei UI",14,FontStyle.Bold);
                clockFace=Face("Consolas",14,FontStyle.Regular);
                ClientSize=new Size(Px(DesignWidth),Px(DesignHeight));
                var old=Region;
                using(var path=RoundRect(0,0,ClientSize.Width,ClientSize.Height,Px(11)))Region=new Region(path);
                if(old!=null)old.Dispose();
            }
            Invalidate();
        }
        static GraphicsPath RoundRect(float x,float y,float w,float h,float radius){
            var path=new GraphicsPath();
            float d=2*radius;
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);
            path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        void Line(Graphics g,string value,Font font,Color color,int x,int y,int w,int height,bool right){
            var rect=new Rectangle(Px(x),Px(y),Px(w),Px(height));
            TextRenderer.DrawText(g,value,font,rect,color,TextFormatFlags.SingleLine|
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|
                TextFormatFlags.NoPadding|(right?TextFormatFlags.Right:TextFormatFlags.Left));
        }
        internal static string ElapsedLabel(long ms){
            var span=TimeSpan.FromMilliseconds(ms);
#if CAD2010
            return String.Format(CultureInfo.InvariantCulture,span.TotalHours>=1?"{0}:{1:00}:{2:00}":"{1:00}:{2:00}",
                (long)span.TotalHours,span.Minutes,span.Seconds);
#else
            return span.ToString(span.TotalHours>=1?@"h\:mm\:ss":@"mm\:ss",CultureInfo.InvariantCulture);
#endif
        }
        protected override void OnPaint(PaintEventArgs e){
            if(info==null)return;
            try{Draw(e.Graphics);}
            catch(Exception ex){Debug.WriteLine(ex);}
        }
        void Draw(Graphics g){
            g.Clear(Navy);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var edge=new Pen(Color.FromArgb(65,90,111),Math.Max(1,Px(1))))
            using(var outline=RoundRect(0.5f,0.5f,ClientSize.Width-1,ClientSize.Height-1,Px(11)))
                g.DrawPath(edge,outline);
            using(var pen=new Pen(Mint,1.65f*dpi/96f)){
                pen.LineJoin=LineJoin.Round;
                g.DrawLines(pen,new[]{new Point(Px(21),Px(21)),new Point(Px(21),Px(16)),
                    new Point(Px(33),Px(16)),new Point(Px(33),Px(21))});
                g.DrawLines(pen,new[]{new Point(Px(21),Px(30)),new Point(Px(18),Px(30)),
                    new Point(Px(18),Px(21)),new Point(Px(36),Px(21)),new Point(Px(36),Px(30)),
                    new Point(Px(33),Px(30))});
                g.DrawRectangle(pen,Px(21),Px(27),Px(12),Px(7));
                g.DrawLine(pen,Px(31),Px(24),Px(33),Px(24));
            }
            Line(g,"星绘",heading,Mint,45,11,40,27,false);
            using(var divider=new Pen(Color.FromArgb(76,102,122)))
                g.DrawLine(divider,Px(90),Px(17),Px(90),Px(33));
            Line(g,info.Caption,heading,Color.White,105,11,118,27,false);
            Line(g,info.CountText,counter,Color.White,220,11,126,27,true);
            float x=Px(18),w=ClientSize.Width-2*x,h=Px(7),y=Px(49);
            using(var track=RoundRect(x,y,w,h,h/2))
            using(var shade=new SolidBrush(Color.FromArgb(62,87,108)))
                g.FillPath(shade,track);
            float length=(float)(w*info.Fraction);
            if(length>0){
                using(var fill=RoundRect(x,y,Math.Max(h,length),h,h/2))
                using(var ink=new SolidBrush(Mint))g.FillPath(ink,fill);
            }
            // Pulse the leading edge while a page or an external merge is busy.
            // The position is determined exclusively by completed work.
            if(info.Stage!=PrintStage.Completed){
                float a=(float)((1+Math.Cos(elapsed*Math.PI/700.0))/2);
                float center=x+Math.Max(h/2,length-h/2),cy=y+h/2;
                float halo=h*(0.75f+0.45f*a);
                using(var glow=new SolidBrush(Color.FromArgb(25+(int)(45*a),Mint)))
                    g.FillEllipse(glow,center-halo,cy-halo,halo*2,halo*2);
                using(var dot=new SolidBrush(Color.FromArgb(160+(int)(95*a),Mint)))
                    g.FillEllipse(dot,center-h/2,y,h,h);
            }
            string stamp=ElapsedLabel(elapsed);
            int width=stamp.Length>5?76:53;
            Line(g,info.Detail,body,Soft,18,67,318-width,25,false);
            Line(g,stamp,clockFace,Soft,346-width,67,width,25,true);
        }
    }
}
