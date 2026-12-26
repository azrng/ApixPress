---
doc_id: DES-T149
doc_type: design
module: request
status: approved
last_updated: 2026-12-26
requirement_doc: ../../requirements/request/request-auth.md
contract_doc: ../../contracts/request/request-auth.md
---

# 请求级认证设计

对应 [REQ-T149](../../requirements/request/request-auth.md)。[CON-T149](../../contracts/request/request-auth.md) 已由请求快照 DTO 与执行上下文接管。首期协议和凭据保存范围见需求。

## 视图与原型

使用 Avalonia 沉淀型原型。两套工作台的 URL 行和标签容器已就位，共用一个 Auth 表单，比单独建预览页面更能验证实际宽度、键盘和发送状态。原型阶段通过现有外观预览的模拟数据边界提供认证配置和可切换状态。

在仓库根执行 `dotnet run --project src/ApixPress.App --configuration Debug -- --appearance-preview`。打开「实际工作台」，切换「快捷请求」或「HTTP 接口」，选择 `Auth` 标签。用「演示 Auth」切换根配置、缺少环境变量、Header 冲突和发送中等状态。

| 页面 | 原型路径 | 确认状态 |
| --- | --- | --- |
| HTTP 接口调试与接口用例 | `src/ApixPress.App/Views/Controls/HttpInterfaceWorkbenchView.axaml` | 交互已确认，按反馈补齐背景透明 |
| 快捷请求 | `src/ApixPress.App/Views/Controls/QuickRequestWorkbenchView.axaml` | 交互已确认，按反馈补齐背景透明 |

项目文件于 2026-12-11 核对为 `net11.0`、Avalonia `12.2.1`、Semi.Avalonia `12.1.0.2` 和 Ursa `2.3.2`。视觉沿用 `design-system.yaml` 已定制的 token，组件行为以工作台现有样式与项目实际版本为准。

```text
HTTP 接口调试                         快捷请求
Params  Query  Body  Headers  Auth    Params  Query  Body  Headers  Auth
认证方式  [继承接口根认证    ▾]        认证方式  [无自动认证      ▾]
接口根 · Bearer Token  [查看配置]

选择 API Key 后                        选择 Bearer Token 后
认证方式  [API Key           ▾]        认证方式  [Bearer Token    ▾]
键名      [X-API-Key           ]       Token     [{{access_token}} ] [显隐]
位置      [Header            ▾]                  当前环境缺少变量 access_token
键值      [{{api_key}}         ] [显隐]
```

- 根认证加载中显示「正在读取接口根认证」，加载完成后展示来源和方式。无根认证时显示「接口根未配置认证」。
- Basic 按用户名、密码排列。无自动认证时只保留方式选择。Bearer Token 默认可见，Basic 密码和 API Key 键值默认隐藏。「显示」复选框提供可读名称与键盘焦点。保存当前请求后保留手动隐藏 Token 的选择。临时凭据首次输入时提示保存边界。
- 请求认证失败时切到 Auth 并聚焦首个出错字段。冲突提示指明 Headers、URL、Query 或 Cookie 的对应项。发送中应用现有编辑锁定，取消沿用工作台入口。

## 发送与保存

