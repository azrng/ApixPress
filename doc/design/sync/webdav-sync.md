---
doc_id: DES-T145
doc_type: design
module: sync
feature: webdav-sync
status: draft
last_updated: 2026-12-11
requirement_doc: ../../requirements/sync/webdav-sync.md
contract_doc: ../../contracts/sync/webdav-sync.md
related: ["../architecture.md", "../project-data-export.md", "../update-and-release.md", "../feedback-report.md"]
---

# DES-T145 WebDAV 云同步设计

## 需求追溯

实现 REQ-T145 全部范围（快照备份 + 云端恢复，只推不拉）。未覆盖项：多设备双向合并、快照口令加密（REQ-T145 待确认项 1/4，若拍板引入另改版）。方案参照 SmartVault 已验证的坚果云 WebDAV 同步设计移植，按本仓库单体桌面进程 + 全库 SQLite 形态重设计。

## 契约引用

- CON-T145（`doc/contracts/sync/webdav-sync.md`，**draft 草案**）：云同步设置字段、云端命名约定、`ISyncService` 方法边界。
- CON-T063（`doc/contracts/project-data-export.md`）：不受影响。同步不走项目级备份包链路（`ProjectDataExportService`），走库文件级快照；两条链路语义不同（合并式导入 vs 整库覆盖恢复），互不替代。

## 技术设计

### 模块职责

| 组件 | 位置 | 职责 |
| --- | --- | --- |
| `ISyncService` | `ApixPress.Core/Services/Interfaces` | 云同步编排契约（方法见 CON-T145 §4） |
| `SyncService` | `App/Services/Implementations`（`ISingletonDependency`） | 编排：生成快照 → 上传 → 清理超保留；下载 → 校验 → 兜底 → 覆盖；凭据由调用方注入，不持久化不缓存 |
| `WebDavClient` | `App/Services/Implementations`（内部类，不进 Core） | 纯协议封装：PROPFIND/MKCOL/PUT/GET/DELETE、Basic 认证、multistatus XML 解析、基地址规范化；诊断日志脱敏 |
| `AutoSyncService` | `App/Services/Implementations`（`ISingletonDependency`） | 定时调度（仿 `RequestHistoryRetentionService`）：`Start()/Stop()` + `Interlocked` 防重入 |
| `AppShellSettingsDto` 扩展 | 既有 | 10 个 `Sync*` 字段（CON-T145 §1），设置即存即生效 |
| 设置中心「云同步」分区 | `SettingsDialogView.axaml` + `MainWindowSettingsViewModel` | 配置表单、测试连接、立即备份、云端列表、恢复入口（沉淀型页面内新增分区） |
| 复用 | `VACUUM INTO`（Microsoft.Data.Sqlite）、`SqliteConnection.ClearAllPools()`、`ApplicationRestartService`、`CrashLog`/`PerfLog` | 快照、覆盖前断连、重启生效、日志 |

依赖决策：**零新增 NuGet 依赖**。WebDAV 协议手写（`HttpClient` + `System.Xml.Linq` 解析，SmartVault 同款已在坚果云实测跑通；按 AGENTS「新写最小代码」优先于引入 DavClient 类库）；应用密码按 REQ-T145 待确认项 2 推荐口径明文存 settings.json，不引入 `ProtectedData`。

### 版本事实（2026-12-11 核实）

- `net11.0` / `win-x64`（csproj）；SQLite 原生库 `e_sqlite3.dll` 内嵌版本串 `3.53.4`（实测 `dist/apixpress-aot/e_sqlite3.dll`），`VACUUM INTO` 需 SQLite ≥ 3.27.0（2019-02 发布），满足。
- `Microsoft.Data.Sqlite` 11.0.0、`SQLitePCLRaw.bundle_e_sqlite3` 3.0.5（project.assets.json）。
- 坚果云 WebDAV 基地址 `https://dav.jianguoyun.com/dav/`（SmartVault 生产验证值）。

### 快照生成（数据流一：上传）

```text
触发（定时 tick / 立即备份命令）
  → 读 settings（SyncEnabled/凭据完整性校验；立即备份不要求 SyncEnabled）
  → SemaphoreSlim(1,1)  TryEnter 失败 → 返回「同步进行中」（手动/定时同闸）
  → VACUUM INTO '<数据根>\sync-snapshot-<ts>.db'   ← 一致性快照，不锁写原库（WAL）
  → includeHistory=false：打开快照副本执行
      delete from request_history; vacuum;
    （只删副本，原库与本机历史不受影响；快照范围=全项目全部表 − request_history）
  → PUT <数据根>/… → 坚果云 /ApixPress/apixpress-<ts>.db（流式上传，读后即删临时文件）
  → 成功：PROPFIND 列表 → 超 keepCount 的旧快照逐个 DELETE（单条失败仅 warning）
  → 写 SyncLastAt/LastOk/LastError → 状态广播（设置页上次同步行 + 状态栏消息）
  → finally：删除本地快照临时文件
```

