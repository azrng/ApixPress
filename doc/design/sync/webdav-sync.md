---
doc_id: DES-T145
doc_type: design
module: sync
feature: webdav-sync
status: approved
last_updated: 2026-12-11
requirement_doc: ../../requirements/sync/webdav-sync.md
contract_doc: ../../contracts/sync/webdav-sync.md
related: ["../architecture.md", "../project-data-export.md", "../update-and-release.md", "../feedback-report.md"]
---

# DES-T145 WebDAV 云同步设计

## 需求追溯

实现 REQ-T145 全部范围（自动只推 + 手动拉取覆盖，快照加密上云）。未覆盖项：记录级双向合并（REQ-T145 已拍板不做）。方案参照 SmartVault 坚果云 WebDAV 同步设计移植，按本仓库单体桌面进程 + 全库 SQLite + 加密快照形态重设计。

## 契约引用

- CON-T145（`doc/contracts/sync/webdav-sync.md`，**draft 草案**）：云同步设置字段、云端命名约定、加密容器布局、`ISyncService` 方法边界。
- CON-T063（`doc/contracts/project-data-export.md`）：不受影响。同步不走项目级备份包链路（`ProjectDataExportService`），走库文件级快照；两条链路语义不同（合并式导入 vs 整库覆盖恢复），互不替代。

## 技术设计

### 模块职责

| 组件 | 位置 | 职责 |
| --- | --- | --- |
| `ISyncService` | `ApixPress.Core/Services/Interfaces` | 云同步编排契约（方法见 CON-T145 §4） |
| `SyncService` | `App/Services/Implementations`（`ISingletonDependency`） | 编排：快照 → 加密 → 上传 → 清理；回退点先传 → 下载 → 解密校验 → 兜底 → 覆盖；凭据由调用方注入，不持久化不缓存 |
| `SnapshotCrypto` | `App/Helpers`（静态类） | 加密容器读写：PBKDF2-SHA256(600k) 派生 + 1 MiB 分块 AES-GCM 流式加解密（CON-T145 §3）；不依赖 BCL 之外任何包 |
| `WebDavClient` | `App/Services/Implementations`（内部类，不进 Core） | 纯协议封装：PROPFIND/MKCOL/PUT/GET/DELETE、Basic 认证、multistatus XML 解析、基地址规范化；诊断日志脱敏 |
| `AutoSyncService` | `App/Services/Implementations`（`ISingletonDependency`） | 定时调度（仿 `RequestHistoryRetentionService`）：`Start()/Stop()` + `Interlocked` 防重入 |
| `AppShellSettingsDto` 扩展 | 既有 | 11 个 `Sync*` 字段（CON-T145 §1），设置即存即生效 |
| 设置中心「云同步」分区 | `SettingsDialogView.axaml` + `MainWindowSettingsViewModel` | 配置表单、测试连接、立即备份、云端列表、拉取入口（沉淀型页面内新增分区） |
| 复用 | `VACUUM INTO`（Microsoft.Data.Sqlite）、`SqliteConnection.ClearAllPools()`、`ApplicationRestartService`、`CrashLog`/`PerfLog`、`CancellationTokenSourceHelper` | 快照、覆盖前断连、重启生效、日志、取消 |

依赖决策：**零新增 NuGet 依赖**。WebDAV 协议手写（`HttpClient` + `System.Xml.Linq`，SmartVault 同款已在坚果云实测跑通）；加密用 BCL 自带 `Rfc2898DeriveBytes.Pbkdf2` + `AesGcm`；应用密码与备份口令按 REQ-T145 拍板口径明文存 settings.json，不引入 `ProtectedData`。

### 版本事实（2026-12-11 核实）

- `net11.0` / `win-x64`（csproj）；SQLite 原生库 `e_sqlite3.dll` 内嵌版本串 `3.53.4`（实测 `dist/apixpress-aot/e_sqlite3.dll`），`VACUUM INTO` 需 SQLite ≥ 3.27.0（2019-02 发布），满足。
- `Microsoft.Data.Sqlite` 11.0.0、`SQLitePCLRaw.bundle_e_sqlite3` 3.0.5（project.assets.json）。
- `DatabaseInitializer.CurrentSchemaVersion = 10`（快照版本门槛值，升迁移号时同步生效，无需改同步代码）。
- 坚果云 WebDAV 基地址 `https://dav.jianguoyun.com/dav/`（SmartVault 生产验证值，仅作输入框占位符）。

### 快照生成与上传（数据流一）

