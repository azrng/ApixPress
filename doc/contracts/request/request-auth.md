---
doc_id: CON-T149
doc_type: contract
module: request
status: superseded
last_updated: 2026-12-12
design_doc: ../../design/request/request-auth.md
requirement_doc: ../../requirements/request/request-auth.md
---

# 请求级认证快照契约

## 代码来源

- 可保存配置见 [RequestSnapshotDto](../../../src/ApixPress.Core/Models/DTOs/RequestSnapshotDto.cs) 和 [RequestAuthDto](../../../src/ApixPress.Core/Models/DTOs/RequestAuthDto.cs)。
- 发送时使用 [RequestAuthExecutionContext](../../../src/ApixPress.Core/Services/Interfaces/RequestAuthExecutionContext.cs) 提供当前项目根配置和临时凭据。
- 实际请求展示见 [ActualRequestSnapshotDto](../../../src/ApixPress.Core/Models/DTOs/ActualRequestSnapshotDto.cs)，认证方式和位置的校验见 [RequestAuthResolver](../../../src/ApixPress.App/Services/Implementations/RequestAuthResolver.cs)。

## 变更记录

- 2026-12-11 确认草案。
- 2026-12-12 契约由代码接管。旧快照按工作台入口推导默认认证方式。历史仍使用可保存配置重发，实际请求保存脱敏后的 URL 和请求头，并标识认证来源。
