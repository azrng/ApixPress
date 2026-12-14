---
doc_id: CON-T147
doc_type: contract
module: ui
status: superseded
last_updated: 2026-12-14
requirement_doc: ../../requirements/ui/custom-background.md
design_doc: ../../design/ui/custom-background.md
---

# 自定义背景设置契约

本契约扩展既有 [应用外观设置契约](app-skins.md)，字段与默认值以 [AppShellSettingsDto](../../../src/ApixPress.Core/Models/DTOs/AppShellSettingsDto.cs) 为事实来源。标识解析、文件范围和内容校验以 [BackgroundImageStore](../../../src/ApixPress.App/Services/Implementations/BackgroundImageStore.cs) 为准；保存与回退行为见 [需求](../../requirements/ui/custom-background.md)。

固定标识为 `preset:deepseek`、`preset:gpt`、`preset:claude`、`preset:gemini`、`preset:doubao`、`preset:qwen`。DeepSeek 的标识兼容既有设置。

本机设置字段 `BackgroundOnAdditionalPages` 缺省为 `false`。启用且图片成功加载时，首页、项目起始页和请求历史（含列表和详情）共用该背景。