- PUT 用 `If-None-Match: *` 防同名覆盖（时间戳文件名理论不撞，防御成本一行）。
- 快照只含库文件；settings.json（含凭据）在库外，天然不入快照——云端无凭据泄露面。

### 调度（AutoSyncService）

仿 `RequestHistoryRetentionService` 模式，`MainWindow` 在 DB 初始化后 `Start()`、退出 `Stop()`：

```text
Start():
  固定心跳 60s 的 System.Threading.Timer + 启动判定：
    now − SyncLastAt ≥ 当前间隔 → 5s 后补一次（SmartVault firstTimer 教训：
    桌面短会话每次重启计时清零会永远等不到周期）
tick: 读盘判定 SyncEnabled && 凭据非空 && now − max(SyncLastAt) ≥ 间隔 → 上传
  间隔每次 tick 现读（settings 改动即时生效，不为改档位重建定时器）
  失败：记 LastOk=false + LastError，心跳照常，下个满足间隔的 tick 自然再试
  （60s 心跳 ≠ 60s 重试：失败后仍要再等满间隔才重试，满足坚果云限频退避）
```

- 只推不拉（REQ-T145 规则 3）：tick 无任何写本机数据路径。
- 退出时进行中的 PUT 随进程中止；云端若留下半截文件，由恢复侧完整性守门兜住（见「恢复」与 REQ 边界场景一致）。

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
- 日志脱敏：CrashLog/PerfLog 只记操作名+耗时+状态码，禁止出现 URL userinfo、账号、密码。
- URL 路径段 `Uri.EscapeDataString`（时间戳文件名纯 ASCII，防御性处理）。

### 恢复（数据流二，数据安全关键）

```text
选快照 → 二次确认对话框（明告：本机数据将被整库替换、之后的数据丢失）
  → GET → <数据根>\restore-<ts>.db.tmp
  → 校验（任一失败 → 删 tmp、原库不动、报错）：
      ① SQLite 魔数 "SQLite format 3\0"
      ② open(ReadOnly) PRAGMA integrity_check = ok
      ③ schema_migrations max(version) ≤ DatabaseInitializer.CurrentSchemaVersion（=10）
  → SqliteConnection.ClearAllPools()          ← 断开全部连接池
  → 本机兜底：原库 VACUUM INTO '<数据根>\ApixPress.pre-restore-<ts>.db'
  → File.Move(ApixPress.db → ApixPress.old-<ts>) → File.Move(tmp → ApixPress.db)
      （同卷 rename 原子）→ 删除同目录 -wal/-shm 残留
  → ApplicationRestartService 重启（生效前所有界面数据过期）
```

- 启动时（`DatabaseInitializer.Initialize` 尾部）扫描数据根清理遗留 `restore-*.db.tmp` 与 `ApixPress.old-*`（保留最近 1 份 `.old` 供手工回滚，更旧的删除）。
- 兜底 `.pre-restore-*.db` 不自动清理、不进同步，由用户在「存储」分区手动删除（防误删承诺，见界面文案克制）。

### 状态变化

- settings 新增 10 字段（CON-T145 §1）；无数据库迁移、无新表（快照在库外文件层操作）。
- `MainWindowSettingsViewModel` 新增云同步分区属性组与命令：`TestSyncConnectionCommand` / `SaveSyncCredentialsCommand` / `UploadNowCommand` / `RefreshSnapshotsCommand` / `RestoreSnapshotCommand` / `DeleteSnapshotCommand`；`SyncStatusText`（上次同步 时间+结果）。
- 连接状态机（仅 UI 呈现）：未配置 → 测试中 → 已连接/认证失败/网络错误；上传中按钮禁用并转圈；列表 loading/empty/error 三态。

### 失败边界（fail fast 与 warning 后继续）

| 位置 | 口径 |
| --- | --- |
| 凭据缺失/URL 非法 | 命令入口即返回失败（fail fast），不发网络请求 |
| 快照生成失败（磁盘/锁） | 上传终止、记失败，不动云端 |
| 上传成功但清理失败 | 整体成功，清理失败仅 CrashLog warning（SmartVault 同口径：避免删旧失败炸掉成功事实） |
| 列表解析失败 | 呈现错误态 + 重试按钮，不清 UI 旧数据 |
| 恢复校验失败 | fail fast，原库不动（三校验先于任何写操作） |
| Move 阶段失败 | 尽力回滚 `ApixPress.old-*` → 原名，报错提示重启 |
| 退出竞态（tick 撞上退出） | `CancellationTokenSourceHelper` 取消 + 防重入闸，进行中上传随进程终止 |

