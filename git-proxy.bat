@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
pushd "%~dp0" || (
    echo 无法进入脚本所在目录。
    pause
    exit /b 1
)
set "GIT_PROXY_SCRIPT=%~f0"
set "GIT_PROXY_URL=http://127.0.0.1:7890"
set "NO_PROXY="
set "result=0"

:menu
echo.
echo 代理 %GIT_PROXY_URL%
echo [1] 拉取当前分支
echo [2] 推送当前分支
echo [0] 退出
echo 请输入数字并按回车：
set "GIT_PROXY_ACTION="
set /p "GIT_PROXY_ACTION=> "
if not defined GIT_PROXY_ACTION goto inputError
setlocal EnableDelayedExpansion
if "!GIT_PROXY_ACTION!"=="0" goto cancel
if "!GIT_PROXY_ACTION!"=="1" goto run
if "!GIT_PROXY_ACTION!"=="2" goto run
endlocal
echo 请选择 1、2 或 0。
goto menu

:run
endlocal
rem 内嵌 PowerShell，复制这一个文件即可使用。
powershell.exe -NoProfile -Command "$code = [IO.File]::ReadAllText($env:GIT_PROXY_SCRIPT) -split '(?m)^# POWERSHELL\r?$', 2; & ([scriptblock]::Create($code[1]))"
set "result=%errorlevel%"
if not "%result%"=="0" echo 操作失败，退出码 %result%。请查看上方提示。
goto menu

:inputError
echo 未读取到选择，按任意键返回菜单。
pause >nul
if not errorlevel 1 goto menu
popd
exit /b 1

:cancel
endlocal
popd
exit /b %result%

# POWERSHELL
$ErrorActionPreference = 'Stop'
try {
    if ((git rev-parse --is-inside-work-tree 2>$null) -ne 'true') {
        throw '请将脚本放在 Git 项目目录中。'
    }
    $ref = git symbolic-ref --quiet HEAD
    if (!$ref) { throw '当前 HEAD 未指向分支，请先切换到本地分支。' }

    $branch = $ref.Substring(11)
    $push = $env:GIT_PROXY_ACTION -eq '2'
    $remotes = @(git remote)
    if (!$remotes.Count) { throw '仓库尚未配置远端。' }
    $upstream = git config --get "branch.$branch.remote"
    $remote = $upstream
    if ($push) {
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

    $options = @('-c', "http.proxy=$env:GIT_PROXY_URL", '-c', "remote.$remote.proxy=$env:GIT_PROXY_URL")
    if ($push) { $urls = @(git remote get-url --push --all -- $remote) }
    else { $urls = @(git remote get-url -- $remote) }
    if ($urls.Count -ne 1) { throw '需要一个明确的远端地址，请检查 Git 远端配置。' }
    $url = $urls[0]
    # 标准 SSH 地址按同主机、同仓库路径临时转 HTTPS，不改写本地配置。
    if ($url -match '^(?:git@(?<server>[\w.-]+):|ssh://git@(?<server>[\w.-]+)(?::22)?/)(?<path>[^/].*)$') {
        $https = "https://$($Matches.server)/$($Matches.path)"
        $options += @('-c', "url.$https.insteadOf=$url")
    } elseif ($url -notmatch '^https?://') {
        throw '该地址无法自动转换，请配置 HTTP(S) 远端或标准 git@主机:路径 地址。'
    }

    Write-Host "本地分支 $branch    远端 $remote/$($target.Substring(11))"
    if ($push) {
        if ($target -cne $ref -and (Read-Host '远端分支与本地不同名，确认推送？[y/N]') -ne 'y') {
            exit 0
        }
        git @options push -- $remote "HEAD:$target"
    } else {
        git @options pull --ff-only -- $remote $target
    }
    exit $LASTEXITCODE
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