```text
触发（定时 tick / 立即备份 / 拉取前回退点）
  → 读 settings：凭据三项 + SyncBackupKey 完整性校验（回退点/立即备份不要求 SyncEnabled）
  → SemaphoreSlim(1,1) TryEnter 失败 → 返回「同步进行中」（手动/定时同闸）
  → VACUUM INTO '<数据根>\sync-snapshot-<ts>.db'   ← 一致性快照，不锁写原库（WAL）
  → includeHistory=false：打开快照副本执行
      delete from request_history; vacuum;
    （只删副本，原库与本机历史不受影响）
  → SnapshotCrypto.Encrypt(副本文件 → <ts>.ape)：每文件随机 salt，1 MiB 分块 AES-GCM 流式，
    schemaVersion 写容器头（CON-T145 §3/§5）
  → PUT 加密产物 → 坚果云 /ApixPress/apixpress-<ts>.ape（流式上传）
  → 成功：PROPFIND 列表 → 超 keepCount 的旧快照逐个 DELETE（单条失败仅 warning）
  → 写 SyncLastAt/LastOk/LastError → 状态广播（设置页上次同步行 + 状态栏消息）
  → finally：删除本地快照明文与密文临时文件
```

- PUT 用 `If-None-Match: *` 防同名覆盖（时间戳文件名理论不撞，防御成本一行）。
- 快照只含库文件；settings.json（含凭据与备份口令）在库外，天然不入快照——云端无凭据泄露面；快照明文只在本机临时文件短暂存在，上传物已是密文。

### 调度（AutoSyncService）

仿 `RequestHistoryRetentionService` 模式，`MainWindow` 在 DB 初始化后 `Start()`、退出 `Stop()`：

```text
Start():
  固定心跳 60s 的 System.Threading.Timer + 启动判定：
    now − SyncLastAt ≥ 当前间隔 → 5s 后补一次（SmartVault firstTimer 教训：
    桌面短会话每次重启计时清零会永远等不到周期）
tick: 读盘判定 SyncEnabled && !SyncServerChanged && 凭据+备份口令非空 && now − max(SyncLastAt) ≥ 间隔 → 上传
  间隔每次 tick 现读（settings 改动即时生效，不为改档位重建定时器）
  失败：记 LastOk=false + LastError，心跳照常，下个满足间隔的 tick 自然再试
  （60s 心跳 ≠ 60s 重试：失败后仍要再等满间隔才重试，满足坚果云限频退避）
```

- **只推不拉**（REQ-T145 规则 3）：tick 无任何写本机数据路径；覆盖只发生在用户显式 `PullAsync`。

更改网盘地址、账号或应用密码会取消旧的读取，清除旧快照、待确认操作和连接状态。编辑期间不主动查询，用户可手动刷新。快照操作失败时，错误显示在列表上方，保留已有行供重试。旧账号的备份结果不能覆盖新账号的状态。

变更已有服务器的协议、主机或端口时，保留已填凭据，暂停自动备份和自动读取快照。编辑中清空地址也会触发保护。同一服务器仅调整目录时保留开关。暂停状态在重启后保留，核对地址和凭据后可手动启用。

### WebDAV 协议层（WebDavClient）

| 操作 | 请求 | 判定 |
| --- | --- | --- |
| 测试连接 | `PROPFIND / Depth:0` | 207=成功；401/403→「认证失败」；其余→网络/服务错误 |
| 确保目录 | `PROPFIND /ApixPress/` → 404 时 `MKCOL` | 并发 MKCOL 返回 405 视为成功 |
| 列表 | `PROPFIND /ApixPress/ Depth:1`（body: getcontentlength+getlastmodified+resourcetype） | 解析 multistatus，按命名正则过滤（REQ 边界：网盘端改名文件不列） |
| 上传 | `PUT /ApixPress/<name>`（`If-None-Match:*`，仅不存在时创建） | 201/204/200 成功；412 视为重名冲突报错 |
| 下载 | `GET` | 200 → 落临时文件（流式，不整包进内存） |
| 删除 | `DELETE` | 204/200 成功；404 幂等成功 |

- 单例静态 `HttpClient`（复用连接防 socket 耗尽）；凭据逐请求设置 Authorization 头，不进静态默认头；超时：元数据操作 15s，上传/下载不设短超时（超大库约束记 REQ-T145 非功能，靠可取消兜底）。
- 日志脱敏：CrashLog/PerfLog 只记操作名+耗时+状态码，禁止出现 URL userinfo、账号、应用密码、备份口令。
- URL 路径段 `Uri.EscapeDataString`（时间戳文件名纯 ASCII，防御性处理）。

### 拉取覆盖（数据流二，数据安全关键）

