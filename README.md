# CHM 页匠（Word → CHM 构建 / CHM 解包重打包）

目标：把结构良好的 Word 文档转成 CHM，以及能对现成 CHM 做内容修改后重新打包。
**当前阶段：验证「Word 结构 → HTML 页面树」的还原是否忠实，尚未接入 CHM 打包。**

## 目录

```
群友无限融合流规则书V03.10.docx   样本源文档（A 类：标题样式齐全，8 级）
tools\
  docx_probe.py        结构探测：标题层级/表格/图片/域/书签/字号分布
  docx_deep_probe.py   深挖：VML 图形、表格尺寸、编号定义、内部链接
  docx2html.py         转换器：docx -> 静态 HTML 站（按标题切页）
  verify_html.py       校验：标签计数一致性 + 内部链接完整性
build\html\            转换产物（index.html 入口，s001..s067 正文）
reports\
  文档结构探测报告.md   样本结构分析结论
  docx_probe.json      探测原始数据（含 185 条标题树）
  shots\               页面截图（Edge headless 生成）
```

## 用法

```powershell
$py='C:\Users\Administrator\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$env:PYTHONIOENCODING='utf-8'

# 1. 先探测结构
& $py tools\docx_probe.py "群友无限融合流规则书V03.10.docx" --tree 60 --json reports\docx_probe.json
& $py tools\docx_deep_probe.py "群友无限融合流规则书V03.10.docx"

# 2. 转 HTML
& $py tools\docx2html.py "群友无限融合流规则书V03.10.docx" -o build\html `
      --split-level 3 --toc-depth 4 --max-chars 12000 --min-chars 400

# 3. 校验
& $py tools\verify_html.py build\html

# 4. 看效果
start build\html\index.html
```

## 转换规则（当前实现）

| Word | HTML |
|---|---|
| 大纲级别/标题样式 | `h1..h8`，锚点 `h-1-3-2`（层级编号，避开中文 id） |
| 级别 ≤ `--split-level` | 新开一页 `s0NN.html`；更深级别留在页内 |
| 超长页 > `--max-chars` | 自动按下一级标题再切（自适应下钻） |
| 过短页 < `--min-chars` | 合并进相邻页，避免"点进去只有一行"的空页 |
| 普通段落 | `<p>`，居中/右对齐转 class |
| 编号列表 | 连续同 `numId` 合并成 `<ul>/<ol>`，按 `ilvl` 嵌套；Symbol 字形项目符号按 bullet 处理 |
| 表格 | `<table>` + `colgroup` 列宽；`gridSpan`→colspan，`vMerge`→rowspan；外包 `overflow-x:auto` |
| 1×1 表格 | 转 `.callout` 提示框（原文档大量用它做底板） |
| VML `v:rect`（338 个） | 识别为水平线 → `<hr>` |
| 内嵌图片 | 复制到 `assets/`，按 EMU 换算显示宽度，超宽按 900px 上限 |
| 书签超链接 | 书签名 → 最近标题锚点 → `s0NN.html#anchor` |
| 域 / 页眉页脚 / 分页符 | 丢弃（本样本无域） |

## 本次转换结果（样本：218,506 字）

| 指标 | 结果 |
|---|---|
| 页面 | 67 页（中位 2,718 字，最大 10,676 字） |
| 标题 | 185 / 185 全部落地 |
| 表格 | 67 表格 + 17 提示框（= 84，与源一致） |
| 横线 | 338 / 338 |
| 图片 | 7 / 7（2 个 EMF 在 docx 里未被引用） |
| 内部链接 | 12 条解析成功，1 条失效 |
| 正文覆盖率 | 217,618 / 218,506 = 99.6% |
| 校验 | 5 / 6 通过（唯一失败项是源文档自身的坏链接） |

## 已知问题

1. **源文档有 1 个坏书签**：`_超凡神圣` 被链接但不存在（Word 里删了书签没删链接）。
   需要在 Word 里重新指向「超凡神圣」小节，或由转换器做模糊匹配兜底。
2. **宽表**：存在 20 列 / 11 列表格，CHM 页宽会溢出，目前靠横向滚动；后续可加"紧凑版式/转置"选项。
3. **EMF/WMF**：若被引用需转 PNG（.NET `Metafile` 或 WPF 渲染），当前样本未触发。
4. **未做视觉核对**：机器上没有视觉模型，截图只作留档，需人工扫一眼。

