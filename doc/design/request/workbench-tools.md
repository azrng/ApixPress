---
doc_id: DES-T161
doc_type: design
module: request
status: approved
last_updated: 2026-12-12
requirement_doc: ../../requirements/request/workbench-tools.md
contract_doc: ../../contracts/request/workbench-tools.md
---

# 工作台增强与通知入口精简

## 需求追溯与契约

按 [REQ-T161](../../requirements/request/workbench-tools.md) 01 至 13 顺序推进。工作台、项目接口树、环境管理、用例、历史和交付共用一份[增量契约 CON-T161](../../contracts/request/workbench-tools.md)。沿用[认证 CON-T149](../../contracts/request/request-auth.md)、[交付 CON-T077](../../contracts/project-data/request-case-delivery.md)及[响应阶段 DES-T134](workbench-response-stages.md)。保留更新提醒与关于页的原有能力。

## 技术设计

2026-12-12 以 [App 工程](../../../src/ApixPress.App/ApixPress.App.csproj)为准，使用 .NET 11、Avalonia 12.2.1、AvaloniaEdit 12.0.0、Semi.Avalonia 12.1.0.2、Ursa 2.3.2。设计系统文件头的版本滞后，沿用已定制的颜色、间距与字体，不升级依赖或改变主题。界面选择在正式工程内更新现有页面，使用接口注入的模拟数据预览。确认前不接入真实网络、存储或剪贴板。

### 01 至 03　响应字段与请求设置

1. 工作台复用 ResponseBodyEditor，历史详情的只读正文复用同一交互。右键从文本坐标取偏移，键盘菜单用光标位置。对当前可见的完整 JSON 在首次调用时用 System.Text.Json 定位节点，按 UTF-8 字节与编辑器 UTF-16 偏移转换，涵盖中文和表情。键名映射到对应值，空白、分隔符不猜测节点。路径以 $ 开始，普通键用点号，特殊键用转义后的方括号，数组带下标，例如 `$.items[0]['a.b']`。复制走既有 IClipboardService。锁定标签、响应版本及显示模式，内容变化时舍弃旧结果。
2. 复用同一节点，保存前展示当前项目及目标环境，默认取属性名，数组项手填。按现有环境规则拒绝空名和保留键 baseUrl，新建或确认覆盖后事务写入，保留已有启用状态。成功刷新当前项目变量与提示，失败保留弹窗。历史请求的原环境与当前环境不同时明确显示差异。只把用户选择的值写入目标环境，日志和提示不显示明文。
3. RequestConfigTabViewModel 管理单请求设置，保存、复制、撤销、重新加载和继续请求传递同一快照。RequestExecutionService 先解析变量和认证，再按设置编码结构化参数，复用原客户端缓存中最终重定向开关。API Key 禁用自动跳转时说明原因。保留编码模式避免 %2F 变为 %252F，原始 &、#、/ 等仍按参数边界转义。地址栏已有 URL、表单编码和代理保持原口径。统一发送预览、复制实际 cURL 与代码生成的参数处理。

### 04 至 06　接口树与历史

4. 按项目保留会话内筛选状态。先从现有用例摘要按父接口分组，计算数量，再按方法、关键词、有无用例过滤接口和空目录。清除筛选恢复原展开状态。快捷请求和历史列表不受影响。
5. 发送时从发起标签捕获归属，终态只写一条历史。已保存接口及其子用例共用接口范围。对旧历史仅回填可证实的唯一归属。按执行时间与 ID 倒序只取最近 3 条，复用选中详情与继续请求命令，项目历史仍可分页查看更早记录。打开接口历史时保留编辑草稿，返回恢复焦点。切换项目、接口或关闭抽屉取消旧加载，丢弃迟到结果。新建未保存接口不按路径搜索冒充关联历史。
6. 树中接口和用例用不同节点类型。首次加载用例默认折叠，点击箭头或键盘左右键切换展开。方法和数量占独立列，名称单行省略，悬停显示全名。数量按钮阻止点击冒泡。树内展开用已有摘要，选择时才读详情，沿用抽屉加载与未保存保护。保存、复制、重命名或删除统一刷新目录、筛选数量、展开项和抽屉。删除最后一项时清除已失效的子选中态。

### 07 至 09　正文与变量

