# 从源码构建 CHM 页匠

面向想自己编译、改代码或打包发布的人。**只想用软件的话，直接下 Release 里的 zip 就行。**

- [0. 你需要什么](#0-你需要什么)
- [1. 三步跑起来](#1-三步跑起来)
- [2. 依赖详解](#2-依赖详解)
- [3. 构建与发布](#3-构建与发布)
- [4. 跑一次真实转换](#4-跑一次真实转换)
- [5. 自测清单](#5-自测清单)
- [6. 打安装包](#6-打安装包)
- [7. 常见报错](#7-常见报错)
- [8. 目录结构](#8-目录结构)

---

## 0. 你需要什么

| 依赖 | 版本 | 用途 | 是否入库 |
|---|---|---|---|
| Windows | 10 / 11 x64 | — | — |
| .NET SDK | **10.0** | 编译 WPF 前端 | 否（自己装） |
| Python | **3.12 嵌入式版** | 跑转换脚本 | 否（`tools/python/`，被 .gitignore） |
| 7-Zip | 任意近期版本 | 解包 CHM | 否（`tools/7z.exe`、`7z.dll`） |
| chmcmd | FPC 3.2.2 | 编译 CHM | 否（`tools/chmcmd.exe`） |
| Microsoft Edge | 任意 | 导出 PDF（可选） | 系统自带 |
| WebView2 运行时 | — | 预览、改字模式（可选） | 系统多数已有 |

---

## 1. 三步跑起来

```powershell
# ① 依赖（一次性，约 5 分钟）
#   见第 2 节，把 tools/python、tools/7z.exe、tools/7z.dll、tools/chmcmd.exe 放好

# ② 构建
cd "路径\CHM页匠\app"
dotnet build -c Release

# ③ 跑
bin\Release\net10.0-windows\ChmYeJiang.exe
```

发布版（可直接拷走）：

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o ..\dist\ChmYeJiang
```

也可以直接跑仓库根目录的 `build.ps1`，等价于上面两步。

---

## 2. 依赖详解

### 2.1 Python 3.12（嵌入式）

```powershell
cd "路径\CHM页匠"
Invoke-WebRequest https://www.python.org/ftp/python/3.12.8/python-3.12.8-embed-amd64.zip -OutFile py.zip
Expand-Archive py.zip -DestinationPath tools\python -Force
Remove-Item py.zip

# 打开 site-packages 支持（关键一步，不改就永远装不上包）
$pth = "tools\python\python312._pth"
(Get-Content $pth) -replace '^#\s*import site', 'import site' | Set-Content $pth -Encoding ASCII

# 装依赖
tools\python\python.exe -m ensurepip
tools\python\python.exe -m pip install python-docx lxml pillow
```

验证：

```powershell
tools\python\python.exe -c "import docx, lxml, PIL; print('deps ok')"
```

> 若 `ensurepip` 报错（某些精简包没有），改用
> `Invoke-WebRequest https://bootstrap.pypa.io/get-pip.py -OutFile gp.py; tools\python\python.exe gp.py`。

### 2.2 7-Zip

从 <https://www.7-zip.org/> 下载 Windows x64 版，把安装目录里的 **`7z.exe` 和 `7z.dll`** 两个文件
复制到 `tools/`。只需要这两个，不用装 7-Zip 本身。

> 程序只用它来**解包 CHM**（读取 `ITSF/PMGL` 结构时先整包解到临时目录）。生成 CHM 不需要它。

### 2.3 chmcmd（CHM 编译器）

**这是本项目唯一需要自己编译的依赖。** 原因：原版 `chmcmd` 处理中文全文检索有缺陷，
我们把连续中文当成一个单词，导致生成的 CHM 用 `hh.exe` 搜不到中文。

`tools/patches/` 里是改好的源码副本（基于 FPC 3.2.2 的 `packages/chm`），改动说明见
[`tools/patches/README.md`](../tools/patches/README.md)。

```powershell
# 取 FPC 源码
git clone --depth 1 --branch release_3_2_2 https://gitlab.com/freepascal.org/fpc/source.git fpc-src

# 覆盖成打过补丁的版本
Copy-Item tools\patches\*.pas fpc-src\packages\chm\src\ -Force
Copy-Item tools\patches\*.lpr fpc-src\packages\chm\src\ -Force
Copy-Item tools\patches\*.inc fpc-src\packages\chm\src\ -Force

# 编译（需要 fpc 3.2.2 在 PATH 里）
cd fpc-src\packages\chm\src
fpc -Mobjfpc -Sh chmcmd.lpr
Copy-Item chmcmd.exe "路径\CHM页匠\tools\" -Force
```

**不想折腾的话**：从任意 FPC 3.2.2 发行版的 `bin\i386-win32\chmcmd.exe` 复制过来即可，
功能正常，只是中文全文检索不准（不影响正文、目录、图片）。

验证：

```powershell
tools\chmcmd.exe --help
```

---

## 3. 构建与发布

```powershell
cd app

# 调试构建
dotnet build

# 发布（依赖系统 .NET 10 运行时，约 45 MB）
dotnet publish -c Release -r win-x64 --self-contained false -o ..\dist\ChmYeJiang

# 发布（自带运行时，约 150 MB，用户无需装 .NET）
dotnet publish -c Release -r win-x64 --self-contained true -o ..\dist\ChmYeJiang-standalone
```

产物目录里 `ChmYeJiang.exe` 是入口，`tools\`、`python\` 会被自动复制过去
（`ChmYeJiang.csproj` 里用 `Condition="Exists(...)"` 控制：缺哪个就跳过哪个）。

**所以：`tools/` 下准备好了什么，发布产物里就带什么。** 依赖没放全，产物就会缺能力。

---

## 4. 跑一次真实转换

```powershell
$exe = "dist\ChmYeJiang\ChmYeJiang.exe"

# Word → CHM（默认：每个标题一页、目录 8 级、GBK 页面、全文检索）
& $exe --cli 书.docx -o build\out --title "我的手册"

# 只生成页面不打包
& $exe --cli 书.docx -o build\out --split 8 --toc 8

# CHM → 工作区
& $exe --import build\out\book.chm -o build\ws

# 结构校验（页面数、目录条数、文件一致性）
& $exe --verify build\out

# 导出 PDF（需要 Edge）
& $exe --pdf build\out -o build\out\book.pdf

# 站内搜索 / 批量替换 / 死链检查
& $exe --search build\ws --find 关键词
& $exe --replace build\ws --find 旧词 --with 新词 --ext "*.html" --apply
& $exe --check-links build\ws
```

每次构建都会在输出目录留一个 **`build-args.txt`**，里面是真正传给转换器的参数——
排查"为什么参数没生效"先看它。

---

## 5. 自测清单

程序带了一组 `--uitest-*` 入口，都是**无界面**跑完就退出，适合改完代码自检：

```powershell
$exe = "dist\ChmYeJiang\ChmYeJiang.exe"
$ws  = "build\selftest"

# 准备一个工作区
& $exe --uitest-import build\out\book.chm -o $ws

# 界面/功能断言（返回 0 表示通过）
& $exe --uitest-layout          # 预览在中、源码在右
& $exe --uitest-fmtbar          # 格式栏按钮齐全（含 ul/ol）
& $exe --uitest-toolbar         # 工具栏不溢出
& $exe --uitest-filelist $ws s005.html
& $exe --uitest-linenums $ws s005.html
& $exe --uitest-toccollapse $ws
& $exe --uitest-wysiwyg $ws s005.html 标记文字
& $exe --uitest-format $ws s005.html
& $exe --uitest-templates $ws
& $exe --uitest-delpage $ws
& $exe --verify $ws
```

全部退出码为 0 即通过。

---

## 6. 打安装包

安装包 = `dist\installer\` 里的脚本 + `payload\`（就是要分发的文件）。

```powershell
# ① 先发布最新产物
cd app
dotnet publish -c Release -r win-x64 --self-contained false -o ..\dist\ChmYeJiang
cd ..

# ② 刷新 payload
Remove-Item dist\installer\payload -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory dist\installer\payload | Out-Null
Copy-Item dist\ChmYeJiang\* dist\installer\payload -Recurse -Force

# ③ 重新打包
$ver = "3.5.1"
Compress-Archive -Path dist\installer\* -DestinationPath "dist\ChmYeJiang-$ver-installer.zip" -Force
Compress-Archive -Path dist\ChmYeJiang\* -DestinationPath "dist\ChmYeJiang-$ver-win-x64.zip" -Force
```

安装脚本的行为（`dist\installer\Install.ps1`）：

- 复制到 `%LOCALAPPDATA%\Programs\ChmYeJiang`
- 创建开始菜单 + 桌面快捷方式
- 写入 `HKCU\...\Uninstall\ChmYeJiang`（可在"应用和功能"里卸载）
- 全程**不需要管理员权限**

试装（不影响系统）：

```powershell
powershell -ExecutionPolicy Bypass -File dist\installer\Install.ps1 `
  -TargetDir "$env:TEMP\cy-test" -NoShortcuts -NoRegister
powershell -ExecutionPolicy Bypass -File dist\installer\Uninstall.ps1 `
  -TargetDir "$env:TEMP\cy-test" -Yes
```

---

## 7. 常见报错

| 现象 | 原因 | 解决 |
|---|---|---|
| `找不到可用的 Python` | `tools/python/python.exe` 不存在，或 `._pth` 没开 `import site` | 重做 2.1 |
| `pip install lxml` 失败 | 嵌入式 Python 缺少头文件，尝试了源码编译 | 用 `--only-binary=:all:` 装预编译 wheel |
| `找不到 chmcmd.exe` | 没放 `tools/chmcmd.exe` | 见 2.3 |
| 编译 chmcmd 报 `Identifier not found "rtlString"` | 用了上游原版 `chmcmd.lpr` | 用 `tools/patches/chmcmd.lpr` |
| 生成的 CHM 在老阅读器里乱码 | 页面编码或 `Language` 缺失 | 构建页勾「页面用 GBK」；确认 `.hhp` 里有 `Language=0x804` |
| 生成的 CHM 在 `hh.exe` 搜不到中文 | 用的是原版 chmcmd | 用 2.3 的补丁版 |
| `--pdf` 报 `找不到 Microsoft Edge` | 系统没装 Edge 或路径特殊 | 设置里手动指定 `msedge.exe` |
| 程序启动后空白/预览不显示 | 缺 WebView2 运行时 | 装 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) |
| 界面上参数改了但构建没变 | 参数被下限/上限夹住 | 看输出目录的 `build-args.txt` |
| PowerShell 脚本报「字符串缺少终止符」 | 文件丢了 UTF-8 BOM | 用 `[IO.File]::WriteAllText($p,$t,(New-Object Text.UTF8Encoding($true)))` 重写 |
| 构建到一半没反应 | 等 chmcmd 压缩（大书 5–10 秒） | 看进度条；超过 60 秒看日志 |
| 路径太长报错 | Windows 260 字符限制 | 换短路径，或开启 `LongPathsEnabled` |

---

## 8. 目录结构

```
CHM页匠/
├─ app/                     WPF 前端（.NET 10）
│  ├─ MainWindow.xaml(.cs)  主窗口：编辑/构建两页
│  ├─ Services/             构建、设置、目录、索引、文本编码、主题…
│  ├─ Views/                对话框（查找替换、目录编辑、设置、模板…）
│  ├─ Themes/Classic.xaml   经典主题模板
│  └─ Assets/app.ico        应用图标
├─ tools/
│  ├─ docx2html.py          Word → HTML（样式继承、分页、GBK、图片压缩）
│  ├─ make_hhp.py           生成 .hhp/.hhc 并调用 chmcmd
│  ├─ chm_import.py         CHM → 工作区
│  ├─ verify_chm.py         结构校验
│  ├─ make_print_html.py    打印用 HTML（PDF 导出前）
│  ├─ chm_reader.py         CHM 读取（ITSF/PMGL 解析）
│  ├─ patches/              chmcmd 中文检索补丁（FPC 源码修改副本）
│  ├─ python/               [不入库] Python 运行时
│  ├─ 7z.exe, 7z.dll        [不入库] 解包 CHM
│  └─ chmcmd.exe            [不入库] CHM 编译器
├─ docs/                    构建说明、发布说明、截图
├─ reports/                 开发过程中的调研笔记
├─ dist/                    [不入库] 发布产物与安装包
└─ build.ps1                一键构建脚本
```

---

## 许可

仓库代码 MIT（见 `LICENSE`）。第三方依赖的许可见 `THIRD-PARTY-NOTICES.md`；
其中 **chmcmd 属 GPL**，发布带该二进制的包时需一并提供源码（`tools/patches/` 即为此准备）。
