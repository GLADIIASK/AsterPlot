using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.Windows;
using CadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace AsterPlot
{
    // Use host-owned, in-memory UI collections only. Do not load a CUI,
    // change the workspace, show a hidden ribbon or force a tab switch.
    internal static class CadEntry
    {
        private static bool installed, pending;

        private static void Warn(Exception error)
        {
            try
            {
                Document doc = CadApp.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.Editor.WriteMessage("\n星绘 | 顶部入口不可用时可输入 XDY（通用型）、XDYK（图框型）或 XDYLIB（图框信息库）。" + error.Message);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        internal static void Install()
        {
            if (installed) return;
            installed = true;
            try
            {
                CadApp.SystemVariableChanged += OnChange;
                Schedule();
            }
            catch (Exception ex) { Uninstall(); Warn(ex); }
        }

        private static void OnChange(object sender, SystemVariableChangedEventArgs args)
        {
            if (String.Equals(args.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(args.Name, "RIBBONSTATE", StringComparison.OrdinalIgnoreCase))
                Schedule();
        }

        private static void Schedule()
        {
            if (!installed || pending) return;
            CadApp.Idle += OnIdle;
            pending = true;
        }

        private static void OnIdle(object sender, EventArgs args)
        {
            CadApp.Idle -= OnIdle;
            pending = false;
            if (!installed) return;
            try { Ui.AttachRibbon(); } catch (Exception ex) { Warn(ex); }
            try { Ui.AttachMenu(); } catch (Exception ex) { Warn(ex); }
            try { Ui.WaitForMissingSurface(); } catch (Exception ex) { Warn(ex); }
        }

        internal static void Uninstall()
        {
            if (!installed) return;
            installed = false;
            try { CadApp.SystemVariableChanged -= OnChange; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            try { if (pending) CadApp.Idle -= OnIdle; } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            pending = false;
            try { Ui.StopWaiting(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            try { Ui.RemoveRibbon(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            try { Ui.RemoveMenu(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        private sealed class ActionButton : ICommand
        {
            private readonly string command;
            internal ActionButton(string command) { this.command = command; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) { return installed; }
            public void Execute(object parameter)
            {
                if (!installed) return;
                try
                {
                    Document doc = CadApp.DocumentManager.MdiActiveDocument;
                    if (doc == null) return;
                    if (!String.IsNullOrEmpty(doc.CommandInProgress))
                    {
                        doc.Editor.WriteMessage("\n星绘 | 请先结束当前命令，再执行 " + command + "。");
                        return;
                    }
                    doc.SendStringToExecute(command + " ", true, false, true);
                }
                catch (Exception ex) { Warn(ex); }
            }
        }

        // Keep WPF / AdWindows out of Initialize and command execution paths.
        private static class Ui
        {
            private const string Id = "ASTERPLOT_SM_PRINT";
            private static readonly string[] Commands = { "XDY", "XDYK", "XDYLIB", "XDYT", "XDYS", "XDYW", "XDYCS" };
            private static readonly string[] Labels = { "通用型批打印", "图框型批打印", "图框信息库", "同款图框", "手选图框", "逐张框取", "样图自检" };
            private static readonly string[] Tips = {
                "框选打印区域，批量输出 PDF", "读取图签信息，按图框规则命名并出图",
                "录入图框、指定图签位置和文件命名规则", "选一个图框，查找同款图框",
                "直接选择需要打印的图框对象", "按顺序指定每张图的对角点", "打开随包 DXF 样图并测试 PDF 输出"
            };
            private static readonly string[] Symbols = {
                "M8,16 L13,21 23,11",
                "M8,10 L24,10 24,22 8,22 Z M14,22 L14,17 24,17 M19,17 L19,22",
                "M9,9 L9,23 M14,9 L14,23 M18,10 L23,22 M8,23 L24,23",
                "M9,10 L19,10 19,19 9,19 Z M13,22 L23,22 23,13",
                "M11,9 L11,23 15,19 19,24 M11,9 L22,16 17,17",
                "M9,14 L9,10 13,10 M19,10 L23,10 23,14 M9,18 L9,22 13,22 M19,22 L23,22 23,18",
                "M19,14 A5,5 0 1 1 9,14 A5,5 0 1 1 19,14 M18,18 L23,23"
            };
            private static RibbonControl ribbon;
            private static RibbonTab tab;
            private static ApplicationMenu menu;
            private static RibbonItemCollection menuItems;
            private static ApplicationMenuItem root;
            private static bool waiting;

            // NETLOAD may precede construction of the ribbon or the application
            // menu. Wait for a host notification, never spin on Application.Idle.
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void WaitForMissingSurface()
            {
                if (!installed || (ComponentManager.Ribbon != null && ComponentManager.ApplicationMenu != null))
                {
                    StopWaiting();
                    return;
                }
                if (waiting) return;
                ComponentManager.ItemInitialized += OnItemInitialized;
                waiting = true;
            }

            private static void OnItemInitialized(object sender, RibbonItemEventArgs args)
            {
                // Rebuilding a workspace can initialize hundreds of items. Recheck
                // both surfaces once, outside the collection change notification.
                try { StopWaiting(); Schedule(); }
                catch (Exception ex) { Warn(ex); }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void StopWaiting()
            {
                if (!waiting) return;
                ComponentManager.ItemInitialized -= OnItemInitialized;
                waiting = false;
            }

            private static ImageSource Icon(int i)
            {
                var group = new DrawingGroup();
                using (DrawingContext dc = group.Open())
                {
                    dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
                    dc.DrawRoundedRectangle(Brushes.White, new Pen(Brushes.SteelBlue, 2),
                        new Rect(4, 3, 24, 26), 3, 3);
                    dc.DrawGeometry(null, new Pen(i < 2 ? Brushes.DarkCyan : Brushes.MidnightBlue, 2.5),
                        Geometry.Parse(Symbols[i]));
                }
                var image = new DrawingImage(group);
                image.Freeze();
                return image;
            }

            private static void Configure(RibbonCommandItem item, int i, bool onRibbon)
            {
                item.Id = Id + (onRibbon ? "_R_" : "_M_") + Commands[i];
                item.Text = Labels[i] + (onRibbon ? "" : "   " + Commands[i]);
                item.ShowText = item.ShowImage = true;
                item.Image = item.LargeImage = Icon(i);
                item.ToolTip = Tips[i] + " (" + Commands[i] + ")";
                item.AllowInToolBar = false;
                item.CommandHandler = new ActionButton(Commands[i]);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void AttachRibbon()
            {
                RibbonControl current = ComponentManager.Ribbon;
                if (current == null) return;
                if (current != ribbon) RemoveRibbon();
                foreach (RibbonTab existing in current.Tabs) if (existing.Id == Id) return;
                var next = new RibbonTab { Title = "星绘", Id = Id, IsVisible = true };
                RibbonPanelSource panel = null;
                for (int i = 0; i < Commands.Length; i++)
                {
                    if (i == 0 || Commands[i] == "XDYT" || Commands[i] == "XDYCS")
                    {
                        panel = new RibbonPanelSource { Id = Id + "_GROUP_" + i,
                            Title = i == 0 ? "批打印到 PDF" : Commands[i] == "XDYT" ? "通用型选择方式" : "验证" };
                        next.Panels.Add(new RibbonPanel { Source = panel });
                    }
                    var button = new RibbonButton { Size = RibbonItemSize.Large, Orientation = Orientation.Vertical };
                    Configure(button, i, true);
                    panel.Items.Add(button);
                }
                current.Tabs.Add(next);
                ribbon = current;
                tab = next;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void RemoveRibbon()
            {
                if (tab != null && ribbon != null) ribbon.Tabs.Remove(tab);
                tab = null;
                ribbon = null;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void AttachMenu()
            {
                ApplicationMenu current = ComponentManager.ApplicationMenu;
                if (current == null || current == menu) return;
                RemoveMenu();
                menu = current;
                menu.Opening += MenuOpening;
            }

            // AutoCAD may rebuild its application menu when the workspace changes.
            private static void MenuOpening(object sender, EventArgs args)
            {
                try
                {
                    if (!installed || menu == null || menu.MenuContent == null) return;
                    var items = menu.MenuContent.Items;
                    if (items == null) return;
                    foreach (RibbonItem item in items) if (item.Id == Id + "_MENU") return;
                    var entry = new ApplicationMenuItem { Id = Id + "_MENU", Text = "星绘批打印",
                        ShowText = true, ShowImage = true, Image = Icon(0), LargeImage = Icon(0) };
                    for (int i = 0; i < Commands.Length; i++)
                    {
                        var child = new ApplicationMenuItem();
                        Configure(child, i, false);
                        entry.Items.Add(child);
                    }
                    if (menuItems != null && root != null) menuItems.Remove(root);
                    items.Add(entry);
                    menuItems = items;
                    root = entry;
                }
                catch (Exception ex) { Warn(ex); }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void RemoveMenu()
            {
                if (menu != null) menu.Opening -= MenuOpening;
                if (menuItems != null && root != null) menuItems.Remove(root);
                menu = null;
                root = null;
                menuItems = null;
            }
        }
    }
}
