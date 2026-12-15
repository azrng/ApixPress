---
doc_id: CON-T063
doc_type: contract
module: project-data
status: implemented
last_updated: 2026-12-12
design_doc: ../design/project-data-export.md
requirement_doc: ../requirements/project-data-export.md
---

# 项目数据导出契约草案

本文件只登记契约边界和稳定引用，不复制完整字段结构。最终字段以代码中的 DTO 和接口为准。

## 已有契约

| 契约 | 最终事实来源 | 本次使用范围 |
| --- | --- | --- |
| `IProjectDataExportService` | `src/ApixPress.Core/Services/Interfaces/IProjectDataExportService.cs` | 备份导出、现有备份预览与导入入口 |
| `ProjectDataExportRequestDto` | `src/ApixPress.Core/Models/DTOs/ProjectDataExportRequestDto.cs` | 当前项目标识、项目元信息、目标路径、格式与范围 |
| `ProjectDataExportPackageDto` | `src/ApixPress.Core/Models/DTOs/ProjectDataExportPackageDto.cs` | 现有 ApixPress 备份包结构和版本兼容入口 |
| `RequestCaseDto` / `RequestSnapshotDto` | `src/ApixPress.Core/Models/DTOs/RequestCaseDto.cs`、`src/ApixPress.Core/Models/DTOs/RequestSnapshotDto.cs` | 接口、目录、请求用例和请求快照 |
| `ApiDocumentDto` / `ApiEndpointDto` | `src/ApixPress.Core/Models/DTOs/ApiDocumentDto.cs`、`src/ApixPress.Core/Models/DTOs/ApiEndpointDto.cs` | 导入文档、接口目录和接口定义来源 |
| `ProjectEnvironmentDto` / `EnvironmentVariableDto` | `src/ApixPress.Core/Models/DTOs/ProjectEnvironmentDto.cs`、`src/ApixPress.Core/Models/DTOs/EnvironmentVariableDto.cs` | 环境变量范围 |
| `RequestHistoryItemDto` | `src/ApixPress.Core/Services/Interfaces/RequestHistoryItemDto.cs` | 请求历史范围 |

## 阶段 0 草案（已落地）

以下边界已按草案落地，最终事实来源为代码：

- `ProjectDataExportFormat` / `ProjectDataExportFormats`：`backup`、`html`、`markdown` 枚举与 token 转换（`src/ApixPress.Core/Models/DTOs/ProjectDataExportFormat.cs`）。
- 备份四项范围：`ProjectDataExportRequestDto.IncludeInterfaces / IncludeRequestCases / IncludeEnvironments / IncludeRequestHistory`。
- `ProjectDataExportSettingsDto`：项目级导出偏好（格式、四项范围、最近输出目录），持久化于 `project_export_settings` 表（迁移 008）。
- 渲染器：`IProjectDataHtmlRenderer`（单个自包含 HTML）、`IProjectDataMarkdownRenderer`（`README.md` 索引 + 每目录一个 `.md` 的文件计划），输入均为 `ProjectDataDocumentModelDto`。
- `ProjectDataExportResultDto`：`OutputPath`（文件或目录）、`Format`、各范围计数与 `FileCount`。

## 兼容约束

- 预览和导入均要求包内显式提供 `SchemaVersion`，其值匹配 `ProjectDataExportPackageDto.CurrentSchemaVersion`。包须有来源项目 ID 和至少一个接口，每条接口与用例须有唯一 ID、名称及请求快照，用例的 `ParentId` 必须指向包内接口。
- 跨项目恢复用例时生成目标主键，重复导入按目标项目内的来源项目与来源用例 ID 更新。接口、参数和用例与文档共用一次事务，失败或提交前取消均回滚。
- 请求快照的 `FormFields` 保留禁用行与文件引用，文件内容不写入包内。旧快照缺少此字段时仍兼容 `BodyContent`。
- 旧备份缺少新增范围数据时按空集合兼容，不因反序列化缺字段失败。
- HTML/Markdown 是发布文档，不作为可导入备份格式；不新增对应导入契约。

## 冲突处理

`ImportPackageAsync`、`ImportFromFileAsync` 和 `ImportFromUrlAsync` 的 `skipExisting` 默认关闭，沿用覆盖逻辑。开启时按预览使用的请求方法与路径匹配已有接口，只写入新接口和对应的参数、用例。所有接口均跳过时返回成功且 `ApiDocumentDto.ImportSkipped` 为真，此时没有新文档 ID，调用方不更新环境地址。
