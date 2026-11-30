# CHM 页匠 v3.5.1

把 Word 书稿装订成 CHM 手册的桌面工具。
*A desktop tool that binds a Word manuscript into a CHM manual.*

- 绿色版 / Portable: `ChmYeJiang-3.5.1-win-x64.zip`
- 安装包 / Installer: `ChmYeJiang-3.5.1-installer.zip`（免管理员 / no admin required）
- 源码 / Source: 本仓库（只含源码，运行时依赖见 `docs/BUILD.md`）

---

## 中文

### 这一版能做什么

**Word → CHM**

- 按标题自动分页：默认**每个标题一页**（切页层级可调 1–8）
- 目录最深 **8 级**，自动生成 `.hhc` 侧栏树
- 保留 Word 格式：
  - 字符：粗体 / 斜体 / 下划线 / 删除线 / 上下标 / **字体 / 字号 / 字色 / 高亮底纹**
  - 段落：对齐 / **首行缩进 / 左右缩进 / 行距 / 段前后距 / 段落底纹**
  - 格式来源按 Word 的继承链合并：文档默认 → 段落样式 → 字符样式 → 直接格式
- 表格：合并单元格（跨行/跨列）、按内容自动列宽、不出滚动条、**长表格自动拆页并重复表头**
- 图片：自动嵌入，超过 1200px 等比缩小，PNG 优化 / JPEG 重压
- 提示框：Word 里的 1×1 边框表格识别为提示框样式
- **全文搜索索引**：包含中文单字 + 二元分词补丁的 `chmcmd`，`hh.exe` 的搜索页可用
- **页面 GBK 输出**：同时写 `<meta charset>` 与 `<meta http-equiv>`，`.hhp` 声明 `Language=0x804`，手机/老阅读器不乱码；生僻字自动写成 `&#NNNN;` 实体，不丢字

**CHM → 工作区**

- 解包 CHM、生成目录/索引、重打包
- 结构校验（页面数、目录条数、文件一致性）、死链检查
- 跨工作区查找替换、文件重命名（自动改引用）
- 目录编辑器：增删项、调层级、**插入空白页（5 种模板）**、删除页面文件（删前统计引用）

**编辑**

- 三栏：目录/文件 ｜ 预览 ｜ 源码
- **改字模式**：直接在预览里改正文，格式栏含粗体/斜体/下划线、字体、磅值字号、字色、底纹、对齐、项目符号、编号、表格、横线、撤销
- 源码编辑器带行号，撤销/重做，GBK/UTF-8 自动识别
- 导出 PDF（Edge 无头打印）
- 现代 / 经典两套主题，可保存窗口位置与最近工作区

### 系统要求

- Windows 10 / 11 x64
- .NET 10 运行时（安装包与绿色版都需要；不需要 SDK）
- 导出 PDF 需要 Microsoft Edge
- 预览需要 WebView2 运行时（Win11 自带，Win10 多数已随 Edge 安装）

### 安装

1. **绿色版**：解压即用，运行 `ChmYeJiang.exe`
2. **安装包**：解压后双击 `安装.cmd`，装到 `%LOCALAPPDATA%\Programs\ChmYeJiang`，会建开始菜单与桌面快捷方式，可正常卸载

### 已知问题

| 问题 | 说明 |
|---|---|
| 公式 / 分栏 / 文本框 / 艺术字 / 页眉页脚 / 批注修订 | 不转换（HTML 无对应结构，按设计丢弃） |
| 内嵌 OLE 对象 | 只能输出 `[内嵌对象]` 占位，内容无法还原 |
| 页数是近似值 | 按「每页约 N 字」模拟 Word 分页（默认 1100 字 ≈ Word 一页），不是逐行排版，实际页数会有出入 |
| 构建耗时 | 22 万字（约 330 页）的书约 **16 秒**，其中 Word 解析 12 秒、CHM 压缩 4.4 秒 |
| CHM 全文搜索 | 只有 Windows 自带的 `hh.exe` 用索引；部分第三方/手机阅读器不读 `$FIftiMain` |
| 安装器快捷方式 | 开发环境无法写 `HKCU`/`%APPDATA%`，注册表登记与快捷方式这段未在开发机验证 |