### 影响链清单（阶段 2 落地时逐项核销）

- `AppShellSettingsDto` +`Sync*` 字段 → `AppDocumentJsonSerializerContext` 源生成注册、`AppShellSettingsService` 克隆方法、`MainWindowSettingsViewModel`、`FeedbackReportService`（T142 逐字段输出，**不得**输出 SyncUrl/SyncUser/SyncToken；用 `grep SyncToken doc/ src/ --include=*报告模板*` 反向核查零残留）。
- `MainWindow.axaml.cs`：`AutoSyncService.Start/Stop` 接线（与 `_historyRetentionService` 同处）。
- 文档同步：README「使用说明」加云同步一节；`doc/requirements/baseline.md` §2.3 删「云端同步」非范围项 + §11 假设行修订（标注 T145 拍板）。

## 界面原型

沉淀型：直接落 `SettingsDialogView.axaml` 新分区（命中 ui-AGENTS 决策表默认行——技术栈已定、在既有设置对话框内扩展，非新窗口；mock 边界经 `ISyncService` Fake 注入，红线一同款）。选型说明随本设计一并提交，不单独等确认；页面确认门控在阶段 1。

```text
┌─ 设置中心 ─┬─ 云同步 ──────────────────────────────────────┐
│ 通用        │ WebDAV 连接                                    │
│ 存储        │  地址   [https://dav.jianguoyun.com/dav/]      │
│ 反馈        │  账号   [user@example.com        ]             │
│ 关于        │  应用密码 [●●●●●●●●●●          ] 👁           │
│ ▸云同步     │  [测试连接]  ✓ 连接成功 / ✗ 认证失败 / ✗ 网络错误│
│             │ ────────────────────────────────────────────  │
│             │ 自动备份                        [开关]         │
│             │  间隔     [1 小时 ▾]  保留数量  [10 ▾]         │
│             │  包含请求历史      [☐]                         │
│             │  上次备份 2026-12-11 10:30 ✓ 成功（2.1 MB）    │
│             │  上次备份 2026-12-11 10:30 ✗ 网络错误  [重试]  │
│             │ [立即备份]（上传中：⟳ 备份上传中…，按钮禁用）  │
│             │ ────────────────────────────────────────────  │
│             │ 云端备份                    [刷新列表]         │
│             │  ┌ 2026-12-11 10:30  2.1 MB   [恢复] [删除] ┐ │
│             │  │ 2026-12-10 09:12  2.0 MB   [恢复] [删除] │ │
│             │  └ …                                       ┘ │
│             │ （空态：「云端还没有备份，先完成连接配置」）    │
│             │ （错误态：✗ 无法读取云端列表 [重试]）          │
└─────────────┴───────────────────────────────────────────────┘

恢复二次确认（分区内浮层，同「内嵌确认浮层」既有交互范式）：
│ ⚠ 将用 2026-12-10 09:12 的备份（2.0 MB）整体替换本机全部项目 │
│   数据，本机当前数据此后不可找回。恢复后应用将重启。         │
│                                  [取消]  [确认恢复]         │
```

## 交互与异常

- 操作流程/状态流转见上两节；异常表覆盖 REQ-T145「边界场景与异常」全部 10 行（对应位置：调度节、协议层表、恢复节、启动清理）。
- 验证方式：`ApixPress.App.Tests` 新增——`WebDavClient` 用本地 HTTP 桩（既有 `tools/ApixPress.TestApi` 扩 4 个 WebDAV mock 端点或测试内嵌 `HttpListener`）覆盖 PROPFIND 解析/MKCOL 405 幂等/401 映射/命名过滤；`SyncService` 用 Fake `WebDavClient` 覆盖「上传成功才清理」「快照不含历史=副本删表、原库不变」「恢复三校验拒绝且原库不动」；settings 兼容（无 `Sync*` 旧文件读取默认值）；反馈报告脱敏回归断言。恢复覆盖链走隔离数据根集成测试。
- 界面 smoke：设置对话框云同步分区全状态手工清单（含键盘可达）。

## 变更记录

| 日期 | 变更 |
| --- | --- |
| 2026-12-11 | 初稿（T145 阶段 0）：移植 SmartVault 坚果云方案并按本仓库全库快照形态重设计；SQLite 3.53.4 实证 VACUUM INTO 可用；零新增依赖口径 |