7. 仅 Raw JSON 启用识别。扫描字符串、转义、行注释与块注释，将注释替换为空白并保留换行，避免合并相邻字符。去注释后按既有规则替换变量，校验带注释请求的最终 JSON。无注释请求保留原有调试能力。发送、实际请求与生成代码共用清理规则，避免实际请求重新从含注释的原稿拼装。解析错误保留草稿和上次响应。
   - Binary 文件路径与文本草稿在同一请求内分开保留。加载其他请求或重置时清空未激活草稿。选择器只保留一层选中背景，文件行左侧为文件名和大小或错误，右侧为更换和移除，空态显示「未选择文件」与选择按钮。
8. ResponseSectionViewModel 持有原文和当前显示模式，沿用格式化取消机制与大小限制。原文显示实际捕获的解码文本，截断时明确标注预览范围。HTML 预览仅对完整 HTML 响应可用。按白名单把标题、段落、列表、预格式文本和简单表格转为 Avalonia 静态控件，丢弃属性、脚本、样式、表单、嵌入内容和外部引用。禁止浏览器执行、打开链接或解析为 XAML。限制嵌套和渲染量，失败回到原文。查找及普通复制跟随文本视图，HTML 预览标为只读，提供复制原文。
   - 按 Content-Disposition、媒体类型和可解码内容识别文件，隐藏文本搜索和复制正文。常见位图等比显示，限制输入大小、尺寸与像素总量。SVG、PDF、ZIP、未知文件或无法解码的图片仅展示文件信息，禁止自动打开。HEAD 和无正文响应不显示保存按钮。
   - T164 已按[文件响应设计](workbench-response-stages.md)调整 RequestExecutionService 丢弃二进制正文的分支，按限额流式读取到临时文件。文件名取安全的叶名称，优先使用 filename*，预览和另存为共用本次内容。达到限制、失败或取消时清理未完成内容，换响应或关闭标签时释放资源。历史仅显示元信息，不保存二进制文件。
9. 从编辑器悬停偏移或键盘光标检测完整变量标记，复用发送时环境解析顺序。展示环境、来源和固定长度遮罩，禁用或缺失时显示原因。不把值复制进提示控件或无障碍名称。环境、草稿、活动标签变化时关闭提示。

### 10 至 12　用例信息、说明与方法

10. 用例保存对话框复用现有 Description 并取消保存时固定文案覆盖，分类独立于标签。最近结果按项目批量取历史摘要，按时间和记录编号倒序选取，避免逐行查库。显示最近一次从该用例发出的结果，与当前草稿可能不同。清理历史后回退至下一条或显示暂无记录，另存副本不继承运行记录。
11. 现有 Query、Header 已有说明输入框。补齐 RequestConfigTabViewModel 的 ToKeyValue 和 ToParameterItem、快照克隆、批量编辑、导入、备份和交付映射。按行身份保留说明，批量修改重名参数时按同名出现次序匹配。说明编辑触发未保存标记。生成 HTTP 内容只读启用的名称和值。
12. ProjectRequestEditorViewModel 已列出 PATCH。沿用现有方法列表，补充 HEAD 与 OPTIONS，核查 cURL、OpenAPI、Postman、样式和各生成器。HEAD 不等待不存在的响应体，保留响应头中声明的长度。OPTIONS 允许正常展示响应正文和 Allow 头。新方法复用主题资源。

### 13　标题栏更新提示

13. MainWindowTitleBarView 的设置按钮复用 NotificationDot。更新下载失败或更新已就绪时显示提示点及对应的悬浮提示，设置仍打开原入口。去掉通知中心入口和浮层，保留独立的弹出提醒。后续实现与并行任务 T162 的启动检查逻辑衔接，不恢复旧开关。

```text
项目与请求标签                         [刷新] [设置•]  [最小化] [最大化] [关闭]
正常状态无圆点        更新已就绪 / 下载失败 → 设置 → 关于
```

## 界面原型输入

下列为阶段 0 线框，路径均相对 [Views/Controls](../../../src/ApixPress.App/Views/Controls/)。2026-12-12 已确认设计，阶段 1 交互预览待评审。

在 Debug 构建中使用 `--appearance-preview classic-dark --workbench-tools` 打开[预览窗口](../../../src/ApixPress.App/Views/Preview/WorkbenchPreviewWindow.axaml)。底部可切换 JSON、HTML、空数据、操作失败、截断、图片、PDF、ZIP 和版本提醒状态。选择 Binary 后可模拟选文件，使用「操作失败」场景选文件可查看文件缺失。通过 [FakeWorkbenchToolsService](../../../src/ApixPress.App/Views/Preview/FakeWorkbenchToolsService.cs) 提供模拟接口、字段和历史。仅演示固定样本，不执行请求、剪贴板写入、持久化或更新安装。