```text
选快照 → 确认框 ①「将先把本机当前数据上传为回退点，然后用所选快照覆盖本机」
  → ① 回退点：走数据流一（占用保留池；失败 → 中止，本机不动，提示重试）   ← REQ 边界「回退点缺失不允许覆盖」
  → ② GET 所选快照 → <数据根>\restore-<ts>.ape.tmp
  → ③ SnapshotCrypto.Decrypt → <数据根>\restore-<ts>.db.tmp
      首块认证失败 → 删 tmp、报「备份口令不正确或备份已损坏」、原库不动（不区分口令/损坏）
  → ④ 明文校验（任一失败 → 删 tmp、原库不动、报错）：
      a. SQLite 魔数 "SQLite format 3\0"
      b. open(ReadOnly) PRAGMA integrity_check = ok
      c. 容器头 schemaVersion ≤ DatabaseInitializer.CurrentSchemaVersion
  → ⑤ SqliteConnection.ClearAllPools()          ← 断开全部连接池
  → ⑥ 本机兜底：原库 VACUUM INTO '<数据根>\ApixPress.pre-restore-<ts>.db'
  → ⑦ File.Move(ApixPress.db → ApixPress.old-<ts>) → File.Move(tmp → ApixPress.db)
      （同卷 rename 原子）→ 删除同目录 -wal/-shm 残留
  → ⑧ ApplicationRestartService 重启（生效前所有界面数据过期）
```

- 启动时（`DatabaseInitializer.Initialize` 尾部）扫描数据根清理遗留 `restore-*.tmp` 与 `ApixPress.old-*`（保留最近 1 份 `.old` 供手工回滚，更旧的删除）。
- 兜底 `.pre-restore-*.db`（明文，与正式库同级同隐私面）不自动清理、不进同步；「回退点」在云端可再拉回（REQ 验收 8）。

### 状态变化

- settings 新增 11 字段（CON-T145 §1）；无数据库迁移、无新表（快照在库外文件层操作）。
- `MainWindowSettingsViewModel` 新增云同步分区属性组与命令：`TestSyncConnectionCommand` / `SaveSyncCredentialsCommand` / `UploadNowCommand` / `RefreshSnapshotsCommand` / `PullSnapshotCommand` / `DeleteSnapshotCommand`；`SyncStatusText`（上次同步 时间+结果）。
- 连接状态机（仅 UI 呈现）：未配置 → 测试中 → 已连接/认证失败/网络错误；上传中按钮禁用并转圈；列表 loading/empty/error 三态。

### 失败边界（fail fast 与 warning 后继续）

| 位置 | 口径 |
| --- | --- |
| 凭据/备份口令缺失、URL 非法 | 命令入口即返回失败（fail fast），不发网络请求 |
| 快照生成/加密失败（磁盘） | 上传终止、记失败，不动云端 |
| 上传成功但清理失败 | 整体成功，清理失败仅 CrashLog warning（SmartVault 同口径：避免删旧失败炸掉成功事实） |
| 列表解析失败 | 呈现错误态 + 重试按钮，不清 UI 旧数据 |
| 回退点上传失败 | 拉取整体中止，本机不动（fail fast，无回退点不覆盖） |
| 解密/明文校验失败 | fail fast，原库不动（校验全部先于任何写操作） |
| Move 阶段失败 | 尽力回滚 `ApixPress.old-*` → 原名，报错提示重启 |
| 退出竞态（tick 撞上退出） | `CancellationTokenSourceHelper` 取消 + 防重入闸，进行中上传随进程终止 |

### 影响链清单（阶段 2 落地时逐项核销）

- `AppShellSettingsDto` +`Sync*` 字段 → `AppDocumentJsonSerializerContext` 源生成注册、`AppShellSettingsService` 克隆方法、`MainWindowSettingsViewModel`、`FeedbackReportService`（T142 逐字段输出，**不得**输出 SyncUrl/SyncUser/SyncToken/SyncBackupKey；交付前 grep 报告模板无残留）。
- `MainWindow.axaml.cs`：`AutoSyncService.Start/Stop` 接线（与 `_historyRetentionService` 同处）。
- 文档同步：README「使用说明」加云同步一节；`doc/requirements/baseline.md` §2.3 删「云端同步」非范围项 + §11 假设行修订（标注 T145 拍板）。

## 界面原型

沉淀型：直接落 `SettingsDialogView.axaml` 新分区（命中 ui-AGENTS 决策表默认行——技术栈已定、在既有设置对话框内扩展，非新窗口；mock 边界经 `ISyncService` Fake 注入，红线一同款）。选型说明随本设计一并提交，不单独等确认；页面确认门控在阶段 1。

