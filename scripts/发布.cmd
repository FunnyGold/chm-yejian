@echo off
chcp 936 >nul
rem ---------------------------------------------------------------
rem  CHM 页匠 —— 一键发布到 GitHub
rem  双击本文件即可。用 -ExecutionPolicy Bypass 调用 PowerShell，
rem  不改动系统执行策略，也不受"禁止运行脚本"限制。
rem ---------------------------------------------------------------
setlocal
cd /d "%~dp0.."
echo.
echo ============================================
echo   CHM 页匠 —— 发布到 GitHub
echo ============================================
echo.
echo   1) 建仓库并推送代码
echo   2) 创建 Release 并上传安装包
echo.
echo   前提：已经登录过 GitHub CLI
echo   （没登录会提示你先执行一条登录命令）
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0publish-github.ps1" %*
echo.
echo ============================================
pause
endlocal
