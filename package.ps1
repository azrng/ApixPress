[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDirectory = "",
    [switch]$Aot,
    [switch]$NoClean,
    [switch]$NoRestore
)

# AOT 与非 AOT 产物默认分目录存放，避免互相覆盖
if ([string]::IsNullOrEmpty($OutputDirectory)) {
    $OutputDirectory = if ($Aot) { "artifacts/package/win-x64-aot" } else { "artifacts/package/win-x64" }
}

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSCommandPath
$projectPath = Join-Path $repoRoot "src/ApixPress.App/ApixPress.App.csproj"
$resolvedOutputDirectory = if ([System.IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory
} else {
    Join-Path $repoRoot $OutputDirectory
}

if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "Project file not found: $projectPath"
}

if (-not $NoClean -and (Test-Path -LiteralPath $resolvedOutputDirectory)) {
    Remove-Item -LiteralPath $resolvedOutputDirectory -Recurse -Force
}

New-Item -ItemType Directory -Path $resolvedOutputDirectory -Force | Out-Null

$publishArgs = @(
    "publish",
    $projectPath,
    "-c",
    $Configuration,
    "-r",
    $Runtime,
    "-o",
    $resolvedOutputDirectory
)

if ($Aot) {
    # NativeAOT 分支（zip 分发体积 33.0MB，启动约 0.6-0.7s；2026-12-15 实测）：
    # 仅传 AOT 与裁剪属性，单文件关闭与原生库内嵌由 csproj 的 PublishAot 分支生效；
    # PublishTrimmed 由 AOT 隐含为 true，这里显式传递保持幂等
    $publishArgs += @(
        "-p:PublishAot=true",
        "-p:PublishTrimmed=true"
    )
} else {
    # 非 AOT 默认分支：自包含压缩单文件，R2R 关闭（体积优先）：
    # zip 分发体积 -31%，代价是 JIT 冷启动约 1.5s→2.6s，与 csproj Release 配置保持一致
    $publishArgs += @(
        "-p:SelfContained=true",
        "-p:PublishSingleFile=true",
        "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:PublishReadyToRun=false",
        "-p:EnableCompressionInSingleFile=true",
        "-p:PublishTrimmed=false"
    )
}

if ($NoRestore) {
    $publishArgs += "--no-restore"
}

Write-Host "Publishing ApixPress..."
Write-Host "Project: $projectPath"
Write-Host "Runtime: $Runtime"
Write-Host "Mode: $(if ($Aot) { 'NativeAOT' } else { 'SelfContained SingleFile (JIT)' })"
Write-Host "Output: $resolvedOutputDirectory"

dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exePath = Join-Path $resolvedOutputDirectory "ApixPress.exe"
if (-not (Test-Path -LiteralPath $exePath)) {
    throw "Publish completed but ApixPress.exe was not found: $exePath"
}

if ($Aot) {
    # AOT 链接器的原生 pdb 不经发布清单复制，csproj 的清单剔除对它无效，
    # 与 CI release.yml 同款收尾：文件系统删除 pdb，并校验发布目录只含单个 exe
    Get-ChildItem -LiteralPath $resolvedOutputDirectory -Filter *.pdb -File -Recurse | Remove-Item -Force
    $files = @(Get-ChildItem -LiteralPath $resolvedOutputDirectory -Recurse -File -Force)
    if ($files.Count -ne 1 -or $files[0].FullName -ne $exePath) {
        throw "NativeAOT 发布目录必须只包含 ApixPress.exe"
    }
}

Write-Host "Done: $exePath"
