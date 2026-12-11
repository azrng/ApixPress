---
doc_id: REQ-T151
doc_type: requirement
module: request
status: approved
last_updated: 2026-12-12
---

# 调试请求的网络代理

在「设置 → 通用 → 请求行为」选择跟随系统、直连或手动代理。默认跟随系统。手动模式接受 HTTP 和 SOCKS5 地址，可绕过回环地址和单段本地主机名。

用户可用当前表单向指定 HTTP 或 HTTPS 地址测试连接。点击保存后，后续调试请求和 OpenAPI URL 导入使用新设置。代理配置保存在本机，下次启动恢复。

验收时分别验证 HTTP 代理、SOCKS5、绕过本地地址、直连和旧设置加载。测试连接须显示响应状态码，代理要求身份验证时提示 HTTP 407。
