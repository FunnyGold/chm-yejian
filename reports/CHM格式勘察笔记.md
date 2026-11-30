# CHM 格式勘察笔记

目的：为写端（能生成 CHM 的打包器）摸清格式。所有结论来自本机 72 个真实 CHM 的实测，
工具：`tools/chm_reader.py`（已能正确解析 71/72 个样本的目录）。

## 一、ITSF 文件头（v3，96 字节）

| 偏移 | 长度 | 内容 | 样本值 |
|---|---|---|---|
| 0x00 | 4 | 签名 `ITSF` | |
| 0x04 | 4 | 版本 | 3 |
| 0x08 | 4 | 头长度 | 0x60 |
| 0x0C | 4 | 未知（恒 1） | 1 |
| 0x10 | 4 | 时间戳 | 0xa41abd0a |
| 0x14 | 4 | 语言 ID（LCID） | 0x0804（简中） |
| 0x18 | 16 | GUID1 | |
| 0x28 | 16 | GUID2 | |
| 0x38 | 8 | 段表偏移 | 0x60 |
| 0x40 | 8 | 段表项数（字节数） | 24 |
| 0x48 | 8 | **段0（目录）偏移** | 0x78 |
| 0x50 | 8 | **段1（内容）偏移** | 0x1054 |
| 0x58 | 8 | 内容段长度？ | 0x10CC（待确认） |
| 0x60 | 8 | 0x1FE（待确认） | |
| 0x68 | 8 | **文件总长** | 12540 |

段起始处就是 `ITSP`（段0），没有独立的段索引表结构体，0x38/0x40 的语义仍需确认。

## 二、ITSP 段头（目录段，84 字节）

| 偏移 | 值 | 说明 |
|---|---|---|
| 0x00 | `ITSP` | |
| 0x04 | 1 | 版本 |
| 0x08 | 0x54 | 头长度（84） |
| 0x0C | 0x0A | 未知 |
| 0x10 | 0x1000 | **块大小（4096）** |
| 0x14 | 2 | 未知 |
| 0x18 | 1 | 未知 |
| 0x1C | 0xFFFFFFFF | |
| 0x30 | GUID | |
| 0xB8 | 0x54 | 又一个 84 |
| 0xC8 起 | `PMGL` | 目录块 |

目录块紧跟在段头之后，每块固定 4096 字节。

## 三、目录块 PMGL（每块 4096）

```
0x00  "PMGL"
0x04  u32  0x0D03（空闲字节数？）
0x08  u32  0
0x0C  u32  0xFFFFFFFF（前一块，-1 = 无）
0x10  u32  0xFFFFFFFF（后一块）
0x14  条目序列，直到块尾
```

条目格式（**变长整数**，不是定长 u32）：

```
u8      名字长度
bytes   名字（UTF-8，含前导 /）
u8      段号（0=目录段，1=内容段）
varint  偏移
varint  长度
```

条目按名字字节序升序排列。`PMGK` 是索引块（指向 PMGL 块），小块 CHM 里没有。

## 四、样本里的条目（XLMACRO.CHM，26 条）

普通文件：
```
/                              sec=0 len=0        ← 根
/#IDXHDR                       sec=1
/#ITBITS                       sec=0 len=0        ← 全文检索索引，空
/#IVB                          sec=1              ← 目录树 sitemap
/#STRINGS                      sec=1
/#SYSTEM                       sec=0              ← 标题/默认页/语言等
/#TOPICS                       sec=1 len=0        ← 关键字索引，空
/#URLSTR /#URLTBL              sec=1 len=0
/#WINDOWS                      sec=1              ← 窗口定义
/$FIftiMain /$OBJINST          sec=1
/html/xlMacroFunctions.htm     sec=1
/xlmacro.hhc                   sec=1              ← 原始 .hhc 也打包进来了
```

结构化存储内部项：
```
::DataSpace/NameList                                     len=60   ← 存储名表
::DataSpace/Storage/MSCompressed/Content                          ← 压缩内容流
::DataSpace/Storage/MSCompressed/ControlData             len=28
::DataSpace/Storage/MSCompressed/SpanInfo                len=8
::DataSpace/Storage/MSCompressed/Transform/List          len=38
::DataSpace/Storage/MSCompressed/Transform/{GUID}/InstanceData/ResetTable  len=48
```

