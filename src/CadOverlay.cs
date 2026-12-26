using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TransientManager = Autodesk.AutoCAD.GraphicsInterface.TransientManager;
using TransientDrawingMode = Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode;

namespace AsterPlot
{
    // Owned by the review part of one command. No DB append, command hooks or
    // system variable changes. Clear before starting any plot or preview.
    internal sealed class CadOverlay : IDisposable
    {
        private sealed class Mark
        {
            internal Frame Box;
            internal int Number;
            internal readonly List<Polyline> Parts = new List<Polyline>();
        }

        private readonly Document doc;
        private readonly IntegerCollection ports = new IntegerCollection();
        // Keep null slots for unchecked rows. Hover uses the grid index, whereas
        // the big red number is the actual one-based output page.
        private readonly List<Mark> rows = new List<Mark>();
        private TransientManager manager;
        private int hover = -1;
        private bool disabled, disposed;

        internal CadOverlay(Document doc) { this.doc = doc; }

        // Strokes on a 3 x 3 grid from lower left (0) to upper right (8).
        // Vector digits avoid dependencies on fonts, text styles and annotative scales.
        private static readonly string[] Digits = {
            "0682", "671", "685302", "6820 35", "635 82",
            "863520", "860253", "682", "0682 35", "536820"
        };

        private void Stroke(Mark mark, int color, double x, double y, double w,
                            double h, double width, string path, bool closed)
        {
            Polyline shape = new Polyline(path.Length);
            try
            {
                shape.SetDatabaseDefaults(doc.Database);
                shape.LinetypeId = doc.Database.ContinuousLinetype;
                shape.ColorIndex = color;
                for (int i = 0; i < path.Length; ++i)
                {
                    int point = path[i] - '0';
                    shape.AddVertexAt(i, new Point2d(x + (point % 3) * w / 2,
                        y + (point / 3) * h / 2), 0, width, width);
                }
                shape.Closed = closed;
                if (!manager.AddTransient(shape, TransientDrawingMode.DirectShortTerm, 128, ports))
                    throw new InvalidOperationException("CAD 未接受临时标记。");
                mark.Parts.Add(shape);
            }
            catch
            {
                shape.Dispose();
                throw;
            }
        }

        private void Draw(Mark mark, int color)
        {
            Frame b = mark.Box;
            Stroke(mark, color, b.X1, b.Y1, b.W, b.H, Math.Min(b.W, b.H) * 0.007, "0682", true);
            string text = mark.Number.ToString(CultureInfo.InvariantCulture);
            double span = text.Length * 0.78 - 0.20;
            double height = Math.Min(b.H * 0.55, b.W * 0.76 / span);
            double x = b.X1 + (b.W - height * span) / 2;
            double y = b.Y1 + (b.H - height) / 2;
            foreach (char c in text)
            {
                foreach (string path in Digits[c - '0'].Split(' '))
                    Stroke(mark, color, x, y, 0.58 * height, height,
                        height * 0.065, path, path == "0682");
                x += height * 0.78;
            }
        }

        // Never call EraseTransients: other installed tools may use the same mode.
        private void Release(Mark mark)
        {
            if (mark == null) return;
            foreach (Polyline part in mark.Parts)
            {
                try { manager.EraseTransient(part, ports); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                try { part.Dispose(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            mark.Parts.Clear();
        }

        private void Disable(Exception error)
        {
            disabled = true;
            Clear();
            try { doc.Editor.WriteMessage("\n星绘 | 临时编号不可用，仍可使用列表选图。" + error.Message); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        internal void Update(List<Sheet> items)
        {
            if (disposed || disabled) return;
            if (items == null || items.Count == 0) { Clear(); return; }
            try
            {
                if (manager == null) manager = TransientManager.CurrentTransientManager;
                if (hover >= items.Count) hover = -1;
                bool changed = false;
                while (rows.Count > items.Count)
                {
                    int tail = rows.Count - 1;
                    Release(rows[tail]);
                    rows.RemoveAt(tail);
                    changed = true;
                }
                int number = 0;
                for (int i = 0; i < items.Count; ++i)
                {
                    if (i == rows.Count) rows.Add(null);
                    Sheet sheet = items[i];
                    Mark old = rows[i];
                    if ((!sheet.Selected || sheet.OtherSpace) && old == null) { if (sheet.Selected) ++number; continue; }
                    if (sheet.Selected) ++number;
                    if (sheet.Selected && !sheet.OtherSpace && old != null &&
                        old.Box == sheet.Box && old.Number == number) continue;
                    Release(old);
                    changed = true;
                    rows[i] = null;
                    if (!sheet.Selected || sheet.OtherSpace) continue;
                    rows[i] = new Mark { Box = sheet.Box, Number = number };
                    Draw(rows[i], i == hover ? 6 : 1);
                }
                if (changed) doc.Editor.UpdateScreen();
            }
            catch (Exception ex) { Disable(ex); }
        }

        private void Recolor(int index, int color)
        {
            if (index < 0 || index >= rows.Count || rows[index] == null) return;
            foreach (Polyline part in rows[index].Parts)
            {
                part.ColorIndex = color;
                manager.UpdateTransient(part, ports);
            }
        }

        internal void Highlight(int listIndex)
        {
            if (disposed || disabled) return;
            if (listIndex < 0 || listIndex >= rows.Count) listIndex = -1;
            if (hover == listIndex) return;
            try
            {
                Recolor(hover, 1);
                Recolor(listIndex, 6);
                hover = listIndex;
                doc.Editor.UpdateScreen();
            }
            catch (Exception ex) { Disable(ex); }
        }

        internal int Pick(List<Sheet> items)
        {
            if (disposed || disabled || items == null || items.Count == 0) return -1;
            Highlight(-1);
            if (disabled) return -1;
            Editor ed = doc.Editor;
            var option = new PromptPointOptions("\n点选要排除的红框内部，回车或 Esc 返回列表：")
                { AllowNone = true };
            var result = ed.GetPoint(option);
            if (result.Status != PromptStatus.OK) return -1;
            Point3d point = result.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            int hit = -1;
            double area = double.PositiveInfinity;
            for (int i = 0; i < items.Count; ++i)
            {
                if (!items[i].Selected || items[i].OtherSpace) continue;
                Frame b = items[i].Box;
                if (point.X < b.X1 || point.X > b.X2 || point.Y < b.Y1 || point.Y > b.Y2) continue;
                if (b.W * b.H < area) { hit = i; area = b.W * b.H; }
            }
            if (hit < 0) ed.WriteMessage("\n星绘 | 点选位置没有选中的图框。");
            return hit;
        }

        internal void Clear()
        {
            hover = -1;
            if (rows.Count == 0) return;
            foreach (Mark mark in rows) Release(mark);
            rows.Clear();
            try { doc.Editor.UpdateScreen(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Clear();
        }
    }
}