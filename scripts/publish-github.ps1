# 一键发布到 GitHub（建仓 + 推送 + 发 Release）
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File scripts\publish-github.ps1 -DryRun
#   powershell -ExecutionPolicy Bypass -File scripts\publish-github.ps1 -Visibility public
#   powershell -ExecutionPolicy Bypass -File scripts\publish-github.ps1 -Version v3.5.1
#
# 前置：已登录 gh（脚本会检查；没登录会提示你去执行 gh auth login）
[CmdletBinding()]
param(
    [string]$Name = 'chm-yejian',
    [ValidateSet('public', 'private')][string]$Visibility = 'public',
    [string]$Version = 'v3.5.1',
    [switch]$SkipRelease,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location $root

function Step($msg) { Write-Host ''; Write-Host ('== ' + $msg) -ForegroundColor Cyan }
function Ok($msg) { Write-Host ('   [OK] ' + $msg) -ForegroundColor Green }
function Warn($msg) { Write-Host ('   [!] ' + $msg) -ForegroundColor Yellow }

# 调用外部命令：不让 stderr 变成终止错误，统一拿输出和退出码
function Invoke-Native {
    param([string]$Exe, [string[]]$Arguments, [switch]$Quiet)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($Quiet) { $out = & $Exe @Arguments 2>$null | Out-String } else { $out = & $Exe @Arguments 2>&1 | Out-String }
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prev
    }
    return [pscustomobject]@{ Out = $out.Trim(); Code = $code }
}

# ---------- 1. 找到 gh ----------
Step '检查 gh'
$gh = (Get-Command gh -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (-not $gh) {
    $fallback = 'E:\LinShi\DSH\工具\gh\bin\gh.exe'
    if (Test-Path $fallback) { $gh = $fallback }
}
if (-not $gh) {
    Warn '找不到 gh。请先安装 GitHub CLI：https://cli.github.com/'
    exit 1
}
$ver = (Invoke-Native $gh @('--version')).Out.Split("`n")[0]
Ok ("gh: " + $gh + "  (" + $ver + ")")

# ---------- 2. 检查登录 ----------
Step '检查登录状态'
$auth = Invoke-Native $gh @('auth', 'status') -Quiet
if ($auth.Out) { $auth.Out.Split("`n") | ForEach-Object { Write-Host ('   ' + $_.TrimEnd()) } }
if ($auth.Code -ne 0) {
    Write-Host ''
    Warn '还没登录 GitHub。请先执行下面这条（会打开浏览器授权）：'
    Write-Host ''
    Write-Host ('   & "' + $gh + '" auth login --web --git-protocol https') -ForegroundColor White
    Write-Host ''
    Write-Host '   登录完成后重新运行本脚本。'
    exit 1
}
$me = Invoke-Native $gh @('api', 'user', '--jq', '.login')
if ($me.Code -ne 0) { Warn '无法读取当前用户'; exit 1 }
$owner = $me.Out.Trim()
Ok ('已登录：' + $owner)

# ---------- 3. 检查工作区 ----------
Step '检查仓库状态'
if (-not (Test-Path (Join-Path $root '.git'))) { Warn '当前目录不是 git 仓库'; exit 1 }
$dirty = (Invoke-Native 'git' @('status', '--porcelain')).Out
if ($dirty) {
    Warn '有未提交的改动：'
    $dirty.Split("`n") | Select-Object -First 8 | ForEach-Object { Write-Host ('   ' + $_) }
    if (-not $DryRun) { Warn '请先 git add / git commit 再发布'; exit 1 }
} else { Ok '工作区干净' }
$branch = (Invoke-Native 'git' @('branch', '--show-current')).Out
$commits = (Invoke-Native 'git' @('rev-list', '--count', 'HEAD')).Out
Ok ('分支 ' + $branch + '，提交 ' + $commits + ' 次')

# ---------- 4. 建仓 ----------
$repo = $owner + '/' + $Name
Step ('目标仓库：' + $repo)
$view = Invoke-Native $gh @('repo', 'view', $repo) -Quiet
$exists = ($view.Code -eq 0)

if ($exists) {
    Ok '仓库已存在，跳过创建'
} elseif ($DryRun) {
    Ok ('[DryRun] 将执行：gh repo create ' + $Name + ' --' + $Visibility + ' --source . --remote origin --push')
} else {
    Ok '创建仓库并推送…'
    $r = Invoke-Native $gh @('repo', 'create', $Name, ('--' + $Visibility), '--source', '.', '--remote', 'origin', '--push')
    if ($r.Out) { $r.Out.Split("`n") | ForEach-Object { Write-Host ('   ' + $_) } }
    if ($r.Code -ne 0) { Warn '创建失败'; exit 1 }
}

# ---------- 5. 推送 ----------
if ($exists) {
    Step '推送'
    $remotes = (Invoke-Native 'git' @('remote')).Out
    if ($remotes -notmatch 'origin') {
        if ($DryRun) { Ok ('[DryRun] 将执行：git remote add origin https://github.com/' + $repo + '.git') }
        else { Invoke-Native 'git' @('remote', 'add', 'origin', ('https://github.com/' + $repo + '.git')) | Out-Null }
    }
    if ($DryRun) {
        Ok ('[DryRun] 将执行：git push -u origin ' + $branch)
    } else {
        $pr = Invoke-Native 'git' @('push', '-u', 'origin', $branch)
        if ($pr.Out) { $pr.Out.Split("`n") | Select-Object -Last 4 | ForEach-Object { Write-Host ('   ' + $_) } }
        if ($pr.Code -ne 0) { Warn '推送失败'; exit 1 }
        Ok '推送完成'
    }
}

# ---------- 6. 发 Release ----------
if (-not $SkipRelease) {
    Step ('发 Release ' + $Version)
    $bare = $Version -replace '^v', ''
    $notes = Join-Path $root ('docs\RELEASE-' + $bare + '.md')
    $assets = @(Get-ChildItem (Join-Path $root 'dist') -Filter ('*' + $bare + '*.zip') -ErrorAction SilentlyContinue)
    if (-not (Test-Path $notes)) { Warn ('没有发布说明：' + $notes + '（将用标题作为说明）') }
    if ($assets.Count -eq 0) { Warn 'dist 里没有对应版本的 zip，Release 将不含附件' }
    else { Ok ('附件 ' + $assets.Count + ' 个：' + (($assets | ForEach-Object { $_.Name }) -join ', ')) }

    if ($DryRun) {
        Ok ('[DryRun] 将执行：gh release create ' + $Version + ' --title "CHM 页匠 ' + $Version + '" --notes-file ' + $notes)
    } else {
        $ghArgs = @('release', 'create', $Version, '--title', ('CHM 页匠 ' + $Version))
        if (Test-Path $notes) { $ghArgs += @('--notes-file', $notes) } else { $ghArgs += @('--notes', ('CHM 页匠 ' + $Version)) }
        foreach ($a in $assets) { $ghArgs += $a.FullName }
        $rel = Invoke-Native $gh $ghArgs
        if ($rel.Out) { $rel.Out.Split("`n") | ForEach-Object { Write-Host ('   ' + $_) } }
        if ($rel.Code -ne 0) { Warn 'Release 创建失败（可能该 tag 已存在）'; exit 1 }
        Ok 'Release 已创建'
    }
}

Write-Host ''
if ($DryRun) { Write-Host 'DryRun 结束，没有做任何改动。' -ForegroundColor Yellow }
else { Write-Host ('完成：https://github.com/' + $repo) -ForegroundColor Green }