`NameList` 里同时出现 `Uncompressed` 和 `MSCompressed` 两个名字（UTF-16LE，带 u16 长度前缀）。
`::DataSpace/.../Content` 起始处有 `LZXC` 控制块，之后是 LZX 码流。

## 五、已确认 / 待确认

**已确认**
- 目录解析（ITSF → ITSP → PMGL → 变长条目）完全正确，71/72 个真实样本全部解析成功。
- 所有本地样本（71 个）都用 **MSCompressed** 存储，**没有一个未压缩样本**可作参照。
- 文件条目按名字排序，段号 + 变长偏移/长度寻址。

**待确认（写端必须解决）**
1. `sec=0/1` 与偏移基准的确切关系（样本里 `/html/...` 报 sec=1，偏移与内容段起点对不上，
   说明偏移基准要么带段头，要么是"解压后流内偏移"）。
2. `NameList` 的二进制布局（u16 计数？长度前缀？目前只看出 UTF-16 字符串部分）。
3. **未压缩存储是否被 hh.exe 接受**——本机没有未压缩样本可对照，只能靠"编译后让 hh.exe 打开"来验证。
4. `ControlData` / `SpanInfo` / `ResetTable` 的最小合法内容（若走 LZX 路线，需生成 ResetTable）。
5. `#SYSTEM` 记录表（已见 code 9 = "HHA Version 4.74.8702"）与 `#IVB` sitemap 结构。

## 六、下一步的两条路线

| 路线 | 做法 | 风险 |
|---|---|---|
| A 未压缩存储 | 自己写 `Storage/Uncompressed`，不碰 LZX | 无样本可参照，只能实测 hh.exe |
| B 克隆模板 | 拿一个真实 CHM 当骨架，替换 NameList/ControlData/ResetTable 与内容流 | 需要先把上面 1-5 全部搞清 |

第一条更干净：若 hh.exe 接受未压缩内容，写端可以完全绕开 LZX 编码器（这是整个项目最大的坑）。

## 七、系统自带编译器：已定位到入口，但调用会崩

**结论：`HHA_CompileHHP` 在 `C:\Windows\SysWOW64\Hha.dll` 里（`hhc.exe` 只是它的壳），
但直接用 P/Invoke 调用会在真正编译阶段访问越界。**

### 已证实（证据：REA 反汇编 ev_6971ad0f…）

- 导出名：`HHA_CompileHHP`（未修饰，说明是 `extern "C"`）
- 末尾 `RET 0x10` → **4 个 stdcall 参数**
- 参数 1：`.hhp` 路径；不含 `.` 时函数自动补 `.hhp`（伪代码里先 `strrchr('.')` 再判断）
- 参数 3：**进度回调函数指针**，签名 `int __stdcall cb(char* s)`
- 参数 4：**统计结构体**，首 4 字节为大小（函数会保证 ≥ 0x134 = 308 字节并清零），
  之后 11 个 dword 计数，偏移 +0x30 起是字符串
- 参数 2：存入上下文对象，用途未确认（试过 NULL / 日志路径 / 真实 HWND，均无差别）

### 实测行为

| 调用方式 | 结果 |
|---|---|
| `(hhp, 0, &out, 0)` | 立即 AV（把出参当函数指针调用了） |
| `(hhp, 0, cb, stats)` | 回调被调用 3 次（hhp、hhp、空串），随后 AV |
| `(hhp, 日志路径, cb, stats)` | 同上，另生成空日志 |
| `(hhp, 真实 HWND, cb, stats)` | 同上 |
| 换更完整的 .hhp（Language / Error log file 等） | 同上 |

崩溃点：回调第 3 次返回后进入 `FUN_45318dce` → `FUN_453194d5`（真正的编译体，4899 字节）内部。
每次都会先在目标目录生成一个 **314 字节全零的 .chm**，说明输出文件已创建但内容未写入。

### 仍然缺的

1. 崩溃的确切指令位置（需要调试器；本机没有 cdb/windbg）
2. 参数 2 的真实语义
3. 是否还有别的初始化步骤（hha.dll 无导出 init 函数）

**本机没有 hhc.exe**（Program Files 全盘搜过），所以拿不到「正确调用」的参照。

### 额外排除的三种可能（都不成立）