```text
┌─ 设置中心 ─┬─ 云同步 ──────────────────────────────────────────┐
│ 通用        │ WebDAV 连接                                        │
│ 存储        │  地址     [https://dav.jianguoyun.com/dav/ ] ←占位符│
│ 反馈        │  账号     [user@example.com           ]            │
│ 关于        │  应用密码 [●●●●●●●●●●            ] 👁             │
│ ▸云同步     │  备份口令 [●●●●●●●●●●            ] 👁             │
│             │  [测试连接]  ✓ 连接成功 / ✗ 认证失败 / ✗ 网络错误   │
│             │ ─────────────────────────────────────────────────  │
│             │ 自动备份                            [开关]         │
│             │  间隔     [1 小时 ▾]  保留数量  [10 ▾]             │
│             │  包含请求历史      [☐]                             │
│             │  上次备份 2026-12-11 10:30 ✓ 成功（2.1 MB）        │
│             │  上次备份 2026-12-11 10:30 ✗ 网络错误      [重试]  │
│             │ [立即备份]（上传中：⟳ 备份上传中…，按钮禁用）      │
│             │ ─────────────────────────────────────────────────  │
│             │ 云端备份                        [刷新列表]         │
│             │  ┌ 2026-12-11 10:30  2.1 MB  [拉取] [删除] ┐      │
│             │  │ 2026-12-10 09:12  2.0 MB  [拉取] [删除] │      │
│             │  └ …                                          ┘    │
│             │ （空态：「云端还没有备份，先完成连接配置」）        │
│             │ （错误态：✗ 无法读取云端列表 [重试]）              │
└─────────────┴────────────────────────────────────────────────────┘

拉取确认浮层（同「内嵌确认浮层」既有交互范式，两步文案一步呈现）：
│ ① 本机当前数据将先上传为回退点  ② 用 2026-12-10 09:12（2.0 MB）    │
│   整体替换本机全部项目数据，此后本机数据被替换不可自动回退。       │
│   应用将重启。                          [取消]  [确认拉取覆盖]     │
```

## 交互与异常

- 操作流程/状态流转见上两节；异常表与协议层表、调度节、拉取节合并覆盖 REQ-T145「边界场景与异常」全部 12 行（含备份口令错误、回退点上传失败两行新增）。
- 验证方式：`ApixPress.App.Tests` 新增——`SnapshotCrypto` 回路（加密→解密字节一致、错口令拒绝、截断损坏拒绝、分块跨界尺寸）；`WebDavClient` 用本地 HTTP 桩（既有 `tools/ApixPress.TestApi` 扩 WebDAV mock 端点或测试内嵌 `HttpListener`）覆盖 PROPFIND 解析/MKCOL 405 幂等/401 映射/命名过滤；`SyncService` 用 Fake `WebDavClient` 覆盖「上传成功才清理」「快照不含历史=副本删表、原库不变」「回退点失败中止拉取」「解密校验拒绝且原库不动」；settings 兼容（无 `Sync*` 旧文件读取默认值）；反馈报告脱敏回归断言。拉取覆盖链走隔离数据根集成测试。
- 界面 smoke：设置对话框云同步分区全状态手工清单（含键盘可达）。

## 变更记录

| 日期 | 变更 |
| --- | --- |
| 2026-12-11 | 初稿（T145 阶段 0）：移植 SmartVault 坚果云方案并按本仓库全库快照形态重设计；SQLite 3.53.4 实证 VACUUM INTO 可用；零新增依赖口径 |
| 2026-12-11 | 拍板修订：`RestoreAsync`→`PullAsync`（回退点先传 + 拉取覆盖两步流）；新增 `SnapshotCrypto` 加密容器（BCL PBKDF2+AesGcm 分块，仍零新增依赖）；地址改占位符不预填；`SyncBackupKey` 入 settings 与反馈报告脱敏清单；确认浮层文案与验收对齐 REQ 新版 |
| 2026-12-11 | 阶段 2 实现落地：`SnapshotCrypto`/`WebDavClient`/`SyncService`/`AutoSyncService` 交付，`FakeSyncService` 删除（测试桩迁至 `ViewModelSharedTestDoubles`）；`MainWindow` 接线 `AutoSyncService.Start/Stop` 与设置页结果广播；`DatabaseInitializer.Initialize` 尾部清理同步残留临时文件（`restore-*.tmp`/`sync-snapshot-*` 全删、`ApixPress.old-*` 留最新 1 份、`pre-restore-*` 不删）；PUT 412 撞名等下一秒重取时间戳重试（≤3 次）；nonce 前缀修正为盐前 8 字节拷入 12 字节 nonce（修复 16 字节整拷越界）；新增 21 项测试（加密回路/协议解析/上传-清理-拉取边界），全量 568 项通过 |
