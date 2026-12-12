---
doc_id: DES-007
doc_type: design
module: update
status: approved
last_updated: 2026-12-12
source: 原 doc/design/设计文档.md §7（修复章节错位：原正文被 §8 隔断于文末）
related_docs:
  requirement: ../requirements/index.md
  architecture: ../architecture.md
---

# 关于页检查更新与发布链路

> 原文档中本章节正文（7.1-7.3）被 §8 整段隔断在文件末尾，本次迁移归位。

## 功能目标

- 设置中心「关于」页提供真实可用的「检查更新」，不再 mock
- 更新由主程序进程内完成下载与安装准备（不派生更新子进程），进度与失败直接呈现在设置中心，避免静默下载让用户误以为程序退出
- 发布由 GitHub Actions 自动生成更新包与 `versions.json`，客户端固定从 GitHub Releases 最新资产拉取

## 客户端链路

已配置更新源时，应用启动后自动检查更新，发现新版本时通知用户并在后台下载。通用设置不再提供开关，旧配置中的 `enableUpdateReminder` 会被忽略，下次保存设置时不再写入。

「关于」页顶部只显示一个主操作。更新包就绪后，「检查更新」切换为「重启安装」。点击后禁用重复操作，安装阶段隐藏取消按钮。版本信息集中在顶部，底部保留更新状态和最近检查时间。

1. 启动检查和「关于」页的手动检查共用 `MainWindowSettingsViewModel` 的更新流程。检查和下载期间禁用重复检查，显示进度并允许取消下载。右侧「更新渠道」中的 [GitHub Releases](https://github.com/azrng/ApixPress/releases) 打开全部发布版本，其他渠道名称仅作展示。
2. 优先读取当前程序的有效待安装登记，兼容旧共享目录中属于当前程序的登记。已有就绪包时显示「重启安装」，无需重新下载。没有有效登记时，调用 `IApplicationUpdateService` 获取并解析 `versions.json`，已是最新版本时只展示结果。
3. 发现新版本后，服务在 `%TEMP%/ApixPress-Updates` 下按可执行文件路径隔离副本，按版本划分工作区。准备期间独占当前副本的锁文件，其他进程不能同时准备或清理本次下载。取消或失败后可重新检查。
4. 更新包沿用清单中的 `PacketName`，缺少 `.zip` 时补齐。流式下载先写入 `.part` 文件，SHA256 校验通过后改名并解压。后台下载完成后登记待安装包，用户可以选择「重启安装」或等下次启动自动安装。
5. 手动发起的新下载准备完成后立即调用 `ApplyStagedUpdateAsync`。安装脚本等待主进程退出，使用 robocopy 覆盖安装目录并重启主程序。

## 发布与版本清单

- GitHub Actions 发布 win-x64 NativeAOT 单文件 ApixPress.exe，同时提供仅含该 EXE 的 ZIP 更新包及 FW 备用包
- 每次发布生成 `versions.json`：`PacketName` / `Hash(SHA256)` / `Version` / `Url` / `PubTime`
- 清单默认地址为 `https://github.com/azrng/ApixPress/releases/latest/download/versions.json`，默认更新包为同一发布版本下的 `ApixPress-aot-win-x64.zip`。
- 版本号默认构建/发布按 UTC 时间生成（`yyyy.M.d.HH`）；根目录 `VERSION` 显式版本号优先；`auto`/空/缺失回退 UTC 日期小时版本
- 本地运行 `package-aot.bat` 后，可打开 `dist/apixpress-aot-single/ApixPress.exe`；同级 ZIP 用于更新分发。
- 原生库随 EXE 内嵌，启动时按内容哈希校验并解包至 `%LOCALAPPDATA%/ApixPress/native`，再按绝对路径加载。不同库版本使用独立目录，运行和更新仍使用原主程序路径。