| 怀疑点 | 做法 | 结果 |
|---|---|---|
| 回调是 .NET 委托，跨线程调用会崩 | 改成 `IntPtr` 形参、不碰字符串 | 仍崩 |
| 委托编组本身出问题 | 用 VirtualAlloc 手写机器码做**原生 thunk**（`mov eax,1; ret 4`） | 仍崩 |
| %TEMP% 不可写导致中间文件失败 | 把 TEMP/TMP 指到项目目录后重跑 | 中间文件正常生成（~hh*.tmp / WWU*.tmp / TFS*.tmp），仍崩 |

原生 thunk 也崩 → **崩溃与回调无关，在 hha.dll 编译体内部**。
结论：这条路需要调试器/mini dump 才能推进，暂缓。

## 八、自研写端原型：容器层已跑通

`tools/chm_writer.py` 生成 CHM：ITSF 头（96B）+ 段表（24B）+ ITSP 段头（84B）
+ PMGL 目录块（4096B）+ 未压缩内容段。

**验证结果：**

| 工具 | 结果 |
|---|---|
| 自己的 `chm_reader.py` | ✅ 完整读回：2 个条目、段偏移、长度都对 |
| **7-Zip 25.01** | ✅ `Type = Chm`，正确列出 `\test.hhc`、`\test.htm` 两个文件 |
| `hh.exe -decompile` | ❌ 解出 0 个文件 |

结论：**ITSF / ITSP / PMGL 三层结构是对的**（7-Zip 用它自己的 CHM 解析器验证过），
差的只有 Windows 特有的 `::DataSpace` 存储层和 `#SYSTEM` 元数据。

### 下一步（写端待补）

1. `::DataSpace/NameList` —— 60 字节，样本里同时含 `Uncompressed` / `MSCompressed` 两个 UTF-16 名字，
   格式尚未完全解开（u16 长度前缀已确认）
2. `::DataSpace/Storage/Uncompressed/{Content, SpanInfo}` —— 未压缩存储的入口
3. `/#SYSTEM` —— 标题、默认页、语言、目录文件名
4. 补完后重跑三件套验证：7-Zip 列表 → `hh.exe -decompile` → `hh.exe` 打开

## 九、拿到 FPC 参考实现后的重大修正（2026-11-28 晚）

网络可用，在 GitLab 取到 Free Pascal 的 CHM 写端源码（已存 `reference/`）：

```
reference/chmwriter.pas         TITSFWriter 全流程
reference/chmspecialfiles.pas   NameList / ControlData / SpanInfo / Transform / ResetTable 的确切字节
reference/chmtypes.pas          TSectionName = (snMSCompressed, snUnCompressed)
reference/chmreader.pas         读取端：偏移基准的权威说明
```

**已确认的真相：**

1. 目录条目里的那个字节**不是段号，是「是否压缩」标志**（0=未压缩，1=压缩）。
2. 未压缩条目的偏移基准 = `HeaderSuffix.Offset`（ITSF 头 0x58 字段）＝ Section0 数据区起点。
3. `NameList` 布局：`u16 Size(=2+14N)` + `u16 N` + 每个名字 `u16 12` + 26 字节 UTF-16（含结尾 \0）。
   两个名字时 Size=30、总长 60 —— 与样本完全对上。
4. `ControlData` 28 字节：`u32 6` + `"LZXC"` + `u32 2` + 重置间隔 + 窗口 + 缓存 + 0。
5. `SpanInfo` 8 字节 = Section1 解压后大小；`Transform/List` 38 字节是**残缺的 GUID 字符串**（MS 本身就这么写）。
6. `ResetTable` = 0x28 字节头 + 每 32KB 一个 u64 偏移，写盘时去掉最后 8 字节。
7. 文件总长字段在 Section0 的 24 字节前缀里（0x60 处），不在 ITSF 头内。

**按此重写 `tools/chm_writer.py` 后的验证结果：**

| 测试 | 结果 |
|---|---|
| 自己的 reader | ✅ 8 个条目，名字/偏移/长度全对 |
| 7-Zip 列表 | ✅ 8 个条目全部列出，名字正确 |
| 7-Zip 解包（元数据在前） | ✅ NameList/ControlData/SpanInfo/List 解出正确字节；ResetTable、#SYSTEM、test.htm 解出 0 字节 |
| 7-Zip 解包（文件在前，FPC 顺序） | ✅ #SYSTEM(59)/test.htm(90) 解出正确字节；元数据变成 0 字节 |
| `hh.exe` 打开 | ✅ 起窗口（标题「HTML 帮助」） |
| `hh.exe -decompile` | ⚠️ 能建出文件，但内容 0 字节 |

