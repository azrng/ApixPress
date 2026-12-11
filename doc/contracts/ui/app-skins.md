---
doc_id: CON-T146
doc_type: contract
module: ui
status: superseded
last_updated: 2026-12-11
requirement_doc: ../../requirements/ui/app-skins.md
design_doc: ../../design/ui/app-skins.md
---

# 应用外观设置契约

应用外观设置已落地，最终字段定义见 [AppShellSettingsDto](../../../src/ApixPress.Core/Models/DTOs/AppShellSettingsDto.cs)。皮肤和强调色的取值解析见 [AppSkins](../../../src/ApixPress.App/Theming/AppSkins.cs) 与 [AppAppearanceSettingsViewModel](../../../src/ApixPress.App/ViewModels/AppAppearanceSettingsViewModel.cs)。持久化和缓存复制由 [AppShellSettingsService](../../../src/ApixPress.App/Services/Implementations/AppShellSettingsService.cs) 实现。

原契约草案已由代码取代；兼容与交互要求见 [REQ-T146](../../requirements/ui/app-skins.md)。
