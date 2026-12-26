# 星绘 AsterPlot

**GLADIIASK × 阿星（ChatGPT）**  ·  Windows x64  ·  AutoCAD  ·  MIT

一张 DWG 里排着几十张施工图。交底时想按顺序发一本带书签的 PDF，报审时又得拆成一张一份，文件名还要带图号和图名。星绘把这两件事放进 AutoCAD 的同一张打印清单。

Batch plot multiple drawing frames in a DWG to a bookmarked PDF or separate files named from title blocks. The interface is in Simplified Chinese.

| 我想做什么 | 在 CAD 输入 | 操作 |
| --- | --- | --- |
| 把一批图合成一本 | `XDY` | 框选范围，核对顺序和纸型，选合并 PDF |
| 让文件名跟着标题栏走 | `XDYLIB` | 选完整图框块，框住图号和图名，保存规则 `A_C` |
| 一张图导出一个文件 | `XDYK` | 选择已登记的图框，核对图签，选仅分图 PDF |

## 先试三张样图

1. 参照 [构建指南](docs/BUILD.md) 生成插件和 PDF 运行组件。已经有完整免安装包的用户可以直接使用。
2. 在支持的 AutoCAD 中执行 `NETLOAD`，加载对应年份的 DLL。将 `runtime` 和 `AsterPlot-Demo.dxf` 保留在 DLL 旁边。
3. 输入 `XDYCS`。检查生成的三页 PDF，顺序应为 A3 横向、A4 纵向、A2 横向。
4. 试图框型时，打开 [图框样图](examples/AsterPlot-Frames.dxf)，在 `XDYLIB` 中导入 [演示模板](examples/AsterPlot-Frames.xml)。输入 `XDYK` 后直接回车，预期得到 `01_SITE PLAN.pdf`、`02_FLOOR PLAN.pdf`、`10_DETAIL.pdf`。

样图均为程序生成。第一次处理正式工程前，建议先在图纸副本上预览并量测成品比例。

## 两种常用工作流

**通用型**　直接回车可遍历模型和布局。悬停清单行可定位图框，打印前可排除页面、调整排序、修改纸型、选择打印样式。支持单张、合并、合并并保留分图。

**图框型**　用图框局部坐标识别标题栏。多行图名从上到下读，同一行从左向右拼接。图号保留前导零。重合且内容相同的文字只取一次，遇到同位异文会提示核对。

| 图号 A | 图名 C | 图幅 T | 规则 | 输出 |
| --- | --- | --- | --- | --- |
| 09 | 一层平面图 | A3 | `A_C` | `09_一层平面图.pdf` |
| 02A | 节点详图 | A2 | `建施_A_C_T` | `建施_02A_节点详图_A2.pdf` |

[命令和出图细节](docs/USAGE.md) · [构建与验证](docs/BUILD.md) · [参与贡献](CONTRIBUTING.md)

## 兼容范围

| AutoCAD x64 | 加载方式 |
| --- | --- |
| 2010 | 独立的 .NET Framework 3.5 版，每次启动后用 `NETLOAD` 加载 |
| 2014、2018、2021、2024 | 各自编译的 DLL |
| 2022、2023 | 复用 2021 DLL，尚待对应宿主实测 |

本仓库基于 0.3.2。日常验收环境为天正建筑 V7.0 与 AutoCAD 2021。公开构建使用随插件部署的 PDF 运行组件，不查找开发者机器上的 Python。跨版本编译和离线测试不代表所有年份均已实机验证。

工具只输出 PDF。天正自定义文字需要本机能解析相应对象。扫描图、文字轮廓、隐藏内容和外部参照中的文字可能无法提取。需要按图量尺时请指定比例并核对预览。

## 由来和致谢

[GLADIIASK](https://github.com/GLADIIASK) 提出日常出图需求、设计操作流程并完成 CAD 实测验收。阿星（ChatGPT）作为 AI 协作者参与编程、测试与文档整理。

通用型与图框型的操作流程参考了 MSTEEL 批打印的使用体验。感谢原作者。星绘独立实现，运行时无需安装 MSTEEL。

感谢 CPython 和 pypdf 等开源项目。希望这份来自一线绘图工作的工具，也能为其他人省下核对图纸和逐张改名的时间。

[MIT 许可](LICENSE) · [第三方说明](THIRD_PARTY.md)