**关键判断**：hh.exe 对 **未压缩的用户文件**返回 0 字节，而 FPC 的 CHM 之所以能打开，
是因为 chmcmd 默认把用户文件**全部压缩**进 Section1；内容段 0 只放 `::DataSpace` 与 `#SYSTEM` 这类内部对象。

**下一步（二选一）**
- A. 实现 LZX「未压缩块」帧（block type 3，不做熵编码），把内容塞进 Section1 —— 可行且工作量中等
- B. 直接移植 FPC 的 LZX 压缩器（paslzx.pas），完整压缩 —— 工作量大

## 十、LZX 未压缩块已实现，但 hh.exe 仍读不到内容（2026-11-28 深夜）

按 libmspack `lzxd.c` 的格式实现了 LZX 未压缩块：

```
3 bit 块类型(=3) + 24 bit 块长度 + 补齐到字节 + 12 字节 R0/R1/R2 + 原始数据
块长为奇数时，下个块头前补 1 字节
```
内容文件全部进 Section1，`ResetTable` 按每 32KB 一帧生成起始偏移。

**验证结果：**

| 测试 | 结果 |
|---|---|
| 7-Zip 解包 | ⚠️ `/#SYSTEM`(59B)、`NameList`(60B) 解出正确；其余条目 0 字节 |
| `hh.exe -decompile` | ❌ 什么都没解出 |
| `hh.exe` 打开 | ⚠️ 起窗口，但标题是**「帮助」**（通用空标题） |

**关键线索**：对照真实样本，hh.exe 打开 XLMACRO.CHM 时标题是
「Microsoft Office Excel 2003 帮助」（从 `#SYSTEM` 的 title 记录读出来的）。
我们的 CHM 显示「帮助」→ **hh.exe 根本没读到我们 Section0 里的 `#SYSTEM`**。

也就是说，问题不在 LZX，而在 **Section0 里未压缩对象的寻址**：
hh.exe 似乎不按 `HeaderSuffix.Offset + offset` 直接读，而是走一套我们还没复现的存储对象解析。

**下一步（最有性价比）**：网络可用，去抓一个 **chmcmd 编译出来的 CHM**（Lazarus / FPC 文档包）当参照，
逐字段对比 ITSF / ITSP / 条目 / DataSpace 的差异 —— 比自己盲试快得多。

## 十一、`/#SYSTEM` 记录码修正 + 一个 119 字节的硬线索

**`#SYSTEM` 的真实格式**（FPC WriteSYSTEM）：

```
裸 u32 版本号(3)            ← 不是记录！
记录 10: 时间戳(u32)
记录  9: "HHA Version 4.74.8702\0"
记录  4: 36 字节标志（LCID / 0 / FTS / KLinks / ALinks / 0×4）
记录  2: 默认页
记录  3: 标题
记录  0: 目录文件名
记录  1: 索引文件名
```

之前把 3/4 当成「默认页/标题」写反了，已改正。

**仍然失败**：hh.exe 窗口标题依旧是「帮助」，`-decompile` 解不出东西。

**但 7-Zip 的两次解包暴露了一个精确的规律**：

| Section0 里条目起始偏移 | 结果 |
|---|---|
| 0 / 59 / 60 / 88 / 96 | ✅ 字节正确 |
| **119 及以后**（ControlData / SpanInfo / List / ResetTable / #SYSTEM） | ❌ 一律 0 字节 |

两次实验（元数据在前、文件在前）**都是从 119 字节处开始失败**。
119 = 0x77，正好是「恰好能读到的最后一个字节」。

这说明读端对 Section0 数据的可用长度有个我们没复现的判定
（很可能来自 `::DataSpace/Storage/MSCompressed/Content` 对象或 Section0 头的某个字段），
不是纯粹的 `HeaderSuffix.Offset + offset`。

**下一步**：用 chmcmd 生成的 CHM 做参照，或精读 FPC `chmreader.pas` 里
`GetBlockFromSection` / `fHeaderSuffix` 的完整用法（第 940-970 行）。

## 十二、根因确认：变长整数是大端 base-128（2026-11-28 夜）

这是拖了好几轮的真正根因。FPC `chmbase.pas`：

