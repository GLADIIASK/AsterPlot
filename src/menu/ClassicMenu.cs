// Optional pull-down menu builder and independent reader. Never include this console
// program in the runtime plug-in. No AutoCAD process, COM or profile access is used.
// Compile x64 with the chosen product's AcCui.dll and .NET Framework 4.x csc:
// csc /nologo /codepage:65001 /platform:x64 /r:"...\AcCui.dll" ClassicMenu.cs
// ClassicMenu.exe "...\AcCui.dll" create|check "...\AsterPlot.cuix"
// Create once with the 2014 API. Check in separate 2014 / 2018 / 2021 / 2024 processes.
using System;
using System.Collections.Specialized;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.Customization;

internal static class ClassicMenu
{
    const string Group = "ASTERPLOT";
    const string Caption = "星绘";
    const string MenuId = "ID_ASTERPLOT_PULLDOWN";
    const string Alias = "POP16";
    static readonly string[] Commands = { "XDY", "XDYK", "XDYLIB", "XDYT", "XDYS", "XDYW", "XDYCS", "XDYSET" };
    static readonly string[] Labels = {
        "批打印到 PDF（通用型）", "图框型批打印", "图框信息库", "同款图框", "手选图框", "逐张框取", "样图自检", "小图框过滤设置"
    };

    static void Require(bool ok, string field)
    {
        if (!ok) throw new InvalidDataException("Unexpected " + field);
    }

    static string ActionAt(int i) { return "^C^C" + Commands[i] + ";"; }
    static string LabelAt(int i) { return Labels[i] + "    " + Commands[i]; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Create(string file)
    {
        Require(typeof(CustomizationSection).Assembly.GetName().Version.Major == 19,
            "writer version (build with the 2014 API)");
        if (File.Exists(file) || Directory.Exists(file))
            throw new IOException("Output already exists. This tool does not replace any menu.");
        var section = new CustomizationSection();
        section.MenuGroupName = Group;
        section.MenuGroupDisplayName = Caption;
        var aliases = new StringCollection { Alias };
        var actions = new MacroGroup(Group, section.MenuGroup);
        var menu = new PopMenu(Caption, aliases, MenuId, section.MenuGroup);
        for (int i = 0; i < Commands.Length; ++i)
        {
            var macro = new MenuMacro(actions, Labels[i], ActionAt(i), "ID_ASTERPLOT_" + Commands[i]);
            var item = new PopMenuItem(macro, LabelAt(i), menu, -1);
            item.ElementID = "ID_ASTERPLOT_ITEM_" + Commands[i];
        }
        Require(section.SaveAs(file), "SaveAs result");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Check(string file)
    {
        Require(File.Exists(file), "menu path");
        var section = new CustomizationSection(file);
        Console.WriteLine("Offline reader: " + typeof(CustomizationSection).Assembly.GetName().FullName);
        Require(section.MenuGroupName == Group && section.MenuGroupDisplayName == Caption, "group");
        Require(section.Workspaces.Count == 0 && section.PartialCuiFiles.Count == 0, "workspace or nested menu");
        Require(section.MenuGroup.MacroGroups.Count == 1 &&
            section.MenuGroup.MacroGroups[0].MenuMacros.Count == Commands.Length, "macro count");
        Require(section.MenuGroup.PopMenus.Count == 1, "menu count");
        var menu = section.MenuGroup.PopMenus[0];
        Require(menu.Name == Caption && menu.ElementID == MenuId && menu.TopLevelMenu &&
            menu.Aliases.Count == 1 && menu.Aliases[0] == Alias, "top-level pull-down");
        Require(menu.PopMenuItems.Count == Commands.Length, "item count");
        Console.WriteLine("Group={0}  Name={1}  Alias={2}  TopLevelMenu={3}", Group, menu.Name, Alias, menu.TopLevelMenu);
        for (int i = 0; i < Commands.Length; ++i)
        {
            var item = menu.PopMenuItems[i] as PopMenuItem;
            Require(item != null && item.Name == LabelAt(i) &&
                item.ElementID == "ID_ASTERPLOT_ITEM_" + Commands[i], "item " + i);
            var macro = item.MenuMacroReference;
            Require(macro != null && macro.ElementID == "ID_ASTERPLOT_" + Commands[i] &&
                macro.macro.Name == Labels[i] && macro.macro.Command == ActionAt(i), "command " + i);
            Console.WriteLine("{0} -> {1}", item.Name, macro.macro.Command);
        }
        Console.WriteLine("PASS: standalone CUIX structure and command links. No AutoCAD session or menu loading.");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            if (args.Length != 3 || (args[1] != "create" && args[1] != "check"))
                throw new ArgumentException("Usage: ClassicMenu.exe path-to-AcCui.dll create|check output.cuix");
            string file = Path.GetFullPath(args[2]);
            Require(Path.GetFileName(file) == "AsterPlot.cuix", "output name");
            // Resolve only the exact compiled SDK dependency in this offline tool.
            // Keep installed Autodesk binaries outside the distribution folder.
            Assembly api = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            Require(api.GetName().Name == "AcCui", "SDK assembly name");
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
            {
                return String.Equals(e.Name, api.FullName, StringComparison.OrdinalIgnoreCase) ? api : null;
            };
            if (args[1] == "create") Create(file);
            Check(file);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
