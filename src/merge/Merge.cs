using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;


namespace AsterPlot
{
    /// <summary>Validates and joins the single-page PDFs passed by this plot job.</summary>
    public static class Merge
    {
        // No PATH lookup, cmd, PowerShell or system-wide Python installation.
        private static string FindRuntime()
        {
            string local = Path.Combine(Path.GetDirectoryName(typeof(Merge).Assembly.Location), "runtime");
            string exe = Path.Combine(local, "python.exe");
            string config = Path.Combine(local, "python312._pth");
            if (File.Exists(exe) && File.Exists(config) && new FileInfo(config).Length > 0)
                return exe;

            throw new InvalidOperationException("未找到 PDF 处理组件。请完整解压插件，保留 DLL 旁的 runtime 目录。");
        }

        static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        // Pass the program and data through stdin. Only Base64 values are inserted,
        // so DWG-derived names can contain quotes, spaces, Unicode and line breaks.
        public static void Combine(string[] files, string target, string[] titles)
        {
            if (files == null || files.Length == 0)
                throw new ArgumentException("需要至少一张 PDF 分图。");
            if (titles != null && files.Length != titles.Length)
                throw new ArgumentException("书签数量与分图数量不一致。");
            if (String.IsNullOrEmpty(target) || !Path.IsPathRooted(target)
                || !String.Equals(Path.GetExtension(target), ".pdf", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请指定完整的合并 PDF 文件路径。");
            if (File.Exists(target) || Directory.Exists(target))
                throw new IOException("合并文件已存在，请更换文件名。");
            if (!Directory.Exists(Path.GetDirectoryName(target)))
                throw new DirectoryNotFoundException("合并 PDF 的输出目录不存在。");

            StringBuilder script = new StringBuilder("# coding: utf-8\nrecords = '''\n");
            script.Append(Encode(target)).Append('\n');
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                if (String.IsNullOrEmpty(file) || !Path.IsPathRooted(file) || !File.Exists(file))
                    throw new FileNotFoundException("找不到第 " + (i + 1) + " 张分图。", file);
                string title = titles == null ? null : titles[i];
                if (String.IsNullOrEmpty(title) || title.Trim().Length == 0)
                    title = Path.GetFileNameWithoutExtension(file);
                script.Append(Encode(file)).Append('\n').Append(Encode(title)).Append('\n');
            }
            script.Append("'''\n").Append(Python);
            RunPython(script, target);
        }

        // Only private job pages can be cropped. In particular, never treat a
        // published drawing, existing user file or symlink as a temporary page.
        public static void ValidatePages(string[] files, double[] widths, double[] heights, bool[] crop)
        {
            if (files == null || files.Length == 0 || widths == null || heights == null || crop == null ||
                widths.Length != files.Length || heights.Length != files.Length || crop.Length != files.Length)
                throw new ArgumentException("分图列表、纸张宽高和裁切标记必须非空且数量一致。");
            string job = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var script = new StringBuilder("# coding: utf-8\nrecords = '''\n");
            for (int i = 0; i < files.Length; ++i)
            {
                string path = files[i];
                string page = "第 " + (i + 1) + " 张分图";
#if CAD2010
                if (BatchRules.IsBlank(path) || !Path.IsPathRooted(path) || !File.Exists(path))
#else
                if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || !File.Exists(path))
#endif
                    throw new FileNotFoundException("找不到" + page + "。", path);
                path = Path.GetFullPath(path);
                string parent = Path.GetDirectoryName(path);
                if (job == null) job = parent;
                if (!String.Equals(parent, job, StringComparison.OrdinalIgnoreCase) ||
                    !Regex.IsMatch(Path.GetFileName(parent), @"^AsterPlot-[0-9a-fA-F]{32}$") ||
                    !Regex.IsMatch(Path.GetFileName(path), @"^[0-9]{4}\.pdf$", RegexOptions.IgnoreCase) ||
                    ((File.GetAttributes(parent) | File.GetAttributes(path)) & FileAttributes.ReparsePoint) != 0 ||
                    !seen.Add(path))
                    throw new ArgumentException(page + "必须是本批暂存目录内的独立单页。");
                if (!(widths[i] > 0 && heights[i] > 0) || Double.IsInfinity(widths[i]) || Double.IsInfinity(heights[i]))
                    throw new ArgumentException(page + "的目标纸张尺寸无效。");
                script.Append(Encode(path)).Append(' ')
                    .Append(widths[i].ToString("R", CultureInfo.InvariantCulture)).Append(' ')
                    .Append(heights[i].ToString("R", CultureInfo.InvariantCulture)).Append(' ')
                    .Append(crop[i] ? '1' : '0').Append('\n');
            }
            script.Append("'''\n").Append(ValidatePython);
            RunPython(script, null);
        }