```pascal
temp := ReadByte;
while temp >= $80 do begin
  total := (total shl 7) + (temp and $7f);   // 大端：先左移再累加
  temp := ReadByte;
end;
Result := (total shl 7) + temp;
```

我之前按 LEB128（小端）实现，**所有 ≥128 的数值全错**。小值两种编码一样，所以小条目一直是对的——
这解释了「119 / 134 字节处开始失败」的怪现象：那正好是第一个 ≥128 的偏移值。

**修复后对照 7-Zip（真实 CHM XLMACRO.CHM）：**

| 条目 | 修复前 | 修复后 | 7-Zip |
|---|---|---|---|
| `#IDXHDR` | 32 | 4096 | 4096 ✓ |
| `#SYSTEM` | 7457 | 4282 | 4282 ✓ |
| `xlMacroFunctions.htm` | 3722 | 1309 | 1309 ✓ |
| `xlmacro.hhc` | 3969 | 159 | 159 ✓ |
| `#WINDOWS` | 9729 | 204 | 204 ✓ |
| `$FIftiMain` | 14634 | 5490 | 5490 ✓ |

**结论：读端已与 7-Zip 完全一致** —— CHM 编辑器的「解包/读取」这条路真正可用了。

写端同步受益：容器、目录、元数据全部被 7-Zip 正确解析；`#SYSTEM`(106B)、`test.htm`(90B) 条目正确；
LZX 块头部按 libmspack 规则解码也正确（类型=3、长度=90）。

## 十三、剩下的疑点：type-3 块能否被 Windows 解码

hh.exe 能打开我们的 CHM（窗口出现），但标题仍是「帮助」，页面内容无法确认；
7-Zip 解压我们的压缩内容得到全零。

两种可能：
1. 7-Zip 的 CHM 处理器不支持 LZX **block type 3（未压缩块）** —— 那它是错的但不是权威
2. hh.exe 同样不接受 type-3，必须做真正的 LZX 压缩

**下一步（二选一）**
- A. 验证 type-3：构造最小 CHM 用多个读端交叉验证
- B. 稳妥路线：移植 FPC 的 `paslzx.pas`（真正的 LZX 压缩），彻底不依赖 type-3

另需补 `#WINDOWS` + `#STRINGS`（窗口定义，hh.exe 的窗口标题来自它们）：
`#WINDOWS` 每条 196 字节；`#STRINGS` 是「以 \0 开头的字符串表 + 字节偏移作索引」。

### 实测 `#WINDOWS`（借用真实样本的结构，只换字符串索引）

真实样本 `#WINDOWS` 204 字节 = `u32 1` + `u32 196` + 一条 196 字节条目：

| 偏移 | 字段 | 样本值 |
|---|---|---|
| 0x08 | window name（#STRINGS 索引） | 1 → "MAIN" |
| 0x0C | flags（有效字段位掩码） | 0x532 |
| 0x10 | nav_style | 0x60560 |
| 0x14 | title（索引） | 6 → "Microsoft Office Excel 2003 帮助" |
| 0x20~0x2C | 窗口矩形 | 0,0,445,514 |
| 0x60 | toc 文件（索引） | 39 → "xlmacro.hhc" |
| 0x64 | index 文件 | 0 |
| 0x68 | 默认页（索引） | 51 → "html/xlMacroFunctions.htm" |

用这个结构、把我们自己的字符串表和标题塞进去，hh.exe 的窗口标题**仍然是「帮助」**。
说明它根本没读到我们压缩段里的 `#WINDOWS` —— 与 7-Zip 解密失败一致。

### 另一个发现：真实 CHM 的 Section0 顺序

真实样本是 `[元数据 134B][#SYSTEM 4282B][Content 3776B]`，
即 `Content` 永远在 Section0 数据的最末尾，紧随最后一个未压缩内部文件。

## 十四、结论与路线建议

写端剩余工作 = 忠实移植 chmcmd 的完整实现（真 LZX 压缩 + #TOPICS/#URLTBL/#URLSTR/#STRINGS/#WINDOWS），
工作量是「数天」级别，不是一两轮能完成的。

**更务实的路线**：先装 FPC（含 `chmcmd`）作为编译后端，产品立刻可用；自研写端作为长期目标。
本机下载被 SourceForge 拦截（403），需要人工用浏览器下载。
