@echo off
setlocal EnableExtensions
chcp 65001 >nul
pushd "%~dp0" || (
    echo Failed to enter script directory.
    pause
    exit /b 1
)
set "GIT_PROXY_SCRIPT=%~f0"
rem ASCII-only batch: cmd misparses lines with multi-byte UTF-8 after chcp 65001.
rem All UI text lives in the PowerShell section below (read from this file as UTF-8).
powershell.exe -NoProfile -Command "$code = [IO.File]::ReadAllText($env:GIT_PROXY_SCRIPT) -split '(?m)^# POWERSHELL\r?$', 2; & ([scriptblock]::Create($code[1]))"
set "result=%errorlevel%"
popd
exit /b %result%

# POWERSHELL
$ErrorActionPreference = 'Stop'
if ($env:GIT_PROXY_URL) { $proxy = $env:GIT_PROXY_URL } else { $proxy = 'http://127.0.0.1:7890' }

# 标准 SSH 地址按同主机、同仓库路径转 HTTPS，供 insteadOf 临时使用，不改写本地配置。
function Get-HttpsAlias {
    param([string]$Url)
    if ($Url -match '^(?:git@(?<server>[\w.-]+):|ssh://git@(?<server>[\w.-]+)(?::22)?/)(?<path>[^/].*)$') {
        return "https://$($Matches.server)/$($Matches.path)"
    }
    return $null
}

function Invoke-Clone {
    $url = (Read-Host '请输入要克隆的 Git 地址').Trim('"', "'", ' ')
    if (!$url) { throw '未输入 Git 地址。' }
    $dir = (Read-Host '本地目录名（直接回车使用默认名称）').Trim('"', "'", ' ')
    if ($url -notmatch '^(?:https?://|git@[\w.-]+:)') {
        throw '地址格式不正确，请输入 https://... 或 git@主机:路径 形式的地址。'
    }
    $options = @('-c', "http.proxy=$proxy")
    $alias = Get-HttpsAlias $url
    if ($alias) { $options += @('-c', "url.$alias.insteadOf=$url") }
    Write-Host "克隆 $url"
    if ($dir) {
        Write-Host "目标目录 $dir"
        git @options clone -- $url $dir
    } else {
        git @options clone -- $url
    }
    if ($LASTEXITCODE -ne 0) { throw "克隆失败，退出码 $LASTEXITCODE。" }
}

function Invoke-Sync {
    param([switch]$Push)
    if ((git rev-parse --is-inside-work-tree 2>$null) -ne 'true') {
        throw '请将脚本放在 Git 项目目录中。'
    }
    $ref = git symbolic-ref --quiet HEAD
    if (!$ref) { throw '当前 HEAD 未指向分支，请先切换到本地分支。' }

    $branch = $ref.Substring(11)
    $remotes = @(git remote)
    if (!$remotes.Count) { throw '仓库尚未配置远端。' }
    $upstream = git config --get "branch.$branch.remote"
    $remote = $upstream
    if ($Push) {
        $preferred = git config --get "branch.$branch.pushRemote"
        if (!$preferred) { $preferred = git config --get remote.pushDefault }
        if ($preferred) { $remote = $preferred }
    }
    if (!$remote) {
        if ($remotes -ccontains 'origin') { $remote = 'origin' }
        elseif ($remotes.Count -eq 1) { $remote = $remotes[0] }
        else { $remote = Read-Host "请选择远端名称 ($($remotes -join ', '))" }
    }
    if ($remotes -cnotcontains $remote) { throw '未找到对应的 Git 远端。' }

    $target = $ref
    if ($remote -ceq $upstream) {
        $merge = git config --get "branch.$branch.merge"
        if ($merge) { $target = $merge }
    }
    if ($target -cnotlike 'refs/heads/*') { throw '跟踪目标不是远程分支。' }

    $options = @('-c', "http.proxy=$proxy", '-c', "remote.$remote.proxy=$proxy")
    if ($Push) { $urls = @(git remote get-url --push --all -- $remote) }
    else { $urls = @(git remote get-url -- $remote) }
    if ($urls.Count -ne 1) { throw '需要一个明确的远端地址，请检查 Git 远端配置。' }
    $url = $urls[0]
    $alias = Get-HttpsAlias $url
    if ($alias) { $options += @('-c', "url.$alias.insteadOf=$url") }
    elseif ($url -notmatch '^https?://') {
        throw '该地址无法自动转换，请配置 HTTP(S) 远端或标准 git@主机:路径 地址。'
    }

    Write-Host "本地分支 $branch    远端 $remote/$($target.Substring(11))"
    if ($Push) {
        if ($target -cne $ref -and (Read-Host '远端分支与本地不同名，确认推送？[y/N]') -inotmatch '^y$') { return }
        git @options push -- $remote "HEAD:$target"
    } else {
        git @options pull --ff-only -- $remote $target
    }
    if ($LASTEXITCODE -ne 0) { throw "操作失败，退出码 $LASTEXITCODE。" }
}

while ($true) {
    Write-Host ''
    Write-Host "代理 $proxy"
    Write-Host '[1] 拉取当前分支'
    Write-Host '[2] 推送当前分支'
    Write-Host '[3] 克隆仓库'
    Write-Host '[0] 退出'
    $choice = Read-Host '>'
    if ($null -eq $choice) { exit 0 }
    $choice = $choice.Trim()
    try {
        switch ($choice) {
            '0' { exit 0 }
            '1' { Invoke-Sync }
            '2' { Invoke-Sync -Push }
            '3' { Invoke-Clone }
            default { Write-Host '请输入 0、1、2 或 3。' -ForegroundColor Yellow }
        }
    } catch {
        Write-Host $_.Exception.Message -ForegroundColor Red
    }
}
