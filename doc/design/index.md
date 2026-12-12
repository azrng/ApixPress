---
doc_id: DES-INDEX
doc_type: index
module: project-data
status: draft
last_updated: 2026-10-14
---

# 设计索引

| 编号 | 功能 | 状态 | 文档 | 需求 | 契约 |
| --- | --- | --- | --- | --- | --- |
| DES-ARCH | 架构总览（2026-11-08 归档重组入口） | approved | [architecture.md](architecture.md) | [REQ-001](../requirements/baseline.md) | - |
| DES-005 | 多项目与多环境扩展（已实施） | approved | [project-workspace.md](project-workspace.md) | - | - |
| DES-006 | 首页主窗口与项目 Tab 化（已实施） | approved | [main-window-tabs.md](main-window-tabs.md) | [REQ-002](../requirements/shell/workbench-tabs.md) | - |
| DES-007 | 关于页检查更新与发布链路 | approved | [update-and-release.md](update-and-release.md) | - | - |
| DES-008 | 请求调用保真与多文件上传 | approved | [request-fidelity.md](request-fidelity.md) | [REQ-003](../requirements/request/request-fidelity.md) | - |
| DES-T149 | 请求级认证 | approved | [request/request-auth.md](request/request-auth.md) | [REQ-T149](../requirements/request/request-auth.md) | [CON-T149](../contracts/request/request-auth.md) |
| DES-T151 | 请求网络代理 | approved | [request/request-proxy.md](request/request-proxy.md) | [REQ-T151](../requirements/request/request-proxy.md) | [CON-T151](../contracts/request/request-proxy.md) |
| DES-T155 | 地址栏粘贴 cURL | approved | [request/curl-paste.md](request/curl-paste.md) | [REQ-T155](../requirements/request/curl-paste.md) | - |
| DES-T161 | 工作台增强与通知入口精简 | approved | [request/workbench-tools.md](request/workbench-tools.md) | [REQ-T161](../requirements/request/workbench-tools.md) | [CON-T161](../contracts/request/workbench-tools.md) |
| DES-T089 | UI 整体视觉统一 | draft | [ui/overall-ui-refresh.md](ui/overall-ui-refresh.md) | [REQ-T089](../requirements/ui/overall-ui-refresh.md) | - |
| DES-T088 | 整体 UI 视觉重设计 | draft | [ui/overall-redesign.md](ui/overall-redesign.md) | [REQ-T088](../requirements/ui/overall-redesign.md) | - |
| DES-T146 | 应用皮肤切换 | approved | [ui/app-skins.md](ui/app-skins.md) | [REQ-T146](../requirements/ui/app-skins.md) | [CON-T146](../contracts/ui/app-skins.md) |
| DES-T147 | 自定义工作台背景 | approved | [ui/custom-background.md](ui/custom-background.md) | [REQ-T147](../requirements/ui/custom-background.md) | [CON-T147](../contracts/ui/custom-background.md) |
| DES-T063 | 项目数据导出 | in-review | [project-data-export.md](project-data-export.md) | [REQ-T063](../requirements/project-data-export.md) | [CON-T063](../contracts/project-data-export.md) |
| DES-T077 | 请求用例交付 | implemented | [project-data/request-case-delivery.md](project-data/request-case-delivery.md) | [REQ-T077](../requirements/project-data/request-case-delivery.md) | [CON-T077](../contracts/project-data/request-case-delivery.md) |
| DES-T142 | 反馈问题（诊断报告） | implemented | [feedback-report.md](feedback-report.md) | - | - |
| DES-T145 | WebDAV 云同步 | in-review | [sync/webdav-sync.md](sync/webdav-sync.md) | [REQ-T145](../requirements/sync/webdav-sync.md) | [CON-T145](../contracts/sync/webdav-sync.md)（草案） |

> 历史单文件设计文档（622 行）于 2026-11-08 归档至 [archive/design-doc-v1.md](archive/design-doc-v1.md)，含勘误表。
> `doc/design/prototype/` 下 HTML 原型（01–15 及 http-workbench 验证工程）于 2026-12-10 经用户确认废弃删除；全部页面基线转为正式工程内沉淀型页面（`src/ApixPress.App/Views/Controls/`，如工作台 `HttpInterfaceWorkbenchView.axaml`、`QuickRequestWorkbenchView.axaml`、起始页 `WorkspaceLandingView.axaml`、导入 `ProjectImportDialogView.axaml`、历史 `ProjectWorkspaceSidebarView.axaml` + `RequestHistoryDetailView.axaml`、环境 `EnvironmentManagerView.axaml`、首页 `MainWindowHomeView.axaml`），后续界面变更按 ui-AGENTS.md「原型设计与确认」沉淀型口径走确认门控。
