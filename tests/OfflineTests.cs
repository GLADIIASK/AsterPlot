#if TITLECAD_OFFLINE
using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace AsterPlot
{
    // All geometry and strings are synthetic. The real reader and batch plan
    // run against in-memory objects without loading a host or a profile file.
    static class OfflineTests
    {
        static int passed;

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            passed++;
            Console.WriteLine("PASS " + name);
        }

        static void Fragments()
        {
            bool conflict;
            var pieces = new TitleFragments();
            pieces.Add("右", 30, 0, 4);
            pieces.Add("上", 10, 10, 4);
            pieces.Add("左", 10, 0, 4);
            pieces.Add("上", 10, 10, 4);
            pieces.Add("行", 30, 10.1, 4);
            pieces.Add("2", 20, 11, 1.5);
            Check(pieces.Read(false, out conflict) == "上2行 左右" && !conflict,
                "top to bottom, left to right, with a raised small character");

            foreach (string order in new[] { "XYX", "YXX", "XXY" })
            {
                var ink = new TitleFragments();
                foreach (char c in order) ink.Add(c.ToString(), 0, 0, 4);
                Check(ink.Read(false, out conflict) == "XY" && conflict,
                    "coincident alternatives remain visible and flagged: " + order);
            }
            var drift = new TitleFragments();
            drift.Add("X", 0, 0, 4);
            drift.Add("Y", 0.000001, 0, 4);
            drift.Add("X", 0.000002, 0, 4);
            Check(drift.Read(false, out conflict) == "XY" && conflict,
                "round-off does not defeat overprint removal");

            var digits = new TitleFragments();
            digits.Add("7", 0, 10, 4);
            digits.Add("7", 2, 10, 4);
            digits.Add("7", 0, 0, 4);
            digits.Add("7", 0, 0, 4);
            digits.Add("7", 2, 0, 4);
            Check(digits.Read(false, out conflict) == "77 77" && !conflict,
                "the same character at different positions is meaningful");

            var paragraphs = new TitleFragments();
            paragraphs.Add("乙", 0, -3, 5);
            paragraphs.Add("甲\n乙", 0, 0, 5);
            paragraphs.Add("甲", 0, 3, 5);
            paragraphs.Add("图", 8, -3, 5);
            Check(paragraphs.Read(false, out conflict) == "甲 乙图" && !conflict,
                "a two-line entity and individual copies share the same reading order");
        }

        static TitleProfile Profile()
        {
            var p = new TitleProfile { Name = "DEMO", Paper = 3,
                Print = new TitleRect(0, 0, 420, 297), Pattern = "A_C" };
            p.Zones[0] = new TitleRect(20, 40, 60, 60);
            p.Zones[2] = new TitleRect(80, 30, 160, 70);
            p.Validate();
            return p;
        }

        static Extents3d Bounds(Matrix3d matrix, double x, double y, double w, double h)
        {
            var p = new Point3d(x - w/2, y - h/2, 0).TransformBy(matrix);
            var q = new Point3d(x + w/2, y + h/2, 0).TransformBy(matrix);
            return new Extents3d(new Point3d(Math.Min(p.X,q.X), Math.Min(p.Y,q.Y), 0),
                                 new Point3d(Math.Max(p.X,q.X), Math.Max(p.Y,q.Y), 0));
        }

        static ObjectId Add(ObjectId owner, Entity entity, string kind)
        {
            entity.OwnerId = owner;
            var id = new ObjectId(entity, kind);
            ((BlockTableRecord)owner.Object).Add(id);
            return id;
        }

        static ObjectId Insert(ObjectId owner, ObjectId definition, Matrix3d matrix)
        {
            return Add(owner, new BlockReference {
                BlockTableRecord = definition, BlockTransform = matrix,
                ScaleFactors = new Vector3d {
                    X = Vector3d.XAxis.TransformBy(matrix).Length,
                    Y = Vector3d.YAxis.TransformBy(matrix).Length
                },
                GeometricExtents = Bounds(matrix, 210, 148.5, 420, 297)
            }, "INSERT");
        }

        static TianZhengText Label(ObjectId owner, Matrix3d matrix, double x, double y,
                                   string value, double width)
        {
            var t = new TianZhengText { Value = value, GeometricExtents = Bounds(matrix, x, y, width, 5) };
            Add(owner, t, "TCH_TEXT");
            return t;
        }

        static void Reader()
        {
            var doc = new Document();
            var model = doc.Database.CurrentSpaceId = new ObjectId(new BlockTableRecord());
            var paper = new ObjectId(new BlockTableRecord());
            doc.Database.LayoutDictionaryId = new ObjectId(new DBDictionary {
                new DBDictionaryEntry { Value = new ObjectId(new Layout {
                    LayoutName = "Paper", BlockTableRecordId = paper, TabOrder = 1 }) },
                new DBDictionaryEntry { Value = new ObjectId(new Layout {
                    LayoutName = "Model", BlockTableRecordId = model, ModelType = true }) }
            });
            var profile = Profile();
            var profiles = new List<TitleProfile> { profile };
            var definition = new ObjectId(new BlockTableRecord { Name = profile.Name });
            Add(definition, new AttributeDefinition {
                Constant = true, Tag = "REV", TextString = "R"
            }, "ATTDEF");

            // Intentionally use exactly the same coordinates in two spaces.
            // A quarter-turn maps the wide labels to tall world extents.
            var rotate = new Matrix3d(0, -3, 3, 0, 0, 0);
            var selected = Insert(model, definition, rotate);
            Insert(paper, definition, rotate);
            var low = Label(model, rotate, 120, 44, "下行内容", 64);
            low.NoCom = true;
            var high = Label(model, rotate, 120, 56, "unused", 36);
            high.ComValue = new ComString("上行内容");
            Label(model, rotate, 46, 50, "7", 4);
            Label(model, rotate, 34, 50, "D", 4);
            var hidden = Label(model, rotate, 40, 50, "hidden", 5);
            hidden.LayerId = new ObjectId(new LayerTableRecord { IsFrozen = true });
            var remote = Label(model, rotate, 200, 200, "outside", 10);
            var layoutNumber = Label(paper, rotate, 40, 50, "Q3", 10);
            layoutNumber.ComValue = new ComText("Q3");
            Add(paper, new MText { Text = "  第一段\r\n第二段\\P第三段  ", TextHeight = 15,
                GeometricExtents = Bounds(rotate, 120, 50, 40, 20) }, "MTEXT");

            var reader = new TitleCad(doc);
            doc.Editor.Status = PromptStatus.OK;
            doc.Editor.Selection = new[] { selected };
            var sheets = reader.Collect(profiles);
            Check(sheets.Count == 1 && sheets[0].Stamp.Values[0] == "D7" &&
                sheets[0].Stamp.Values[1] == "R", "selected rotated frame and definition attribute");
            Check(sheets[0].Stamp.Values[2] == "上行内容 下行内容" &&
                String.IsNullOrEmpty(sheets[0].Stamp.Warning), "rotated multiline title uses frame-local height");
            Check(high.Explosions == 0 && low.Explosions > 0 &&
                low.Detached.TrueForAll(t => t.Disposals == 1), "simulated property and detached text paths");
            Check(hidden.ComReads == 0 && remote.ComReads == 0 &&
                hidden.Explosions == 0 && remote.Explosions == 0, "frozen and unrelated labels skipped");
            var plan = new BatchPlan(sheets, "demo.dwg", true);
            Check(plan.Items[0].Title == "D7_上行内容 下行内容" && plan.TitleProblem() == "",
                "both lines enter the filename");

            doc.Editor.Status = PromptStatus.None;
            sheets = reader.Collect(profiles);
            Check(sheets.Count == 2 && sheets[0].SpaceName == "Model" &&
                sheets[1].OtherSpace && sheets[1].SpaceName == "Paper" &&
                sheets[1].Stamp.Values[0] == "Q3" && sheets[1].Stamp.Values[2] == "第一段 第二段 第三段",
                "model and layout isolation, with MTEXT paragraph breaks");

            layoutNumber.ComValue = null;
            layoutNumber.Overprint = new[] { "X", "Y", "X" };
            var printed = reader.Collect(profiles)[1].Stamp;
            Check(printed.Values[0] == "XY" && printed.Warning.Contains("A") &&
                layoutNumber.Detached.TrueForAll(t => t.Disposals == 1),
                "conflicting custom text keeps both alternatives and flags the number");
            doc.Editor.Status = PromptStatus.Cancel;
            Check(reader.Collect(profiles) == null && Transaction.Open == 0 && Transaction.Writes == 0,
                "cancel and read-only transaction cleanup");
        }

        static Sheet FrameSheet(int id, double width, double height)
        {
            return new Sheet(new Frame { Id = id, Kind = "Block", Layer = "0", Label = "",
                X2 = width, Y2 = height }, null);
        }

        static Sheet Tagged(int id, string number)
        {
            var s = FrameSheet(id, 420, 297);
            s.Stamp = new TitleData(Profile(), new[] { number, "R", "测试图", "", "", "" });
            return s;
        }

        static void Ordering()
        {
            var first = Tagged(1, "D003");
            var second = Tagged(2, "D12");
            var suffix = Tagged(3, "D003B");
            var p = new BatchPlan(new List<Sheet> { second, suffix, first }, "demo.dwg", true);
            p.Sort(BatchPlan.OrderNames.Length);
            Check(p.Items[0] == first && p.Items[1] == suffix && p.Items[2] == second &&
                first.Title == "D003_测试图", "natural drawing number order and leading zeroes");
            p.Drop(1);
            Check(p.Items.Count == 2 && p.Items[1].Title == "D12_测试图" &&
                p.Restore() == 1 && p.Items[1] == suffix, "exclude and restore without renumbering");
            p.EditStamp(0, 0, "D12");
            Check(p.TitleProblem() != "", "duplicate target rejected");
            p.EditStamp(0, 0, "");
            Check(p.TitleProblem().Contains("图号"), "missing drawing number rejected");
            p.EditStamp(0, 0, "D003");
            p.TitleRule = "A_C_T";
            p.SetPaper(0, 2);
            Check(first.Title == "D003_测试图_A2" && p.TitleProblem() == "",
                "paper change updates the paper token");
        }

        static void PaperAndScale()
        {
            Check(ScaleHint.Attribute("比例", "1：125") == 125 &&
                ScaleHint.Attribute("图名", "1:125") == 0 &&
                ScaleHint.Attribute("比例", "1:20,1:80") == 0, "scale attributes reject ambiguous values");
            Check(ScaleHint.Resolve(0, -80, 80) == 80 && ScaleHint.Resolve(0, 80, 40) == 0,
                "uniform mirrored and nonuniform scale hints");
            var wide = FrameSheet(1, 841 * 100, 594 * 100);
            var portrait = FrameSheet(2, 420 * 100, 594 * 100);
            var extended = FrameSheet(3, 1261 * 100, 594 * 100);
            var p = new BatchPlan(new List<Sheet> { wide, portrait, extended }, "demo.dwg", true);
            Check(wide.Paper == 3 && portrait.Paper == 2 && extended.Paper == 7,
                "prefer A3 and A2 on ambiguous frames and keep extended sheets");
            p.Mode = 100;
            p.Refresh();
            Check(wide.Paper == 1 && wide.PrintRatio == 100 && !wide.TooLarge,
                "fixed scale resolves the exact A1");
            p.SetPaper(0, 3);
            Check(wide.Paper == 3 && wide.TooLarge, "fixed scale cannot silently clip a locked sheet");
            p.Mode = -1;
            p.Refresh();
            Check(wide.ScaleText == "1:200" && wide.ActualScaleText == "1:200.24" &&
                wide.PrintRatio >= wide.MinimumScale && !wide.TooLarge, "rounded label preserves full extent");
            var odd = FrameSheet(1, 420 * 80 + 1, 297 * 80);
            p = new BatchPlan(new List<Sheet> { odd }, "demo.dwg", true);
            p.SetPaper(0, 3);
            Check(odd.ScaleText == "1:80" && Math.Abs(odd.PrintRatio - odd.Box.W / 420) < 1e-9 &&
                !odd.TooLarge, "rounding down never crops a slightly wide frame");
            var tiny = FrameSheet(1, 420, 297);
            tiny.InModelAuto = true;
            p = new BatchPlan(new List<Sheet> { tiny }, "demo.dwg", false);
            Check(p.Items.Count == 0 && p.ExcludedByScale == 1, "minimum model-space scale filter");
            p.SetMinimumScale(0);
            Check(p.Items.Count == 1 && p.Items[0] == tiny, "disabling minimum scale restores the frame");
        }

        static int Main()
        {
            try
            {
                Fragments();
                Reader();
                Ordering();
                PaperAndScale();
                Console.WriteLine("OK {0} offline checks", passed);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex);
                return 1;
            }
        }
    }
}
#endif
