---
doc_id: CON-T145
doc_type: contract
module: sync
feature: webdav-sync
status: draft
last_updated: 2026-12-11
design_doc: ../../design/sync/webdav-sync.md
requirement_doc: ../../requirements/sync/webdav-sync.md
---

# WebDAV 云同步契约草案

阶段 0 草案。`status: draft`；阶段 1 落地 DTO 后本文件转 `superseded`，字段以代码为最终事实来源。完整字段只维护在本文件，不复制进需求或设计正文。

## 1. 云同步设置（扩展 `AppShellSettingsDto`，settings.json）

前缀统一 `Sync`，全部为可选新增字段，旧 settings.json 缺失时按默认值兼容（与 REQ-T063 导出偏好的兼容策略同构）。

| 字段 | 类型 | 默认 | 含义 |
| --- | --- | --- | --- |
| `SyncEnabled` | bool | `false` | 自动备份开关 |
| `SyncUrl` | string | `"https://dav.jianguoyun.com/dav/"` | WebDAV 基地址，规范化后以 `/` 结尾 |
| `SyncUser` | string | `""` | WebDAV 账号 |
| `SyncToken` | string | `""` | 应用密码（明文，口径见 REQ-T145 业务规则 9） |
| `SyncIntervalMinutes` | int | `60` | 间隔档位分钟数，允许 30 / 60 / 180 / 1440 |
| `SyncKeepCount` | int | `10` | 云端保留快照数，最小 1 |
| `SyncIncludeHistory` | bool | `false` | 快照是否包含请求历史 |
| `SyncLastAt` | string | `""` | 上次备份结束时刻，ISO 8601；空表示从未备份 |
| `SyncLastOk` | bool | `false` | 上次备份结果 |
| `SyncLastError` | string | `""` | 上次失败的可读原因（不含凭据） |

## 2. 云端命名约定

| 项 | 取值 |
| --- | --- |
| 云端目录 | WebDAV 根下固定 `ApixPress/`（`MKCOL` 确保存在，已存在跳过） |
| 快照文件名 | `apixpress-{yyyyMMdd-HHmmss}.db`（本地时间；英文前缀避免 URL 编码） |
| 有效性判定 | PROPFIND 结果中仅匹配 `^apixpress-\d{8}-\d{6}\.db$` 的条目列为可恢复快照 |

## 3. 快照文件形态

由 `VACUUM INTO` 生成的独立 SQLite 数据库文件。快照范围控制方式见设计文档「快照生成」：不修改原库，经临时副本按范围删除数据后再上传。快照内不含同步设置与凭据。

## 4. 服务契约（`ISyncService`，Core）

方法名与语义固定，字段类型待阶段 1 落地 DTO 时最终确定。

| 方法 | 输入 | 输出 | 语义 |
| --- | --- | --- | --- |
| `TestConnectionAsync` | 地址、账号、应用密码、`CancellationToken` | `IResultModel<bool>` | 对根目录 `PROPFIND Depth:0`；401/403 归为认证失败 |
| `UploadAsync` | 地址、账号、应用密码、保留数、`includeHistory`、`CancellationToken` | `IResultModel<SyncSnapshotDto>` | 生成快照 → `PUT` → 成功后清理超保留数旧快照 |
| `ListAsync` | 地址、账号、应用密码、`CancellationToken` | `IResultModel<IReadOnlyList<SyncSnapshotDto>>` | `PROPFIND Depth:1`，按文件名时间戳倒序 |
| `DownloadAsync` | 地址、账号、应用密码、快照名、兜底目录、`CancellationToken` | `IResultModel<SyncRestoreResultDto>` | `GET` → 校验 → 本机兜底副本 → 原子覆盖 → 要求重启 |
| `DeleteAsync` | 地址、账号、应用密码、快照名、`CancellationToken` | `IResultModel<bool>` | 删除单条；404 视为成功 |

`SyncSnapshotDto`：`Name`、`UploadedAt`、`SizeBytes`。
`SyncRestoreResultDto`：`RequiresRestart`、`LocalFallbackPath`。

## 5. 兼容约束

- 同步是新增配置面，不改任何既有表结构与既有导出/导入契约（CON-T063 不受影响）。
- 快照文件不带独立 schema 版本字段：库内 `schema_migrations` 最大版本即数据版本，恢复前与当前 `DatabaseInitializer.CurrentSchemaVersion` 比较，快照版本更高时拒绝。

## 变更记录

| 日期 | 变更 |
| --- | --- |
| 2026-12-11 | 初稿（T145 阶段 0） |
