# chmcmd 重建与中文全文检索

> 2026-11-29 · NewCHM 编辑器 v2.2.0 期间完成

## 背景

`chmcmd`（Free Pascal 自带）在 `Full-text search=Yes` 时：

| 内容 | 结果 |
|---|---|
| 纯英文 | 正常，`Index items:N`、`CHM has binary index` |
| 含中文（哪怕一个字） | `EAccessViolation`，退出码 217，产物 0 字节 |

根因在 `packages/chm/src/htmlindexer.pas` 的 `EatWords`：

```pascal
Result := not (WordPtr^ in ['a'..'z', '0'..'9', '_', #01, #$DE, #FE]);
```

词字符**只认 ASCII**。中文 UTF-8 字节被当成分隔符 → 切出零长度词 → 空词进索引崩掉。

## 重建 chmcmd（可行，已验证）

FPC 3.2.2 已装在 `tools\fpc\install`，编译器 `bin\i386-win32\fpc.exe` 可用。
从 FPC 仓库 `packages/chm/src` 取源码，放进一个目录（如 `build\chmbuild`），需要：

- 全部 `chm*.pas`：chmbase / chmtypes / chmwriter / chmreader / chmfilewriter /
  chmsitemap / chmspecialfiles / chmfiftimain / itsftransform / lzxcompressthread
- `htmlindexer.pas`、`chmcmd.lpr`
- `chmobjinstconst.inc`（include 文件）
- 自建 `htmlrefs.pas`：提供 `DecodeCharRefs(const S: AnsiString): AnsiString`
  （主干的 `htmlindexer/chmsitemap/chmwriter` 都调用它，3.2.2 里没有这个单元）

需要三处适配：

1. **DecodeCharRefs**：三个单元（htmlindexer、chmsitemap、chmwriter）的
   `{$ELSE FPC_DOTTEDUNITS}` 分支的 uses 里加 `htmlrefs`。
   注意：`{$IFDEF FPC_DOTTEDUNITS}` 分支是主干用的，插错那里无效。
2. **rtlString**：`chmcmd.lpr` 用了主干才有的 `rtlString`，本地加
   `type rtlString = AnsiString;`（放在第一个 `type` 段之前、uses 之后）。
3. **空词保护**：`AddCurrentWord` 开头加
   `if WordPtr = WordStart then Exit;`

编译：

```powershell
fpc.exe -Fu<源码目录> chmcmd.lpr
```

成功时输出 `Linking chmcmd.exe`，产物约 656 KB。

## 中文分词补丁

在 `TIndexedWordList.CBFountText` 里加一个嵌套过程 `EmitCjkRuns`：

- 扫描 3 字节 UTF-8（首字节 `$E0..$EF`，后两字节 `$80..$BF`）；
- 每个汉字单独入索引，并且「前一个字 + 当前字」组成**二元词**入索引；
- 入索引的方式与 `AddCurrentWord` 一致：
  `wi := addgetword(W, isTitle); wi.DocumentTopic[FTopicIndex].AddWordIndex(FWordCount); Inc(FWordCount);`

然后在 `EatWords(...)` 之后调用 `EmitCjkRuns(Text, FInTitle and not FInBody)`。

## 结果

同一本中文书（68 页、21.8 万字）：

| 构建方式 | CHM 大小 | `$FIftiMain` |
|---|---|---|
| 默认（`Full-text search=No`） | 637 KB | 无 |
| 开启 FTS | 1.74 MB（**+2.7 倍**） | 1.44 MB |

`#IDXHDR` 4096、`#TOPICS`/`#URLTBL`/`#URLSTR` 都正常生成，编译不再崩。

## 仍未验证

**hh.exe 的搜索页签能否用中文查出来**——这取决于 hh.exe 自己的分词规则是否与
我们的「单字 + 二元」一致。无头环境无法点击搜索界面，需要人工打开 CHM 试：

1. 设置里勾「启用 CHM 全文检索」，重新打包；
2. 打开生成的 CHM → 搜索页签 → 输入 `麒麟` 或 `规则`；
3. 有结果 = 打通；无结果 = hh.exe 分词与我们的不一致，应当关闭该开关。

因此该功能**默认关闭**，标注为实验。
