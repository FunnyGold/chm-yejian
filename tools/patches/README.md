# chmcmd 中文全文检索补丁

这里的 `.pas` / `.lpr` / `.inc` 是 **Free Pascal 的 `packages/chm`** 源码的**修改副本**，
用来构建一个能正确处理中文全文检索的 `chmcmd`。原版 `chmcmd` 把整段中文当成一个单词，
导致生成的 CHM 在 `hh.exe` 的搜索页里搜不到中文。

- 上游：<https://gitlab.com/freepascal.org/fpc/source> → `packages/chm/src`
- 上游版本：FPC 3.2.2
- 许可：随 Free Pascal（LGPL，带静态链接例外）。**每个文件头部保留了原始版权声明。**

## 改了什么

| 文件 | 改动 | 目的 |
|---|---|---|
| `htmlindexer.pas` | 索引时**跳过空词**；新增 `EmitCjkRuns`：把连续 CJK 文本切成**单字 + 二元词**（bigram） | 让中文能按词/字检索 |
| `chmcmd.lpr` | 加 `type rtlString = AnsiString;` | 与 FPC 3.2.2 的 RTL 类型对齐，避免编译错误 |
| `htmlrefs.pas` | 本地新增的小单元：`DecodeCharRefs` | 原实现依赖别的设备单元，抽出独立版本 |
| `chmsitemap.pas` | 改为使用本地 `htmlrefs` | 同上 |
| `chmwriter.pas` | 改为使用本地 `htmlrefs` | 同上 |
| `chmobjinstconst.inc` | 常量表，未改动（随包提供以便编译） | — |
| `lzxcompressthread.pas` | 编译所需，未改动 | — |

## 怎么构建

```powershell
# 1) 取 FPC 3.2.2 源码
git clone --depth 1 --branch release_3_2_2 https://gitlab.com/freepascal.org/fpc/source.git fpc-src

# 2) 把本目录的文件覆盖到 packages/chm/src
copy tools\patches\*.pas  fpc-src\packages\chm\src\
copy tools\patches\*.lpr  fpc-src\packages\chm\src\
copy tools\patches\*.inc  fpc-src\packages\chm\src\

# 3) 用 FPC 3.2.2 编译（在 packages/chm/src 目录下）
fpc -Mobjfpc -Sh chmcmd.lpr

# 4) 产物 chmcmd.exe 放到 tools/ 下
```

> 不关心中文检索的话，直接用任意 FPC 发行版自带的 `chmcmd.exe` 也可以，
> 只是生成的 CHM 在 `hh.exe` 里搜中文会不准。
