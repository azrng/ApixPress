---
doc_id: REQ-T155
doc_type: requirement
module: request
status: approved
last_updated: 2026-12-26
related_docs:
  design: ../../design/request/curl-paste.md
  request_fidelity: request-fidelity.md
  index: ../index.md
---

# 在地址栏粘贴 cURL

在快捷请求或 HTTP 接口调试的地址栏粘贴单条 cURL 命令时，自动填入请求方法、HTTP 地址、请求头和内联正文。普通地址仍可直接粘贴。导入结果是待编辑的草稿，由用户检查后主动发送或保存。

- 空白快捷请求直接填入。已有请求、草稿或响应时，在新快捷请求标签打开导入结果。
- 支持用户给出的单引号、多行续行、中文 JSON、常见聊天转义和 `{{变量}}`。已有的查询字符串、同名请求头和正文内容须保留。
- 支持常用的地址、方法、请求头和内联数据参数。支持 `--globoff` 和 `-g`，粘贴时按单个地址保留方括号和花括号。请求跟随重定向按应用设置执行，命令带有 `--location` 时须让用户知道这一点。
- `-H "X-Note;"` 导入为已启用且值为空的请求头。`-H "X-Note:"` 表示移除请求头，工作台仍提示不支持该操作。
- 命令无效、包含多个请求或含无法表示的选项时，显示具体原因，当前编辑内容保留。命令始终作为文本解析，粘贴本身无发送、文件读取或持久化副作用。

## 验收

粘贴用户示例后显示 `POST http://127.0.0.1/groups`，Headers 保留三项及 `{{User-Agent}}`、`{{token}}`，Body 以 JSON 显示中文内容。在有未保存草稿或已有响应的标签操作时，切回原标签可看到原来的内容。粘贴普通 URL、解析失败、粘贴成功的三条路径都可从键盘操作。
