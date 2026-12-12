---
doc_id: DES-T155
doc_type: design
module: request
status: approved
last_updated: 2026-12-12
related_docs:
  requirement: ../../requirements/request/curl-paste.md
  request_fidelity: ../request-fidelity.md
---

# 粘贴 cURL 的工作台交互

## 需求追溯

依据 [REQ-T155](../../requirements/request/curl-paste.md)，在快捷请求与 HTTP 接口调试共用的地址栏识别单条命令。覆盖 HTTP(S) 地址、方法、重复 Header 和内联正文。文件参数、多个请求、命令组合和无法在现有请求工作台表达的传输选项走错误提示。

## 契约与技术设计

结果复用现有 `RequestSnapshotDto` 和草稿编辑器，使用现有状态提示传达结果。Avalonia 12.2.1 的地址栏在剪贴板文本被单行输入处理前判断命令。普通输入走原生粘贴。解析器处理引号、转义及跨行续行，输出一个已通过校验的快照。快捷请求标签只在空白、可编辑且空闲时复用。当前请求发送中时打开新草稿，响应继续写入原标签。工作台依旧由明确的发送操作启动请求。

识别 `curl` / `curl.exe`、位置地址或 `--url`、`-X` / `--request`、`-H` / `--header` 及 `-d` / `--data` / `--data-raw` / `--data-binary` / `--data-ascii` 的内联参数。无方法参数时，有正文推断为 POST，否则为 GET。根据 Content-Type 选择正文编辑模式。识别 `--location` 并提示重定向沿用应用设置。仅在识别出聊天转义的位置还原示例中的转义协议、行续接和缩进实体，保留正常的 JSON 反斜杠和变量内容。

## 界面原型

沿用正式工作台的沉淀型界面，复用 [快捷请求和接口调试的地址栏](../../../src/ApixPress.App/Views/Controls/HttpRequestUrlRowView.axaml) 与现有状态提示。

```text
空白快捷请求    方法 [GET]   地址 [                         ]  [发送]
粘贴完成        方法 [POST]  地址 [http://127.0.0.1/groups  ]  [发送]
               Params   Query   Body   Headers (3)   Auth
               Body → JSON，显示粘贴的中文正文
               状态  已导入 cURL，可检查后发送

已有草稿        [原标签]  [新快捷请求]
错误            保留当前表单；状态提示引号错误或不支持的选项
```

## 交互与异常

解析完整成功后才填表。带无效引号、缺少地址、选项值缺失或出现无法支持的语义时，给出可操作的说明。剪贴板等待期间若用户切换标签，结果不得填入其他标签。

用解析测试覆盖用户示例、普通 URL、重复 Header 与内联正文。用 Avalonia 窗口验证两处入口、原有草稿保护以及错误路径。测试使用替身传输，确认粘贴阶段请求发送次数为零。
