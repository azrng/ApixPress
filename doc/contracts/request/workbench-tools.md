---
doc_id: CON-T161
doc_type: contract
module: request
status: draft
last_updated: 2026-12-12
requirement_doc: ../../requirements/request/workbench-tools.md
design_doc: ../../design/request/workbench-tools.md
---

# 工作台增强契约草案

下表为拟议增量。落地后以 [Core 模型](../../../src/ApixPress.Core/Models/)、[服务接口](../../../src/ApixPress.Core/Services/Interfaces/)和[迁移](../../../src/ApixPress.App/Data/Migrations/)为准。

## 持久化与传递

| 位置 | 拟议字段或既有字段 | 兼容与校验 |
| --- | --- | --- |
| RequestSnapshotDto | FollowRedirects，布尔可空 | 缺省或 null 继承，true 请求跟随，false 关闭。认证限制见 [CON-T149](request-auth.md)。 |
| RequestSnapshotDto | PreserveParameterEscapes，布尔 | 缺省 false。true 只保留合法的百分号加两位十六进制转义。其余字符仍按所在位置编码，禁止把参数值当作 URL 片段拼接。 |
| RequestKeyValueDto | Description，字符串 | 缺失或 null 读为空串。仅 Query、Header 使用，按行保存，与名称是否重复无关。 |
| RequestSnapshotDto | BodyContent、Method，沿用 | 保存当前模式的正文，JSON 保留编辑原文，Binary 仅存所选文件路径。非活动草稿只留在当前编辑会话。请求方法统一大写，选择器支持 GET、POST、PUT、DELETE、PATCH、HEAD、OPTIONS，不改变其他自定义方法既有策略。 |
| RequestCaseDto、RequestCaseEntity | Description 沿用作 HTTP 用例备注，新增 Category 字符串 | 仅 HTTP 用例采用分类。空串为未分类，positive、negative、boundary、other 分别为正向、反向、边界、其他。读取未知值保留原值并显示未识别，编辑分类时验证。保留旧备注和独立的接口说明、标签。 |
| request_cases | 新增 category，TEXT，默认空串 | 同步摘要和详情。普通接口、快捷请求不展示分类。 |
| request_history、RequestHistoryEntity、RequestHistoryItemDto | 新增 interface_id、case_id，对应 InterfaceId、CaseId，可空文本 | 本项目已保存的接口与其下用例的本地 ID。无归属或无法核实时为空，禁止仅凭 URL、名称或方法关联。按项目、归属、时间、记录 ID 建索引。 |

- [CON-T077 用例交付](../project-data/request-case-delivery.md)和项目备份的接口、用例映射携带请求选项、参数说明、备注与分类。新增字段均可缺省，读旧包维持原语义。用例交付不包含历史、本地关联 ID、环境变量悬浮提示或运行结果。完整备份包含历史时随目标 ID 重映射，无法确认的关联置空。
- 文件响应只向历史传递文件名、媒体类型与大小。临时内容的句柄、路径与二进制数据均不写入项目历史、日志与备份。仅本次响应完整且尚可访问时支持另存为，保存取消不重发。
- 不持久化新的一份格式化正文。原文使用 ResponseSnapshotDto.Content，遵循 IsContentTruncated 和 IsBodyPreviewAvailable。ActualRequestSnapshotDto 只记录按发送规则处理后的内容，继续沿用认证脱敏。

## 服务及仓储变更范围

| 入口 | 拟议输入增量和输出 |
| --- | --- |
| 历史 AddAsync | 追加可空 interfaceId、caseId，默认均空。写入前验证项目、接口及父子关系。父资源已删除时仍保存请求历史，移除失效关联。返回既有结果类型。 |
| 历史服务与仓储 GetHistoryPageAsync | 追加可空 interfaceId，缺省维持项目历史。按接口查询时先限定项目和接口（含子用例），再按时间、ID 倒序取前 3 条，不搜全表再按 URL 过滤，不清理其余项目历史。返回现有页和摘要类型。 |
| 历史服务与仓储 GetLatestCaseRunsAsync | 输入 projectId、用例 ID 集合与取消令牌。返回按用例 ID 索引的最新一条有效历史摘要，包含时间、状态码、耗时、是否失败，不载入正文。空集合返回空映射。 |
| 环境变量写入 | 拟增 SaveResponseVariableAsync，输入 projectId、environmentId、key、value、用户确认时的原记录（新增时为空）及取消令牌。事务内核验激活环境、同名记录与原值未变，只写目标变量，沿用 IResultModel&lt;EnvironmentVariableDto&gt;。冲突返回明确失败，消息不带值。 |

接口关联不复用导入端点键。旧历史仅在同一项目的已有稳定标识可唯一匹配时回填；无法识别的记录保留。最近运行排除主动取消，已收到响应但读取失败按传输失败显示。分类与关联的 SQLite 增量迁移必须能从旧库升级并重复启动，失败回滚。
