# 从源码构建

在 Windows x64 的仓库根目录使用 Windows PowerShell 5.1 或 PowerShell 7。构建输出默认在 `build`，源代码位于 `src`。以下示例使用系统 .NET Framework 的 C# 编译器。

## 1. 无需安装 CAD 的离线检查

```powershell
.\tools\Test.ps1
```

运行合成图框、文字排序、文件名与打印比例测试。测试不打开 DWG，也不会提交打印任务。

## 2. 选择 AutoCAD 年份

使用自己安装的 AutoCAD 托管程序集。构建脚本默认选择 2021，默认查找 Program Files 下的标准目录。路径不同时，通过对应的 `-Ac年份` 参数传入含程序集的文件夹。

```powershell
.\tools\Build.ps1 -Versions 2021 -SkipMenu
```

支持独立编译的年份为 2010、2014、2018、2021、2024。2022 与 2023 使用 2021 DLL。重建时请指定新的 `-Out` 输出目录，避免覆盖已加载的文件。

- 需要 .NET Framework 4.x x64 编译器、WPF 和 Windows Forms。2010 另需 .NET Framework 3.5、CLR 2 及相应的引用程序集。
- AutoCAD 2014 及以后使用 acdbmgd、acmgd、accoremgd、AdWindows。2010 无需 accoremgd。
- 可选经典菜单需要 2014 版 AcCui 写入。没有该依赖时用 `-SkipMenu`，仍可输入命令使用插件。

## 3. 配置 PDF 运行组件

使用完整版 Windows x64 CPython 3.12，包含标准库、DLLs 和 LICENSE.txt。建议单独创建虚拟环境。下列命令以默认的 build/portable 目录为例。

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe .\tools\build_runtime.py
.\.venv\Scripts\python.exe .\tools\test_runtime.py
```

构建脚本不会自行联网。它从本机 Python 和已安装的 pypdf 中复制必需文件与许可，并将演示 DXF 放在 DLL 旁边。指定其他输出时，在两个 Python 命令末尾追加同一个 portable 目录路径。脚本要求该目录下尚无 runtime 子目录和演示图。

即使只需要单页 PDF，页面校验也需要运行组件。运行测试会创建四页临时矢量 PDF，检查中文路径、页面尺寸、内容流与书签。

## 4. 在 CAD 中试用

将整个 `build/portable` 目录保存在可读位置，在 CAD 执行 `NETLOAD`，选择对应的 DLL。不要在同一 CAD 会话中混用不同版本。执行 `XDYCS` 验证样图，详见[操作说明](USAGE.md)。遵循本机加载安全策略。

## 5. 可选的完整安装器

只有在具备五套编译引用和 2014 菜单写入依赖时才需要这一步。从全新的输出目录开始。以下示例假定已按第 3 节准备虚拟环境。

```powershell
.\tools\Build.ps1 -All -Out .\build\full
.\.venv\Scripts\python.exe .\tools\build_runtime.py .\build\full
.\.venv\Scripts\python.exe .\tools\test_runtime.py .\build\full
.\tools\Build-Setup.ps1 -Payload .\build\full
```

预期输出 `build/AsterPlot-0.3.2-Local-Setup.exe`，该安装器未签名。脚本会校验完整文件清单和七个 CAD 年份的启用组合。若缺菜单，请先用 `tools/Build-Menu.ps1 -All -Out .\build\full` 单独检查。

自编安装器只包含本次构建的文件清单，不包含历史发行包的校验记录。不同来源的同版本安装器也可能不互认。更换构建时先保存工作、关闭 CAD，使用原安装器卸载旧构建，再安装新的构建。保留对应安装器供以后卸载。不要手工覆盖已安装的 DLL。

## 验证范围

公开源码整理自 0.3.2。与原开发环境相比，公开版只加载插件旁的 PDF 组件，提供独立构建脚本和合成测试，不依赖私有图纸和旧版归档。公开源码的编译和离线检查不能替代在目标 CAD 年份验证菜单、图框、预览与成品 PDF。
