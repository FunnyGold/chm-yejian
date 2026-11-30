# CHM 页匠 v3.6.0

新增**自动更新**：程序能自己从 GitHub Releases 发现新版本、下载并替换自己。

## 新增

- **启动时检查更新**（默认开，可在构建页取消勾选）
- 发现新版本时弹窗三选一：**立即更新 / 稍后 / 跳过此版本**
- 一键更新流程：下载 → 解包暂存 → 生成替换脚本 → 退出 → 自动替换 → 自动重启
- 构建页新增「检查更新」按钮，可手动检查
- 命令行：
  - `ChmYeJiang.exe --check-update` — 打印当前/最新版本与更新包信息
  - `ChmYeJiang.exe --check-update 3.0.0` — 假装当前版本（仅测试用）
  - `ChmYeJiang.exe --update-prepare <zip>` — 解包并生成替换脚本，不执行（自测用）

## 更新是怎么做的

不使用安装器，直接**覆盖文件**：

1. 下载 `ChmYeJiang-<ver>-win-x64.zip` 到 `%LOCALAPPDATA%\ChmYeJiang\update`
2. 解压到 `update\stage-xxxx`
3. 写一个 `.cmd`：等本进程退出 → `robocopy /E` 覆盖程序目录 → 启动新版本 → 清理
4. 程序立即退出，几秒后新版本自动起来

**你的设置、最近工作区不会丢**（它们在 `%LOCALAPPDATA%\ChmYeJiang`，不在程序目录里）。

## 已知限制

- 仅支持「绿色版 zip」自动更新；用安装包装的，更新后仍是同一目录，效果一致
- 更新期间**不要手动移动/删除**程序目录
- 检查更新走 GitHub API 匿名访问（每小时 60 次上限，够用）
- 跳过版本会记在设置里；手动点「检查更新」仍会提示

---

# English

Automatic updates: the app now checks GitHub Releases, downloads the new version, replaces itself and restarts.

- Check on startup (on by default, toggle in the build page)
- Prompt with **Update now / Later / Skip this version**
- Flow: download → extract to staging → write a replace script → exit → robocopy → relaunch
- Manual check via the "检查更新" button in the build page
- CLI: `--check-update`, `--check-update <fake-version>`, `--update-prepare <zip>`

Settings and recent workspaces live in `%LOCALAPPDATA%\ChmYeJiang`, so they survive the update.