1. `RequestConfigTabViewModel` 和工作区标签收集可保存配置与临时值。编辑器保存、草稿身份变化、用例复制只处理可保存部分。当前标签内保存后的刷新保留该标签仍在使用的临时值，关闭标签或切换到另一条请求时从编辑状态清除。
2. `ProjectRequestWorkflowViewModel` 取得当前环境，继承请求在发送时按项目读取已保存的接口根配置。`RequestExecutionService` 复用当前变量和 URL 组装逻辑，通过一个认证组装方法完成取值、校验并生成一次性 Header、Query 或 Cookie。预检失败时返回可定位的 Auth 错误，不启动 HTTP 发送，也不写网络执行历史。
3. Basic 完成取值后生成 `Authorization: Basic …`，保留输入中具有语义的空格。Bearer 以 `Bearer` scheme 发送。API Key 的 Query 值使用现有百分号编码，Header 名和值验证后装入请求，Cookie 值按 HTTP Cookie 格式验证并合并进已有 Cookie 行，保留其他 Cookie。
4. 同名判断在最终的有效请求上做。Header 名忽略大小写，Query 按 URL 解码后的键名和 Query 表有效项检查，Cookie 按 Cookie 名匹配，Query 与 Cookie 名区分大小写。继承模式保留手填 `Authorization` 优先语义，显式模式遇同位置冲突返回可修正错误。认证生成的项不回填编辑表格。
5. API Key 的自定义 Header 和显式 Cookie 可随默认 HTTP 跳转发往其他源，Query 也可能出现在服务器返回的跳转地址。首期使用现有 HTTP 客户端工厂的关闭自动跳转选项，为实际注入 API Key 的请求返回首个响应，并在收到 3xx 时提示用户。Bearer、Basic 和无注入请求继续使用现有跳转设置。 [HttpClientHandler 跳转行为](https://learn.microsoft.com/en-us/dotnet/api/system.net.http.httpclienthandler.allowautoredirect?view=net-11.0#remarks)
6. 历史存原始可重发配置和现有环境标识，实际请求副本在离开发送服务前掩码。通过生成项的位置标识脱敏出站 URL、Header、Cookie 及其诊断显示，错误摘要省略明文凭据。代码片段按相同的认证位置生成占位符。响应正文与用户自行填写的通用 Header、Query、Body 继续按现有口径处理，服务器在响应中回显的内容属于响应正文或响应头，超出 Auth 字段脱敏边界。

## 影响面与兼容性

| 入口或模块 | 处理方式 |
| --- | --- |
| 请求工作区、配置页、预览与脏状态 | 两套工作台共用 Auth 表单。改变可保存配置后随请求置脏，掩码切换和纯临时输入按当前标签处理。生成命令使用凭据占位符。 |
| 请求保存和加载 | 接口、快捷请求与用例沿用 `RequestCaseService` 的快照 JSON。保存、另存、复制及导入重建时，逐一核对 `RequestSnapshotDto` 构造和复制位置，保留有效 Auth 配置。旧 JSON 以入口推导默认值。 |
| 环境、接口根和执行 | 复用环境变量及根认证存储，替换发送前把根凭据直接放进可持久化快照的流程。仓储表及根配置持久化格式沿用当前结构。 |
| 历史、项目备份、用例交付 | 历史详情、继续请求、重发走可保存配置与脱敏副本。项目备份及交付包中的快照增量保留 Auth，并同步 JSON 序列化上下文与导入映射。跨项目的继承取目标项目根配置。 |
| OpenAPI 与 Postman | 新导入的旧式快照按入口取得默认值。Postman 既有 Header、Query 导入结果沿用手填字段语义。 |

现有快照使用可选字段扩展，沿用 SQLite 表、包格式版本和当前依赖。存量历史中已经写入的认证头继续按普通 Header 读取。较旧版本忽略新增字段时，请求级自动认证配置无法随之执行，因此往返保留需使用支持 Auth 的版本。

## 验证

- 原型走查两个工作台、五个选项、缺变量和冲突反馈、根配置的加载及空状态、窄布局、键盘焦点、浅色和深色主题。
- 应用测试覆盖旧快照默认值及手写优先、同名冲突、禁用项、环境切换、Basic 编码、Query 转义、Cookie 合并、请求级认证覆盖根配置。用本地 HTTP 测试端点验证认证位置及重定向只发送一次。
- 用接口、快捷请求、用例和历史做保存与加载往返，包括两类导出包和重发。断言 Auth 临时凭据及解析值不出现在生成的日志、实际请求副本、历史和命令中。用环境缺失、取消与发送失败验证编辑状态恢复。

## 原型评审记录

2026-12-12 走查两套工作台的默认方式、五种方式列表、接口根配置的查看与返回、键盘选项切换、变量缺失及 Header 冲突后的字段焦点、凭据显隐、浅色和深色主题。预览窗口约 817 像素宽且打开外观侧栏时，快捷请求 API Key 键值框的下边框仍有裁切，键值显示和显隐操作可用。评审截图在 `artifacts/ui/auth-prototype/`。

最终版本串行全量 585 项通过，`b9a1a27` 干净基线按默认配置全量 585 项通过。最终版本按默认配置的两轮全量测试均通过 584 项，唯一失败的接口搜索测试在 300 毫秒断言时仍读到上一次搜索结果。目录搜索代码和该测试沿用原实现。

用户确认原型交互后，Auth 输入框与下拉框在工作台有背景图时透出背景，使用 Claude 和 Gemini 背景切换验证。认证发送、历史配置及实际请求脱敏已接入。定向测试 24 项通过，含从未打开根配置页、根配置更新、手填 Header 优先、Basic 先取变量再编码、API Key 三种位置及缺变量拦截。最新串行全量 590 项通过。