        private static void RunPython(StringBuilder script, string target)
        {
            string exe = FindRuntime();
            ProcessStartInfo info = new ProcessStartInfo(exe, "-I -B -X utf8 -");
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WorkingDirectory = Path.GetDirectoryName(exe);
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (Process p = new Process())
            {
                p.StartInfo = info;
                p.ErrorDataReceived += delegate { }; // Drain Python startup diagnostics, not PDF content.
                try
                {
                    p.Start();
                    p.BeginErrorReadLine();
                    byte[] data = Encoding.UTF8.GetBytes(script.ToString());
                    using (Stream input = p.StandardInput.BaseStream)
                    {
                        input.Write(data, 0, data.Length);
                        input.Flush();
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("无法启动 PDF 处理组件，请检查 runtime 目录和运行权限。" + ex.Message, ex);
                }
                // Only a short UTF-8 status (max. 360 characters) is written to stdout.
                if (!p.WaitForExit(900000))
                {
                    try { p.Kill(); } catch (Exception) { }
                    throw new TimeoutException("处理 PDF 超过 15 分钟，已停止。");
                }
                string status = new StreamReader(p.StandardOutput.BaseStream, Encoding.UTF8).ReadToEnd().Trim();
                if (p.ExitCode != 0 || status != "OK" || (target != null && !File.Exists(target)))
                    throw new InvalidOperationException(status.Length == 0 ? "PDF 处理未能完成，请检查 runtime 目录是否完整。" : status);
            }
        }

        // Page boxes are in unrotated PDF user space. Retain the original
        // stream, scale, page origin and /Rotate. Change only the page boxes.
        private const string ValidatePython = @"
import sys

def message(text):
    sys.stdout.buffer.write(text[:360].encode('utf-8', 'replace'))

stage = '加载 PDF 校验组件'
temps, pending, done = set(), [], []
try:
    import base64, logging, math, os, shutil, tempfile
    from pypdf import PdfReader, PdfWriter
    from pypdf.generic import NameObject, RectangleObject
    logging.disable(logging.CRITICAL)
    if sys.platform != 'win32' or not sys.flags.isolated:
        raise RuntimeError('需要 Windows 隔离运行环境')

    tol = 0.600001
    marks = set(b'S s B B* b b* f F f* sh Do Tj TJ'.split()) | {b'INLINE IMAGE', b'\x22', b'\x27'}

    def version(path):
        info = os.stat(path)
        return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns

    def private(path):
        out = tempfile.NamedTemporaryFile(mode='wb', dir=os.path.dirname(path), delete=False,
                                           prefix='sheet-', suffix='.tmp')
        temps.add(out.name)
        return out

    def check(reader, width, height, crop):
        if reader.is_encrypted or len(reader.pages) != 1:
            raise ValueError('需要未加密的单页 PDF')
        page = reader.pages[0]
        angle = float(page['/Rotate']) % 360 if '/Rotate' in page else 0
        if angle not in (0, 90, 180, 270):
            raise ValueError('页面旋转角度无效')
        if angle in (90, 270):
            width, height = height, width
        unit = float(page.user_unit) * 25.4 / 72
        media, visible = list(map(float, page.mediabox)), list(map(float, page.cropbox))
        if unit <= 0 or not all(map(math.isfinite, media + visible + [unit])):
            raise ValueError('纸张边界或单位无效')
        x, y, right, top = media
        w, h = (right - x) * unit, (top - y) * unit
        if not (0 < w < math.inf and 0 < h < math.inf):
            raise ValueError('纸张尺寸无效')
        if w < width - tol or h < height - tol or (not crop and (w > width + tol or h > height + tol)):
            actual = (h, w) if angle in (90, 270) else (w, h)
            raise ValueError(f'实际纸张 {actual[0]:.2f} × {actual[1]:.2f} mm 与目标图幅不符')
        # Integer-point CAD output may be a fraction of a mm short. Never
        # expand a smaller media box or rescale the drawing to compensate.
        dx, dy = max(0, w - width) / (2 * unit), max(0, h - height) / (2 * unit)
        box = (x + dx, y + dy, right - dx, top - dy) if crop else media
        # A shifted or narrow crop box can hide part of a correct media box.
        left_gap = max(0, visible[0] - box[0])
        right_gap = max(0, box[2] - visible[2])
        bottom_gap = max(0, visible[1] - box[1])
        top_gap = max(0, box[3] - visible[3])
        if max(left_gap + right_gap, bottom_gap + top_gap) * unit > tol:
            raise ValueError('页面可见区域小于目标图幅')
        contents = page.get_contents()
        data = contents.get_data() if contents is not None else b''
        # Reject empty streams and short setup-only pages. Avoid materializing
        # millions of drawing operators on full construction sheets.
        if not data.strip() or (len(data) <= 4096 and not any(op in marks for _, op in contents.operations)):
            raise ValueError('页面没有绘图内容')
        return box

    for index, record in enumerate(records.strip().splitlines(), 1):
        encoded, w, h, crop = record.split()
        path = base64.b64decode(encoded, validate=True).decode('utf-8')
        width, height = float(w), float(h)
        stage = f'核对第 {index} 张分图（目标 {width:g} × {height:g} mm）'
        stamp = version(path)
        with open(path, 'rb') as source:
            reader = PdfReader(source)
            box = check(reader, width, height, crop == '1')
            if crop == '1':
                stage = f'居中裁切第 {index} 张分图'
                writer = PdfWriter(clone_from=reader)
                page = writer.pages[0]
                for key in ('/MediaBox', '/CropBox', '/BleedBox', '/TrimBox', '/ArtBox'):
                    if key in ('/MediaBox', '/CropBox') or key in page:
                        page[NameObject(key)] = RectangleObject(box)
                with private(path) as out:
                    writer.write(out)
                writer.close()
                with open(out.name, 'rb') as saved:
                    verified = PdfReader(saved)
                    check(verified, width, height, False)
                    verified.close()
                pending.append((index, path, stamp, out.name))
            reader.close()

    # Validate all pages first. Keep a private copy for rollback if the OS
    # refuses one of the replacements, e.g. an open CAD PDF viewer.
    for index, path, stamp, temp in pending:
        stage = f'保存第 {index} 张裁切结果'
        with open(path, 'rb') as original, private(path) as backup:
            shutil.copyfileobj(original, backup)
        if version(path) != stamp:
            raise ValueError('暂存文件已发生变化，停止替换')
        os.replace(temp, path)
        done.append((path, backup.name))
    message('OK')
except Exception as exc:
    recovery = ''
    for path, backup in reversed(done):
        try:
            os.replace(backup, path)
        except OSError:
            temps.discard(backup)
            recovery = f'原始页备份保留在 {backup}。'
    message(f'{stage}失败。{recovery}{exc}')
    sys.exit(1)
finally:
    for temp in temps:
        try:
            os.unlink(temp)
        except OSError:
            pass
";

        // Windows os.rename fails if the destination already exists. Validate a
        // uniquely-created file in the same directory before publishing it.
        private const string Python = @"
import sys

def message(text):
    sys.stdout.buffer.write(text[:360].encode('utf-8', 'replace'))

stage = '加载 PDF 合并组件'
temp = None
try:
    import base64, logging, os, tempfile
    logging.disable(logging.CRITICAL)
    from pypdf import PdfReader, PdfWriter
    if sys.platform != 'win32' or not sys.flags.isolated:
        raise RuntimeError('需要 Windows 隔离运行环境')
    values = [base64.b64decode(x, validate=True).decode('utf-8') for x in records.strip().splitlines()]
    target, paths, titles = values[0], values[1::2], values[2::2]
    if os.path.lexists(target):
        raise FileExistsError(target)
    writer = PdfWriter()
    for index, (path, title) in enumerate(zip(paths, titles, strict=True)):
        stage = f'读取第 {index + 1} 张分图（{os.path.basename(path)}）'
        reader = PdfReader(path)
        if reader.is_encrypted:
            raise ValueError('分图已加密')
        if len(reader.pages) != 1:
            raise ValueError('应为单页 PDF')
        writer.append(reader, import_outline=False)
        writer.add_outline_item(title, index)
        reader.close()
    writer.page_mode = '/UseOutlines'
    stage = '写入合并 PDF'
    with tempfile.NamedTemporaryFile(mode='wb', prefix='AsterPlot-', suffix='.tmp',
                                     dir=os.path.dirname(target), delete=False) as out:
        temp = out.name
        writer.write(out)
    writer.close()
    stage = '核对合并 PDF 的页数与书签'
    with open(temp, 'rb') as stream:
        check = PdfReader(stream)
        if len(check.pages) != len(paths) or [b.title for b in check.outline] != titles:
            raise ValueError('核对失败')
        if any(check.get_destination_page_number(b) != i for i,b in enumerate(check.outline)):
            raise ValueError('书签与页码不符')
        check.close()
    stage = '保存合并 PDF'
    os.rename(temp, target)
    temp = None
    message('OK')
except FileExistsError:
    message('合并文件已存在，未覆盖。')
    sys.exit(2)
except Exception as exc:
    message(f'{stage}失败。{exc}')
    sys.exit(1)
finally:
    if temp is not None:
        try:
            os.unlink(temp)
        except OSError:
            pass
";
    }
}