## 下一步

- [ ] 把 `docx2html.py` 的规则移植到 C#（`DocumentFormat.OpenXml`），进 Windows 应用
- [ ] CHM 打包内核：ITSF/ITSP/PMGL 写端 + `#SYSTEM`/`#TOPICS`/`#IVB` 生成（先做未压缩）
- [ ] 打包后回读校验（文件数/逐文件 SHA256/TOC 条目）
- [ ] CHM 导入器（解包 → 工作区 → 改 → 重打包）

---

# CHM 构建管线（2026-11-28 打通）

docx → HTML 站 → `.hhp/.hhc` → **chmcmd** → chm，全链路可用。

```
tools/fpc/install/bin/i386-win32/chmcmd.exe    Free Pascal 自带编译器（用户级安装，免注册表）
```

## 一键构建

```powershell
$py='C:\Users\Administrator\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$env:PYTHONIOENCODING='utf-8'

# 1. docx -> 67 页 HTML + toc.json
& $py tools\docx2html.py "群友无限融合流规则书V03.10.docx" -o build\html `
      --split-level 3 --toc-depth 4 --max-chars 12000 --min-chars 400

# 2. 生成工程并编译
& $py tools\make_hhp.py build\html --compile --title "无限融合流规则书V03.10"
```

产物：`build\html\book.chm`

## 实测结果（规则书样本）

| 指标 | 值 |
|---|---|
| 源字符 | 218,506 |
| HTML 页 | 68（67 正文 + 索引页） |
| 目录项 | 157（6 层以内） |
| CHM 内文件 | 84（HTML + 7 张图 + 样式表 + .hhc） |
| 未压缩总量 | 1,488,584 字节 |
| CHM 体积 | **632,706 字节（约 2.35× 压缩）** |
| 7-Zip 回读 | ✅ 84 个文件全部解出，尺寸正确 |
| `hh.exe` | ✅ 可打开 |

## 关键实现细节

1. **`.hhc` 必须同时列进 `[FILES]`**：非二进制目录模式下 hh.exe 直接读这个文件；
   只写 `Contents file=` 不会把它打进 CHM。
2. `.hhp` / `.hhc` 用 **GBK** 写（Windows 的 ANSI 代码页），否则中文标题乱码。
3. `[WINDOWS]` 段的窗口条目格式（chmcmd 编译后能生成 204 字节的 `#WINDOWS`）：
   `Main="标题","book.hhc",,"默认页","默认页",,,,,0x23520,,0x384e,[80,60,960,720],,,,,,,0`
4. **自研写端的教训**：我们用 LZX block type 3（未压缩块）生成的内容，7-Zip 与 hh.exe 都不认；
   chmcmd 用真正的 LZX 压缩才被接受。自研写端因此降级为长期目标。

## 已知问题

- hh.exe 窗口标题仍显示「HTML 帮助」（`#WINDOWS` 的 title 字段没生效，待查）
- 目录面板是否正常展开尚未肉眼确认（`.hhc` 与 `#SYSTEM` 的接线已按格式核对）

---

# WPF 应用（2026-11-28 完成）

```
app\                          .NET 10 + WPF 工程
dist\NewChmEditor\            便携版目录（33.8 MB，含内置 Python 与 chmcmd）
dist\NewChmEditor-2.33.0-win-x64.zip         绿色包（17.4 MB，解压即用）
dist\NewChmEditor-2.1.0-installer.zip        安装包（17.3 MB，免管理员，含卸载）
```

- 界面：选 docx → 调参数 → 构建，日志实时输出，完事自动打开 CHM
- **导入现成 CHM**：解包到工作区 → 在「编辑」页直接改（源码编辑 / 跨文件替换 / **图片替换** / **内嵌预览**）→ 一键重新打包
- 命令行：`NewChmEditor.exe --cli 书.docx -o 输出目录 --title 书名`
  `NewChmEditor.exe --import 旧.chm -o 工作区 --repack`
  `NewChmEditor.exe --replace 工作区 --find 旧 --with 新 --apply`
- **内置 Python 3.12.8**（python-docx + lxml）、**chmcmd**、**7-Zip**，目标机器无需装任何东西
- 详见 `app\README.md`

