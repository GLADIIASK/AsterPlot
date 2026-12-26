# 第三方组件

星绘自身源码使用 [MIT 许可](LICENSE)。下列组件各自保留原有许可。仓库不附带 AutoCAD、天正、Python 或 pypdf 的二进制文件。

| 组件 | 用途 | 来源与许可文件 |
| --- | --- | --- |
| CPython 3.12 x64 | PDF 子进程 | [Python](https://www.python.org/) 安装目录中的 LICENSE.txt，构建时复制为 runtime/licenses/CPython.txt |
| pypdf | PDF 校验、合并、书签与页面信息 | [pypdf](https://github.com/py-pdf/pypdf) 的 BSD-3-Clause 许可，构建时复制为 runtime/licenses/pypdf.txt |
| Expat、Unicode、zlib | Python 运行组件 | [Expat](tools/notices/Expat.txt)、[Unicode](tools/notices/Unicode.txt)、[zlib](tools/notices/zlib.txt) |
| AutoCAD 托管程序集、AcCui 与 AdWindows | 编译和运行 CAD 插件 | 使用者从自己的 AutoCAD 环境提供。构建不复制这些程序集 |
| .NET Framework、Visual C++ 运行库 | Windows 执行环境 | 由使用者的系统提供 |

运行组件构建脚本从本机安装中选择解释器、扩展模块、标准库和 pypdf，生成隔离的 runtime 目录及 NOTICE.txt。分发构建物时保留项目 LICENSE 和完整 runtime 许可文件。更换解释器或组件版本后应重新核对第三方许可与测试结果。
