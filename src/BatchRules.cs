using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace AsterPlot
{
    // The caller supplies the final order of selected sheets. These rules never
    // modify the drawing, change a selection, create a directory or write a PDF.
    public sealed class BatchRules
    {
        public string Prefix = "";
        public int Start = 1;
        public int Digits = 2;
        public string Suffix = "";

        public string NameAt(int zeroBasedIndex)
        {
            if (zeroBasedIndex < 0 || Start < 0)
                throw new ArgumentException("起始编号和页序不能为负数。");
            if (Digits < 1 || Digits > 8)
                throw new ArgumentException("编号位数应为 1 至 8 位。");
            long number = (long)Start + zeroBasedIndex;
            return Prefix + number.ToString("D" + Digits, CultureInfo.InvariantCulture) + Suffix;
        }

        internal static bool IsBlank(string value)
        {
#if CAD2010
            if (value == null) return true;
            foreach (char c in value) if (!Char.IsWhiteSpace(c)) return false;
            return true;
#else
            return String.IsNullOrWhiteSpace(value);
#endif
        }

        public static string DefaultPrefix(string dwg)
        {
            if (IsBlank(dwg)) return "图纸";
            try
            {
                string stem = Path.GetFileNameWithoutExtension(dwg);
                return IsBlank(stem) ? "图纸" : stem;
            }
            catch (ArgumentException) { return "图纸"; }
        }

        // Path.IsPathRooted also accepts drive-relative and current-drive paths.
        // Neither is a stable output location in a CAD process.
        private static bool Absolute(string path)
        {
            if (IsBlank(path)) return false;
            string p = path.Replace('/', '\\');
            if (p.StartsWith(@"\\", StringComparison.Ordinal))
                return !p.StartsWith(@"\\?\", StringComparison.Ordinal) &&
                       !p.StartsWith(@"\\.\", StringComparison.Ordinal) &&
                       p.IndexOf('\\', 2) > 2;
            return p.Length >= 3 && p[1] == ':' && p[2] == '\\' &&
                ((p[0] >= 'A' && p[0] <= 'Z') || (p[0] >= 'a' && p[0] <= 'z'));
        }

        public static string DefaultFolder(string dwg)
        {
            if (!Absolute(dwg)) return "";
            try
            {
                string name = Path.GetFileName(dwg);
                if (IsBlank(name) || name.IndexOfAny(InvalidChars) >= 0 ||
                    name.EndsWith(".") || name.EndsWith(" ") || Directory.Exists(dwg)) return "";
                string parent = Path.GetDirectoryName(Path.GetFullPath(dwg));
                return Directory.Exists(parent) ? Path.Combine(parent, "PDF") : "";
            }
            catch (ArgumentException) { return ""; }
            catch (NotSupportedException) { return ""; }
            catch (IOException) { return ""; }
            catch (System.Security.SecurityException) { return ""; }
        }

        private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();
        private static readonly Regex Device = new Regex(
            @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[1-9¹²³])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Keep names intact. Silent trimming and truncation can make distinct
        // titles collide or remove a sheet number at the end of the name.
        public static string[] FileStems(IList<string> titles)
        {
            if (titles == null) throw new ArgumentException("未提供分图文件名列表。");
            string[] stems = new string[titles.Count];
            Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < titles.Count; ++i)
            {
                string stem = titles[i] ?? "";
                string page = "第 " + (i + 1) + " 张的文件名";
                if (stem.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    stem = stem.Substring(0, stem.Length - 4);
                if (IsBlank(stem))
                    throw new ArgumentException(page + "不能为空。");
                if (stem.Length + 4 > 255)
                    throw new ArgumentException(page + "过长，请缩短至 251 个字符以内。");
                if (stem.IndexOfAny(InvalidChars) >= 0)
                    throw new ArgumentException(page + "含有 Windows 禁用字符，请检查斜杠、冒号、引号等。");
                if (stem.EndsWith(".") || stem.EndsWith(" "))
                    throw new ArgumentException(page + "不能以句点或空格结尾。");
                if (Device.IsMatch(stem.Split('.')[0].TrimEnd(' ')))
                    throw new ArgumentException(page + "使用了 Windows 保留名称，请修改。");
                int first;
                if (seen.TryGetValue(stem, out first))
                    throw new ArgumentException("第 " + first + " 张与第 " + (i + 1) +
                        " 张的文件名重复，请修改后再出图。");
                seen.Add(stem, i + 1);
                stems[i] = stem;
            }
            return stems;
        }

        // A preflight only. Publishing must still refuse to replace a file
        // created by another process between this check and the final move.
        public static string[] PagePaths(string folder, IList<string> titles)
        {
            return PagePaths(folder,titles,false);
        }

        // Selection may enumerate existing files to ask for consent. Directories
        // and invalid names are never eligible for replacement.
        internal static string[] PagePaths(string folder, IList<string> titles, bool selecting)
        {
            if (!Absolute(folder)) throw new ArgumentException("请选择完整的分图输出目录。");
            string[] stems = FileStems(titles);
            string root;
            try { root = Path.GetFullPath(folder); }
            catch (PathTooLongException) { throw new ArgumentException("分图输出目录过长，请选择更短的路径。"); }
            catch (ArgumentException) { throw new ArgumentException("分图输出目录无效，请重新选择。"); }
            catch (NotSupportedException) { throw new ArgumentException("分图输出目录格式无效，请重新选择。"); }
            if (File.Exists(root)) throw new IOException("分图输出目录已被同名文件占用，请更换目录。");
            string[] result = new string[stems.Length];
            for (int i = 0; i < stems.Length; ++i)
            {
                string path = Path.Combine(root, stems[i] + ".pdf");
                if (path.Length >= 260)
                    throw new ArgumentException("第 " + (i + 1) + " 张的完整路径过长，请缩短输出路径或文件名。");
                if ((!selecting && File.Exists(path)) || Directory.Exists(path))
                    throw new IOException("第 " + (i + 1) + " 张已有同名文件或目录，请改名或更换输出目录。\n" + path);
                result[i] = path;
            }
            return result;
        }

        public static bool[] Excluded(double[] areas, double percent)
        {
            if (areas == null) throw new ArgumentException("未提供图框面积。");
            if (Double.IsNaN(percent) || percent < 0 || percent > 100)
                throw new ArgumentException("图框过滤比例应在 0% 至 100% 之间。");
            bool[] excluded = new bool[areas.Length];
            if (percent == 0) return excluded;
            double max = 0;
            for (int i = 0; i < areas.Length; ++i)
            {
                if (Double.IsNaN(areas[i]) || Double.IsInfinity(areas[i]) || areas[i] < 0)
                    throw new ArgumentException("第 " + (i + 1) + " 张图框面积无效，无法过滤。");
                max = Math.Max(max, areas[i]);
            }
            double cutoff = percent == 100 ? max : max > Double.MaxValue / 100
                ? max * (percent / 100) : max * percent / 100;
            for (int i = 0; i < areas.Length; ++i) excluded[i] = areas[i] < cutoff;
            return excluded;
        }
    }
}