实测：
- Word→CHM：`book.chm` 618.8 KB，退出码 0
- 导入 CHM→重新打包：619 KB，84 个文件与原始一致
- **二进制目录还原**：VirtualBox 手册 567 项 / 6 层，与原 `.hhc` 条目数完全一致
- **链接**：改名 s007→battle 自动改 434 处引用，改名后零死链
- **PDF 导出**：同一工作区导出 5.27 MB / 432 页
- **目录编辑**：从 `.hhc` 还原 157 项 / 6 层，改层级后重打包 `.hhc` 同步变化
- **内容搜索**：跨文件搜到「文件:行号」并跳转（CLI `--search` 同样可用）
- **新建页面 / 插入图片**：建页自动追加目录项；插图自动复制进 `assets\`
- **目录来源**：导入后目录面板读 CHM 自带 sitemap（VirtualBox 手册 566 项 / 6 层），不再用 HTML 标题凑
- **关键字索引**：导入可还原 `.hhk`（实测 2 条往返），打包生成 `k.hhk` + `Binary Index`（chmcmd 报 `CHM has binary index`）
- **设置窗口**：Python/Edge 路径、构建默认参数、改字默认、构建后行为（非法值会被拒绝）
- **拖拽导入**：`.chm` 拖进来即导入、`.docx` 拖进来填好构建参数
- **构建后校验**：每次打包自动比对文件数 + 逐文件 SHA-256 + 目录/索引条目（实测 78/78 一致）
- **撤销/重做**：Ctrl+Z / Ctrl+Y + 工具栏按钮，切文件清空撤销栈（实测追加 3 字符可完整撤销）
- **外观主题**：经典灰配色 + 复选框/滚动条自绘模板；经典与现代两套都实测可启动
- **安装包**：装到 `%LOCALAPPDATA%\Programs\NewChmEditor`，建开始菜单+桌面快捷方式、登记「应用和功能」，`Uninstall.ps1` 可清干净
- **全文检索（实验）**：自建 chmcmd（补中文单字+二元分词）可生成 `$FIftiMain`；中文能否被 hh.exe 搜到待人工验证，默认关闭
- **文档属性**：书名 / 窗口标题 / 默认首页 / 初始大小，打包进 `.hhp` 与 `#SYSTEM`（实测重导入标题已变）
- **工具栏图标**：14 个按钮加矢量线条图标（无图片资源），两种主题启动验证通过
- **界面改版**：扁平工具栏、目录单击跳转+过滤、两段式状态栏、记住窗口与字号
- **v2.6**：改字模式下侧栏目录可点、侧栏目录默认 6 层、打开工作区选中首页
- **v2.7**：文件列表类型徽标 + 未保存标记；目录深度一次性迁移到 6 层
- **v2.8**：源码编辑器行号栏（随滚动同步）
- **v2.9**：左栏目录支持层级收起/展开（▸/▾）
- **v2.10**：工具栏单行 + 宽度不足时收进「更多 ▾」
- **v2.11**：生成的 HTML 按块分行（文本/页数/体积均不变）
- **v2.12**：三栏顺序改为 目录 ｜ 预览 ｜ 源码
- **v2.13**：预览栏默认更宽（1.45:1）；CLI 模式不再写用户设置
- **v2.14**：改字开关移到预览栏顶部（入口更明确，失败会写明原因）
- **v2.15**：改字模式支持没有 `<main>` 的第三方页面（回退到 `<body>`）
- **v2.16**：目录页签前置、「更多 ▾」收纳 9 个低频按钮、构建进度条 + 耗时
- **v2.17**：更多菜单可点、目录编辑器插入空白页、改字模式富文本格式栏
- **v2.18**：改字模式加字体选择与撤销、修掉格式栏裁字、启动弹出最近工作区列表
- **v2.19**：格式栏按实际工作区重配（等线、磅值字号、背景高亮、对齐）
- 绿色包 17.4 MB（v2.19.0），GUI 可正常启动

> **CHM 内全文检索**：v2.2 起用自建 chmcmd（补了中文单字 + 二元分词）可以生成检索索引，
> 但 hh.exe 能否按中文搜到尚未人工验证，故默认关闭；不开时的搜索能力由编辑器的「内容搜索」兜底。

> 标题栏显示「HTML 帮助」是 hh.exe 的默认行为，Windows 自带的 `mmc.CHM` 同样如此，不是缺陷。
