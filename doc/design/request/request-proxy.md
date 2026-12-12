---
doc_id: DES-T151
doc_type: design
module: request
status: approved
last_updated: 2026-12-12
requirement_doc: ../../requirements/request/request-proxy.md
contract_doc: ../../contracts/request/request-proxy.md
---

# 请求代理设计

在 [设置页](../../../src/ApixPress.App/Views/Controls/SettingsDialogView.axaml) 的左侧一级入口打开 [网络代理](../../../src/ApixPress.App/Views/Controls/RequestProxySettingsView.axaml)。页面包含代理模式、手动代理地址、本地绕过选项和连接测试。保存使用设置服务基于最新记录的原子更新。测试向用户输入的地址发起一次 GET，12 秒截止，显示收到的状态码或连接失败原因。测试地址仅保留在当前设置界面。

[RequestProxyOptions](../../../src/ApixPress.App/Services/Implementations/RequestProxyOptions.cs) 负责校验与配置 HTTP 处理器。跟随系统时使用 .NET 的默认代理，直连时禁用代理，手动模式按地址与本地绕过选项路由。调试请求将代理选项纳入连接池键，后续请求使用保存的新配置。远程 OpenAPI 下载在读取当前设置后应用同一代理策略，并保留原有导入大小和超时限制。

影响范围为快捷请求、HTTP 接口和用例调试、历史重发、OpenAPI URL 导入。WebDAV 与检查更新由各自的 HTTP 客户端处理。
