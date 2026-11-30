# 从源码构建

## 需要什么

- Windows 10/11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- 下面三样第三方依赖（**不随仓库提交**，放到 `tools/` 下）

## 一、放好第三方依赖

```
tools/
  python/       ← Python 3.12 嵌入式发行版（解压到这里，python.exe 要在 tools/python/python.exe）
  7z.exe        ← 7-Zip 官方发行版
  7z.dll
  chmcmd.exe    ← HTML Help 编译器（见下）
```

### 1. Python 运行时

1. 下载 *Windows embeddable package (64-bit)* 3.12.x，解压到 `tools/python/`
2. 让嵌入式 Python 能装包：把 `python312._pth` 里的 `#import site` 改成 `import site`
3. 安装依赖：

```powershell
tools\python\python.exe -m ensurepip
tools\python\python.exe -m pip install python-docx lxml pillow
```

### 2. CHM 编译器（chmcmd）

本项目的 CHM 由 Free Pascal 的 `chmcmd` 生成。**原版对中文全文检索支持不好**
（它把整段中文当成一个词），仓库里 `tools/patches/` 记录了我们的改动：

- `htmlindexer.pas`：空词保护 + CJK 单字/二元分词
- `chmcmd.lpr`：`type rtlString = AnsiString;`
- 其余文件使用上游版本

自行构建：

```powershell
# 需要 FPC 3.2.2
git clone https://gitlab.com/freepascal.org/fpc/source.git
# 用上面 patch 覆盖对应文件后，在 packages/chm/src 下编译
```

> 只想要能用的 CHM、不需要中文全文检索的话，也可以直接用系统自带的
> `hhc.exe`，或从任何 FPC 发行版里取 `chmcmd.exe` 放到 `tools/`。

### 3. 7-Zip

从 <https://www.7-zip.org/> 下载，把 `7z.exe`、`7z.dll` 放进 `tools/`。

## 二、构建

```powershell
cd app
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained false -o ..\dist\ChmYeJiang
```

产物：`dist\ChmYeJiang\ChmYeJiang.exe`（依赖 .NET 10 运行时；若要免安装运行时可加
`--self-contained true`，体积会到 ~150 MB）。

## 三、自测

```powershell
# 环境检查
dist\ChmYeJiang\ChmYeJiang.exe --env-check

# Word → CHM
dist\ChmYeJiang\ChmYeJiang.exe --cli 书.docx -o 输出目录 --title 书名

# 结构校验
dist\ChmYeJiang\ChmYeJiang.exe --verify 输出目录
```

更多自测入口（`--uitest-*`）见 `app/README.md`。

## 四、注意：PowerShell 脚本必须是 UTF-8 **带 BOM**

`dist/installer/*.ps1` 里的中文注释如果丢了 BOM，Windows PowerShell 5.1 会按 ANSI
解析并报语法错误。编辑后请用带 BOM 的方式保存。
