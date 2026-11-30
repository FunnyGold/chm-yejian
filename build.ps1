﻿# 一键构建（Release + 发布目录）
# 用法: powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Push-Location (Join-Path $root 'app')
try {
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { throw 'build 失败' }
    dotnet publish -c Release -r win-x64 --self-contained false -o (Join-Path $root 'dist\ChmYeJiang')
    if ($LASTEXITCODE -ne 0) { throw 'publish 失败' }
    Write-Host ''
    Write-Host ('完成: ' + (Join-Path $root 'dist\ChmYeJiang\ChmYeJiang.exe'))
}
finally {
    Pop-Location
}
