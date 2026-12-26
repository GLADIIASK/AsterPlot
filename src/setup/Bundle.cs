using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AsterPlot.UserSetup
{
    // No executable payload is loaded or launched. The installation inventory
    // lives in Setup, never in a mutable text file in the target folder.
    internal sealed class Bundle
    {
        private sealed class Item
        {
            internal string Key, Name, Digest;
            internal long Size;
        }
        // The historical indexes contain hashes and relative names only.
        // Only the current release has extractable AP* payload resources.
        private sealed class Inventory
        {
            internal readonly string Version;
            internal readonly Dictionary<string,Item> Files =
                new Dictionary<string,Item>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,Item> Manifests = new Dictionary<string,Item>();
            internal Inventory(string version) { Version = version; }
        }
        private readonly Inventory current;
        private readonly List<Inventory> releases = new List<Inventory>();
        private Inventory active;
        private string caches;
        internal bool HasCache { get { return !String.IsNullOrEmpty(caches); } }
        internal string InstalledVersion { get { return active == null ? null : active.Version; } }
        internal bool CanUpgrade { get { return active != null && active != current; } }
        internal string RetainedPath { get; private set; }
        internal string CleanupWarning { get; private set; }
        internal string Installed { get; private set; }
        private readonly string root;
        private readonly Assembly image;
        private readonly Func<bool> busy;
        internal readonly string Target;
        internal int Count { get { return (active ?? current).Files.Count; } }

        internal Bundle(string appData, Assembly resourceAssembly, Func<bool> cadBusy)
        {
            if (String.IsNullOrWhiteSpace(appData) || !Path.IsPathRooted(appData) || !Directory.Exists(appData))
                throw new IOException("无法确定当前用户的 AppData 目录。");
            root = Path.Combine(Path.GetFullPath(appData), @"Autodesk\ApplicationPlugins");
            Target = Path.Combine(root, "AsterPlot.bundle");
            image = resourceAssembly;
            busy = cadBusy;
            Version version = image.GetName().Version;
            current = ReadIndex("AsterPlotIndex", version.ToString(3));
            releases.Add(current);
            const string prefix = "AsterPlotIndex@";
            foreach (string key in image.GetManifestResourceNames())
            {
                if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string number = key.Substring(prefix.Length);
                Version prior;
                if (!Version.TryParse(number, out prior) || prior.Build < 0 || prior.Revision >= 0 ||
                    prior >= new Version(current.Version) || releases.Exists(x => x.Version == number))
                    throw new IOException("历史安装清单版本无效。");
                releases.Add(ReadIndex(key, number));
            }
        }

        internal static readonly string[] Years = {"2010","2014","2018","2021","2022","2023","2024"};
        private const string ClassicPair = "2014+2021";
        private static string Canonical(string choice)
        {
            return choice == "both" ? ClassicPair : choice;
        }

        private Inventory ReadIndex(string key, string version)
        {
            var result = new Inventory(version);
            // The original PackageContents.xml represents all selectable hosts
            // at the time of each release. Never opt an old user into a new year.
            var release = new Version(version);
            string all = release < new Version(0,2,7) ? ClassicPair :
                release < new Version(0,2,8) ? "2010+2014+2018+2021+2024" : String.Join("+", Years);
            using (var input = new StreamReader(Resource(key), Encoding.UTF8))
            {
                string line;
                int index = 0;
                while ((line = input.ReadLine()) != null)
                {
                    string[] f = line.Split('\t');
                    long n;
                    if (f.Length != 3 || !Regex.IsMatch(f[0], "^[A-F0-9]{64}$") ||
                        !Int64.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out n))
                        throw new IOException("安装文件清单无效。");
                    string name = f[2];
                    string choice = name.StartsWith("Manifest@", StringComparison.Ordinal) ? name.Substring(9) :
                        name == "PackageContents.xml" ? all : null;
                    if (choice != null) name = "PackageContents.xml";
                    Resolve(Target, name);
                    var item = new Item { Name = name, Size = n, Digest = f[0],
                        Key = "AP" + (index++).ToString(CultureInfo.InvariantCulture) };
                    if (choice != null)
                    {
                        result.Manifests.Add(choice,item);
                        if (choice != all) continue;
                    }
                    if (result.Files.ContainsKey(name) || result.Dirs.Contains(name))
                        throw new IOException("安装文件清单中存在重名项。");
                    result.Files.Add(name, item);
                    for (string d = Path.GetDirectoryName(name); !String.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                    {
                        if (result.Files.ContainsKey(d)) throw new IOException("安装文件与目录重名。");
                        result.Dirs.Add(d);
                    }
                }
            }
            string[] allowed = all.Split('+');
            int expected = (1 << allowed.Length) - 1;
            if (result.Manifests.Count != expected) throw new IOException("未找到完整的 CAD 版本清单。");
            for (int mask = 1; mask <= expected; ++mask)
            {
                var years = new List<string>();
                for (int i = 0; i < allowed.Length; ++i)
                    if ((mask & (1 << i)) != 0) years.Add(allowed[i]);
                if (!result.Manifests.ContainsKey(String.Join("+", years)))
                    throw new IOException("启用范围清单不完整。");
            }
            foreach (string year in allowed)
            {
                string binary = year == "2022" || year == "2023" ? "2021" : year;
                if (!result.Files.ContainsKey(@"Contents\AsterPlot-" + binary + ".dll"))
                    throw new IOException("安装包缺少 AutoCAD " + year + " 的插件。");
            }
            foreach (string required in new[] { "PackageContents.xml", @"Contents\AsterPlot-2014.dll",
                @"Contents\AsterPlot-2021.dll", @"Contents\runtime\python.exe" })
                if (!result.Files.ContainsKey(required)) throw new IOException("安装包中缺少 " + required);
            return result;
        }

        private Stream Resource(string key)
        {
            var stream = image.GetManifestResourceStream(key);
            if (stream == null) throw new IOException("安装资源缺失，请重新获取安装包。");
            return stream;
        }

        internal static string Resolve(string folder, string name)
        {
            if (name != "PackageContents.xml" && !name.StartsWith(@"Contents\", StringComparison.Ordinal))
                throw new IOException("安装清单中存在包外路径。");
            foreach (string part in name.Split('\\'))
                if (part.Length == 0 || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    part.EndsWith(".") || part.EndsWith(" ") ||
                    Regex.IsMatch(part.Split('.')[0].TrimEnd(' '),
                        @"^(?:CON|NUL|PRN|AUX|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    throw new IOException("安装清单包含不安全的文件名。");
            string expected = Path.Combine(folder, name);
            if (!String.Equals(Path.GetFullPath(expected), expected, StringComparison.OrdinalIgnoreCase))
                throw new IOException("安装清单包含无效路径。");
            return expected;
        }

        private static bool Exists(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("路径包含链接或重解析点，已停止。\n" + path);
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }
        private static void CheckParents(string path)
        {
            var chain = new Stack<string>();
            for (var d = new DirectoryInfo(path); d != null; d = d.Parent) chain.Push(d.FullName);
            foreach (string dir in chain)
                if (Exists(dir) && !Directory.Exists(dir))
                    throw new IOException("目录被同名文件占用。\n" + dir);
        }
        private void RequireIdle()
        {
            if (busy()) throw new IOException("请先保存图纸并正常退出所有 AutoCAD、天正和 CAD 控制台进程，再点击重新检查。");
        }
        private static void VerifyFile(string path, Item item)
        {
            if (!Exists(path) || Directory.Exists(path))
                throw new IOException("安装文件缺失。\n" + path);
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var hash = SHA256.Create())
                if (input.Length != item.Size ||
                    BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "") != item.Digest)
                    throw new IOException("文件已改动或版本不同，已停止操作。\n" + path);
        }
        private static bool IsMenuCache(string name)
        {
            return Regex.IsMatch(name, @"\A(?:Contents\\)?AsterPlot\.mnr(?:\.[0-9]+)*\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        private static string VerifyTree(string folder, Inventory inventory, bool allowMenuCache)
        {
            CheckParents(folder);
            var found = new List<string>();
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                foreach (string path in Directory.GetFileSystemEntries(pending.Pop()))
                {
                    string name = path.Substring(folder.Length + 1);
                    if (!Exists(path)) throw new IOException("检查过程中目录内容发生变化，请重试。");
                    bool directory = Directory.Exists(path);
                    if (directory && inventory.Dirs.Contains(name)) pending.Push(path);
                    else if (allowMenuCache && !directory && IsMenuCache(name)) found.Add(name);
                    else if (directory || !inventory.Files.ContainsKey(name))
                        throw new IOException("发现清单外的文件或目录，已保留。请核实并移出插件目录后重试。\n" + path);
                }
            }
            foreach (Item item in inventory.Files.Values) VerifyFile(Resolve(folder, item.Name), item);
            found.Sort(StringComparer.Ordinal);
            return String.Join("\n", found);
        }

        // Never accept a version string, path, or hash supplied by the target.
        // Identify the exact release AND platform using our embedded inventory.
        internal bool Inspect()
        {
            active = null;
            Installed = null;
            caches = null;
            RequireIdle();
            CheckParents(Target);
            if (!Exists(Target)) return false;
            string xml = Resolve(Target,"PackageContents.xml");
            if (!Exists(xml)) throw new IOException("目标目录已有其他内容，未覆盖或删除。\n"+Target);
            string digest;
            using (var input = File.OpenRead(xml))
            using (var hash = SHA256.Create())
                digest = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
            foreach (var release in releases)
            {
                foreach (var pair in release.Manifests)
                {
                    if (pair.Value.Digest != digest) continue;
                    release.Files["PackageContents.xml"] = pair.Value;
                    caches = VerifyTree(Target, release, true);
                    Installed = pair.Key;
                    active = release;
                    return true;
                }
            }
            throw new IOException("无法匹配已发布的星绘安装清单。可能是更高版本、未知版本或文件被改动。"
                + "\n已保留全部文件。请核实后使用匹配的安装器。\n" + xml);
        }

        private void Extract(string folder, Item item)
        {
            string path = Resolve(folder, item.Name);
            string parent = Path.GetDirectoryName(path);
            CheckParents(parent);
            Directory.CreateDirectory(parent);
            CheckParents(parent);
            using (var input = new GZipStream(Resource(item.Key), CompressionMode.Decompress))
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = new byte[65536];
                long left = item.Size;
                int n;
                while ((n = input.Read(bytes, 0, bytes.Length)) != 0)
                {
                    if ((left -= n) < 0) throw new IOException("安装文件超出清单大小。");
                    output.Write(bytes, 0, n);
                }
                if (left != 0) throw new IOException("安装资源不完整。");
            }
        }

        private string NewStage()
        {
            CheckParents(root);
            Directory.CreateDirectory(root);
            CheckParents(root);
            string path = Path.Combine(root, "AP-" + Guid.NewGuid().ToString("N"));
            if (Exists(path)) throw new IOException("暂存目录重名，请重试。");
            return path; // deliberately no .bundle extension
        }
        private static void DeleteVerified(string stage, Inventory inventory, bool keepCache)
        {
            // No recursive deletes. Caches stay where they were, in the retired
            // (non-.bundle) directory. Never treat them as installer-owned files.
            foreach (Item item in inventory.Files.Values)
            {
                string path = Resolve(stage, item.Name);
                CheckParents(Path.GetDirectoryName(path));
                if (!Exists(path)) continue;
                VerifyFile(path, item);
                File.Delete(path);
            }
            var order = new List<string>(inventory.Dirs);
            order.Sort((a,b) => b.Length.CompareTo(a.Length));
            foreach (string d in order)
            {
                if (keepCache && d == "Contents") continue;
                string path = d == "Contents" ? Path.Combine(stage,d) : Resolve(stage,d);
                CheckParents(path);
                if (Exists(path)) Directory.Delete(path, false);
            }
            if (!keepCache) Directory.Delete(stage, false);
        }

        private string Prepare(string choice)
        {
            choice = Canonical(choice);
            if (choice == null || !current.Manifests.ContainsKey(choice))
                throw new IOException("请选择需要启用的 CAD 版本。");
            current.Files["PackageContents.xml"] = current.Manifests[choice];
            string stage = NewStage();
            Directory.CreateDirectory(stage);
            try
            {
                foreach (Item item in current.Files.Values) Extract(stage, item);
                VerifyTree(stage, current, false);
                return stage;
            }
            catch (Exception error)
            {
                DiscardNew(stage, error);
                throw;
            }
        }
        private void DiscardNew(string stage, Exception cause)
        {
            if (stage == null) return;
            try { DeleteVerified(stage, current, false); }
            catch (Exception) { throw new IOException(cause.Message + "\n未清理的暂存文件已保留在\n" + stage, cause); }
        }
        internal void Install(string choice)
        {
            RetainedPath = CleanupWarning = null;
            if (Inspect()) throw new IOException("星绘已安装，请重新检查后选择升级或卸载。");
            string stage = Prepare(choice);
            try
            {
                RequireIdle();
                CheckParents(root);
                Directory.Move(stage, Target);
            }
            catch (Exception error)
            {
                DiscardNew(stage, error);
                throw;
            }
        }
        internal void Upgrade(string choice)
        {
            if (String.IsNullOrEmpty(choice)) throw new IOException("请选择升级后启用的 CAD 版本。");
            ReplaceInstalled(choice);
        }
        internal void Uninstall() { ReplaceInstalled(null); }

        private void RequireWritable()
        {
            foreach (Item item in active.Files.Values)
            {
                string path = Resolve(Target, item.Name);
                CheckParents(Path.GetDirectoryName(path));
                if (!Exists(path) || (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                    throw new IOException("安装文件缺失或只读，请核实后重试。\n" + path);
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            }
        }
        private void CheckUnchanged(string folder)
        {
            if (VerifyTree(folder, active, true) != caches)
                throw new IOException("菜单缓存已变化，请重新检查后再操作。");
        }

        // Unlike the current release, historical payloads are NOT embedded.
        // For a standalone uninstall hold a verified recovery copy in memory
        // until the last file has been removed. Upgrades retain the full old
        // directory on disk until the new tree is published.
        private Dictionary<string,byte[]> Capture(string folder)
        {
            var copies = new Dictionary<string,byte[]>();
            foreach (Item item in active.Files.Values)
            {
                string path = Resolve(folder, item.Name);
                CheckParents(Path.GetDirectoryName(path));
                if (!Exists(path)) throw new IOException("安装文件缺失。\n" + path);
                byte[] data = File.ReadAllBytes(path);
                using (var sha = SHA256.Create())
                    if (data.LongLength != item.Size ||
                        BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "") != item.Digest)
                        throw new IOException("安装文件已变化，请重新检查。");
                copies.Add(item.Name, data);
            }
            return copies;
        }
        private void Restore(string folder, Dictionary<string,byte[]> copies)
        {
            CheckParents(folder);
            if (copies != null)
            {
                foreach (var file in copies)
                {
                    string path = Resolve(folder, file.Key);
                    string parent = Path.GetDirectoryName(path);
                    CheckParents(parent);
                    if (Exists(path)) continue;
                    Directory.CreateDirectory(parent);
                    CheckParents(parent);
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        output.Write(file.Value, 0, file.Value.Length);
                }
            }
            VerifyTree(folder, active, true);
            Directory.Move(folder, Target);
        }
        private void ReplaceInstalled(string choice)
        {
            bool upgrading = choice != null;
            RetainedPath = CleanupWarning = null;
            Inventory shown = active;
            string platform = Installed, shownCache = caches;
            if (!Inspect()) throw new IOException("未找到星绘的安装目录。");
            if (shown != null && (shown != active || platform != Installed || shownCache != caches))
                throw new IOException("安装内容已变化，请重新确认版本。");
            if (upgrading && !CanUpgrade) throw new IOException("当前版本无需升级。");
            RequireWritable();
            string old = NewStage();
            string fresh = upgrading ? Prepare(choice) : null;
            try
            {
                CheckUnchanged(Target);
                RequireIdle();
                Directory.Move(Target, old);
                Dictionary<string,byte[]> copies = null;
                try
                {
                    CheckUnchanged(old);
                    RequireIdle();
                    if (upgrading)
                    {
                        VerifyTree(fresh, current, false);
                        RequireIdle();
                        Directory.Move(fresh, Target);
                    }
                    else
                    {
                        copies = Capture(old);
                        RequireIdle();
                        DeleteVerified(old, active, HasCache);
                    }
                }
                catch (Exception error)
                {
                    try { Restore(old, copies); }
                    catch (Exception restoreError)
                    {
                        throw new IOException(error.Message + "\n未能自动还原，请保留以下目录并检查\n" +
                            old + "\n" + restoreError.Message, error);
                    }
                    throw new IOException("操作已取消，原安装已还原。\n" + error.Message.Replace(old,Target), error);
                }
            }
            catch (Exception error)
            {
                DiscardNew(fresh, error);
                throw;
            }

            // Once the replacement is live, a late lock during cleanup must
            // never remove it or silently report the upgrade as having failed.
            if (HasCache) RetainedPath = old;
            if (upgrading)
            {
                try
                {
                    CheckUnchanged(old);
                    DeleteVerified(old, active, HasCache);
                }
                catch (Exception error)
                {
                    RetainedPath = old;
                    CleanupWarning = "新版已安装，旧版暂存目录未完全清理。\n" + error.Message;
                }
            }
            active = null;
            Installed = caches = null;
        }
    }
}