### 许可提示

本仓库代码为 MIT。生成的 CHM 使用了 GPL 的 `chmcmd`（Free Pascal）；若你在 Release 里打包该二进制，需一并提供对应源码，详见 `THIRD-PARTY-NOTICES.md`。

---

## English

### What it does

**Word → CHM**

- Page-per-heading splitting (level 1–8, default: every heading starts a page)
- Up to **8 levels** of table of contents, emitted as an `.hhc` tree
- Word formatting is preserved:
  - Characters: bold / italic / underline / strike / super-subscript, **font family / size / colour / highlight**
  - Paragraphs: alignment, **first-line & left/right indent, line spacing, space before/after, shading**
  - Properties are merged along Word's inheritance chain: document defaults → paragraph style → character style → direct formatting
- Tables: merged cells (colspan/rowspan), content-based column widths, no scrollbars, **long tables split across pages with a repeated header**
- Images: embedded automatically, downscaled above 1200 px, PNG optimised / JPEG recompressed
- Callouts: Word's 1×1 bordered tables become callout boxes
- **Full-text search index** built by a patched `chmcmd` with CJK single-character + bigram tokenisation
- **GBK page output** with both `<meta charset>` and `<meta http-equiv>`, plus `Language=0x804` in the `.hhp`, so phone/legacy viewers don't garble text. Characters outside GBK are written as `&#NNNN;` entities, so nothing is lost.

**CHM → workspace**

- Unpack a CHM, rebuild its TOC/index, repack
- Structural verification, dead-link check
- Cross-workspace search & replace, file rename with reference rewriting
- TOC editor: add/remove items, change level, **insert a blank page from 5 templates**, delete a page file (with reference counting)

**Editing**

- Three panes: files/TOC | preview | source
- **Direct text editing in the preview** with a formatting bar: bold/italic/underline, font, point size, colour, highlight, alignment, bullets, numbering, table, horizontal rule, undo
- Source editor with line numbers, undo/redo, UTF-8/GBK auto-detection
- PDF export via headless Edge
- Modern/Classic themes, window geometry and recent workspaces remembered

### Requirements

- Windows 10 / 11 x64
- .NET 10 **runtime** (both zip and installer; no SDK needed)
- Microsoft Edge for PDF export
- WebView2 runtime for the preview (bundled with Win11, usually present on Win10)

### Install

1. **Portable**: unzip and run `ChmYeJiang.exe`
2. **Installer**: unzip, run `安装.cmd`; installs to `%LOCALAPPDATA%\Programs\ChmYeJiang` with Start-menu and desktop shortcuts, uninstallable from Settings

### Known issues

| Issue | Notes |
|---|---|
| Equations / columns / text boxes / WordArt / headers / footers / comments / tracked changes | Not converted (no HTML equivalent) |
| Embedded OLE objects | Only a `[内嵌对象]` placeholder is emitted |
| Page count is approximate | Simulated by characters-per-page (default 1100 ≈ one Word page); not line-accurate |
| Build time | A 220k-character (≈330-page) book takes about **16 s** (12 s Word parsing, 4.4 s CHM compression) |
| CHM search index | Only Windows `hh.exe` uses `$FIftiMain`; some third-party/mobile readers ignore it |
| Installer shortcuts | The dev machine cannot write `HKCU`/`%APPDATA%`, so shortcut and registry registration are unverified there |

### Licence note

Repository code is MIT. Generated CHMs rely on GPL-licensed `chmcmd` (Free Pascal); if you bundle that binary in a release, provide the corresponding source — see `THIRD-PARTY-NOTICES.md`.