- 工作台和接口树沿用现有页面。新增 ResponseToolsView、ResponseVariableDialogView、RequestOptionsView 和 InterfaceFilterView 供预览。
- InterfaceHistoryView、CaseDetailsView 和 CaseMetadataView 展示抽屉及表单。历史详情中的响应交互由接口历史示范，正式用例抽屉与项目历史页尚未接入。
- 预览中的图片来自应用资源，「另存为」仅模拟反馈。独立的 [TestApi](../../../tools/ApixPress.TestApi/README.md) 提供 /image/png、/files/pdf 和 /files/zip 供正式请求联调。
- 顶栏在预览窗口展示移除铃铛后的设置提示点。正式主窗口和更新服务保持原状。

### HTTP 接口与快捷请求

HttpInterfaceWorkbenchView、QuickRequestWorkbenchView、HttpRequestUrlRowView、HttpInterfaceQueryTabView、HttpInterfaceHeadersTabView、HttpInterfaceBodyTabView。接口历史仅在 HTTP 接口显示。

```text
[调试] [文档预览]   获取详情               [历史]
[方法 v] [地址 {{host}}/items]   [发送] [保存] [保存用例]
Params  Query  Body  Headers  Auth  设置
Query    [启用] [名称] [值] [说明]
Body     Binary   [文件名 / 大小或文件不可用]    [更换文件] [移除]
Body     JSON   // 仅本地保留       [错误定位]
设置     重定向 [跟随应用 v]  参数编码 [自动 v]
悬停     {{host}}  测试环境 · 环境变量 · ••••••
----------------------------------------------------
文件响应   联调报告.pdf    application/pdf · 602 B    [另存为…]
图片响应   文件信息 + 等比预览                       [另存为…]
响应   200   25 ms    [格式化] [原始文本] [HTML 预览]
{"items":[{"id":42}]}     ┌ 复制字段路径
                         ├ 复制字段值
                         └ 保存为环境变量…
未发送 / 读取中 / 正在格式化 / 已截断 / 加载失败 [重试]
```

### 保存环境变量

沿用 EnvironmentManagerView 的变量校验与项目弹窗样式。

```text
保存为环境变量                          [关闭]
项目 A  →  测试环境       来源 $.items[0].id
变量名 [itemId       ]    值 ••••••
环境变量可能随项目导出
[重名需确认覆盖 / 环境已切换 / 保存失败]
                        [取消] [保存 / 保存中]
```

### 接口树、接口历史和历史详情

ProjectWorkspaceSidebarView、RequestHistoryDetailView。详情正文复用工作台的模式切换与右键菜单。

```text
[搜索接口] [筛选]        | 接口历史 · 最近 3 条     [返回]
[方法 v] [有无用例 v]    | 时间↓  环境  状态  耗时
v 用户目录               | 10:04  测试  200  25 ms
  > GET 获取详情… [2]    | [查看详情] [继续请求]
  展开后                 | 历史文件仅显示文件信息
    · 正常       200     | Body  Headers  实际请求
    · 缺参       400     | [格式化] [原始文本] [HTML 预览]
无匹配 [清除筛选]        | 加载中 / 暂无记录 / 加载失败 [重试]
```

### 用例抽屉与保存对话框

UseCasesDrawerView、HttpCaseSaveDialogView。

```text
请求用例    [保存当前请求] | 保存用例
正常 · 正向               | 名称 [            ]
备注 · 最近 10:04 200 25ms | 分类 [未分类     v]
[加载] [复制] [删除]       | 备注 [            ]
加载中 / 暂无用例 / 重试  | [错误提示] [取消] [保存 / 保存中]
```

## 交互、异常与验证

- 右键或 Shift+F10 打开字段菜单，方向键导航，Enter 执行，Esc 关闭并归还焦点。树的左右键展开折叠。对话框保存期间防重复点击。复制失败提示重试，变量冲突需重新核对。
- 测试覆盖嵌套数组、特殊键、转义、中文、格式切换、截断、环境并发切换、编码和重定向、JSON 注释、恶意 HTML 静态化、方法和说明往返。用临时 SQLite 验证老库升级、跨项目同 URL、四条历史取最近三条、清理后最近结果与交付映射。
- 使用隔离数据和本地测试服务核对实际请求、状态码、取消、认证脱敏，运行解决方案构建与测试。手动走查两种工作台、历史详情、接口树和各弹窗的键盘、窄窗口与明暗主题。
