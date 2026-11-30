# 第三方组件与许可

本仓库**只包含自己写的源代码**（C# + Python 脚本）。运行时依赖的第三方二进制
不提交到仓库，由 `docs/BUILD.md` 说明如何获取。发布 Release 时若打包这些二进制，
需同时遵守下列许可。

| 组件 | 用途 | 许可 | 备注 |
|---|---|---|---|
| .NET / WPF | 桌面框架 | MIT | 微软 |
| Microsoft.Web.WebView2 | 预览（改字模式） | 微软 SDK 许可 | NuGet 包 |
| Python（嵌入式发行版） | 运行转换脚本 | PSF License | 发布时附 `LICENSE.txt` |
| python-docx | 读取 .docx | MIT | |
| lxml | XML 解析 | BSD-3-Clause | |
| Pillow | 图片压缩 | HPND | |
| **chmcmd**（Free Pascal 的 HTML Help 编译器） | 生成 CHM | **GPL-2.0+** | **分发二进制需一并提供对应源码**；本项目的重建步骤见 `docs/BUILD.md`，改动已记录在 `tools/patches/` |
| 7-Zip（7z.exe / 7z.dll） | 解包 CHM | LGPL + unRAR 限制 | 发布时附 `7-Zip-License.txt` |

> 如果你打算**公开发布带二进制的 Release**，最省事的做法是：CHM 编译器改用系统里已有的
> `hhc.exe`（Windows HTML Help Workshop），或在 Release 说明里附上 chmcmd 的源码链接。
