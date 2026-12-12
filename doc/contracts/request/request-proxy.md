---
doc_id: CON-T151
doc_type: contract
module: request
status: approved
last_updated: 2026-12-12
requirement_doc: ../../requirements/request/request-proxy.md
design_doc: ../../design/request/request-proxy.md
---

# 网络代理配置

| 设置字段 | 默认值 | 取值 |
| --- | --- | --- |
| `RequestProxyMode` | `system` | `system` 跟随系统、`direct` 直连、`manual` 手动 |
| `RequestProxyAddress` | 空字符串 | 手动模式要求有效的 `http://主机:端口` 或 `socks5://主机:端口`，地址中禁止嵌入用户名和密码 |
| `RequestProxyBypassLocal` | `true` | 手动模式下绕过回环地址与单段 DNS 主机名 |

旧配置缺少字段时采用默认值。无效的手动代理地址须修正并重新保存，运行时拒绝用无效配置发送。
