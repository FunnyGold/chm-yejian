# CHM 页匠 · ChmYeJiang

**把 Word 书稿一键装订成 CHM 电子手册。**

面向写规则书、手册、设定集的人：Word 里排好版，出来就是一个带目录树、能全文搜索、手机阅读器也不乱码的 CHM。

> **English** — A Windows desktop tool that binds a Word manuscript (`.docx`) into a CHM help book:
> heading-per-page splitting, up to 8 levels of TOC, Word formatting preserved
> (font / size / colour / indent / line spacing), CJK full-text search index,
> and GBK output so legacy and mobile readers don't garble Chinese.
> It can also unpack an existing CHM into an editable workspace and repack it.

[![build](https://github.com/FunnyGold/chm-yejian/actions/workflows/build.yml/badge.svg)](https://github.com/FunnyGold/chm-yejian/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/FunnyGold/chm-yejian?label=release)](https://github.com/FunnyGold/chm-yejian/releases/latest)
[![license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

---

## 为什么用它

Word 转 CHM 的工具不少，但中文长文档通常会在这几处翻车：

| 常见问题 | 这里怎么处理 |
|---|---|
| 目录只有两三级，深层标题看不见 | 按**可见层级**生成，默认 **8 级**，`.hhc` 侧栏树完整 |
| 字体、字号、颜色全丢 | 沿 Word 的继承链合并：文档默认 → 段落样式 → 字符样式 → 直接格式 |
| 表格没边框 / 出滚动条 / 不能跨页 | IE 兼容的字面颜色；按内容自动列宽；超过 20 行拆页并重复表头 |
| `hh.exe` 搜不到中文 | 自建 `chmcmd`，中文按**单字 + 二元词**建索引 |
| 手机上打开是乱码 | 页面 GBK 输出 + 双 meta + `.hhp` 声明 `Language=0x804`；生僻字转 `&#NNNN;` 实体 |
| 一页内容几千字，和 Word 完全对不上 | 每标题一页 + 按页容量切分（默认 1100 字 ≈ Word 一页） |

## 界面

<!-- 截图待补：把图片放到 docs/images/ 后取消注释
![编辑页](docs/images/main-edit.png)
![构建页](docs/images/main-build.png)
-->

三栏工作区：**目录 / 文件 ｜ 预览 ｜ 源码**

- **改字模式**：直接在预览里改正文，格式栏有 粗体 / 斜体 / 下划线 / 字体 / 磅值字号 / 字色 / 底纹 / 对齐 / 项目符号 / 编号 / 表格 / 横线 / 撤销
- 源码编辑器带行号，GBK 与 UTF-8 自动识别
- 目录编辑器：调层级、插入空白页（5 种模板）、删除页面文件（删前统计引用）
- 一条命令导出 PDF（Edge 无头打印）

## 快速开始

1. 到 [Releases](https://github.com/FunnyGold/chm-yejian/releases/latest) 下载：
   - `ChmYeJiang-x.y.z-win-x64.zip` —— 绿色版，解压即用
   - `ChmYeJiang-x.y.z-installer.zip` —— 安装包，双击 `安装.cmd`（免管理员）
2. 打开程序 → **构建**页 → 选 `.docx` → 点「Word → CHM」
3. 产物 `book.chm` 在输出目录里，双击用系统自带的 `hh.exe` 打开

> 需要 **.NET 10 运行时**（不是 SDK）。Win11 一般已带 WebView2；Win10 若预览空白，装一次 WebView2 Runtime。

## 主要功能

**构建（Word → CHM）**

- 每个标题一页（切页层级 1–8 可调）、目录最深 8 级
- 字符格式：字体 / 字号 / 字色 / 高亮底纹 / 粗斜体 / 下划线 / 删除线 / 上下标
- 段落格式：对齐 / 首行缩进 / 左右缩进 / 行距 / 段前后距 / 段落底纹（可一键改回"网页默认间距"）
- 表格：合并单元格、自动列宽、长表拆页、1×1 表识别为提示框
- 图片：自动嵌入、超过 1200px 等比缩小、PNG 优化 / JPEG 重压
- 全文搜索索引（可关）、GBK 页面编码（可关）
- 构建进度条 + 日志 + 参数留档（输出目录 `build-args.txt`）

**CHM 工作区**

- 解包 CHM → 目录/索引编辑 → 重打包
- 结构校验（页面数、目录条数、文件一致性）、死链检查
- 跨文件查找替换、重命名（自动改引用）、导出 PDF

**其他**

- 现代 / 经典两套主题；记住窗口位置与最近工作区
- **自动更新**：启动时检查 GitHub Releases，可一键下载替换并重启
- 全部功能都有命令行入口，可脚本化批量处理

## 命令行

```powershell
ChmYeJiang.exe --cli 书.docx -o 输出目录 --title "书名"      # Word → CHM
ChmYeJiang.exe --import book.chm -o 工作区                    # CHM → 工作区
ChmYeJiang.exe --verify 工作区                                # 结构校验
ChmYeJiang.exe --check-links 工作区                           # 死链检查
ChmYeJiang.exe --search 工作区 --find 关键词                  # 站内搜索
ChmYeJiang.exe --replace 工作区 --find 旧 --with 新 --apply    # 批量替换
ChmYeJiang.exe --pdf 工作区 -o book.pdf                       # 导出 PDF
ChmYeJiang.exe --check-update                                 # 检查新版本
```

更多参数见 `app/README.md`。

## 从源码构建

需要 .NET 10 SDK、Python 3.12 嵌入式版、7-Zip、以及自行编译的 `chmcmd`（带中文分词补丁）。
步骤、依赖获取、常见报错都写在 **[docs/BUILD.md](docs/BUILD.md)**。

## 已知限制

- 公式（OMML）、分栏、文本框、艺术字、页眉页脚、批注/修订**不转换**
- 内嵌 OLE 对象只输出 `[内嵌对象]` 占位
- 页数是按字数模拟的近似值，不是逐行排版
- CHM 全文搜索索引只有 Windows 自带 `hh.exe` 使用，部分第三方/手机阅读器会忽略
- 22 万字（约 330 页）的书构建约 16 秒

## 许可

代码 MIT，见 [LICENSE](LICENSE)。
生成的 CHM 依赖 GPL 的 `chmcmd`（Free Pascal），第三方组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)；
若分发含该二进制的安装包，其修改过的源码在 [`tools/patches/`](tools/patches/)。

## 相关文档

- [CHANGELOG.md](CHANGELOG.md) —— 版本演进
- [docs/BUILD.md](docs/BUILD.md) —— 从源码构建
- [docs/RELEASE-3.6.0.md](docs/RELEASE-3.6.0.md) —— 最新版发布说明
