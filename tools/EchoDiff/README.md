# 对拍 · EchoDiff

在本机接收 HTTP 请求，逐项核对同一个接口在不同客户端实际发来的内容。Windows x64 单文件，双击 EchoDiff.exe 运行。自带 .NET 运行时，需要 Microsoft Edge WebView2 Runtime。

## 一分钟上手

1. 首屏有四条内置示例。点击左侧 C#、cURL、PowerShell，看看同一条请求与基准的差异。右上角的「批量对比」会把差异最多的排到最前。
2. 点击顶栏地址即可复制。默认使用 http://127.0.0.1:5286，端口被占时会自动换到可用端口。按 F1 可直接复制两条 PowerShell 测试命令。
3. 在 ApixPress 建一个临时测试环境，将前置 URL 换成顶栏地址。使用相对路径和测试数据。若请求使用绝对 URL，请单独把协议、主机和端口替换成顶栏地址，发送前核对最终目标。
4. 用 ApixPress 发送一次。首条请求自动固定为 A。再运行生成的 cURL、PowerShell、C# 或 wget 示例，检查 B 的差异。程序只接收发往自己的请求，不会转发给原服务。
5. 从「复制报告」取得当前 A/B 的 Markdown 摘要。整批结果可在「批量对比」里复制。两种报告都列字段名和变化类型，省略字段值。批量结果以打开对话框时保留的记录为准。

## 快捷操作

- 单击记录设为 B，Shift 加单击设为 A。也可点上方两张卡片选择，或点击中间的箭头交换。
- 按 / 搜索客户端、时间、方法或路径，Esc 清空搜索。搜索只影响左侧列表。
- 「跟随最新」保持 A 不动，用最新请求更新 B。关闭后可以边收边检查旧记录。
- 「模拟响应」全局设置状态码、延迟和 JSON 正文。可用 401、429、500 或延迟响应复测错误反馈、超时和取消。暂停只停止记录，关闭窗口才会停止服务。
- 取消「只看差异」查看全部对比项。点分组切换地址、查询参数、请求头和正文。

## 判断结果

- 默认保留请求路径与查询串的原始编码，区分重复键和次序。例如 C%2B%2B 和 C++ 的表单式解析结果不同。
- JSON 按字段展开，保留数组顺序和类型，忽略对象成员次序与缩进。数字 20 与字符串 "20" 会显示为修改。重复属性、损坏的 JSON 或超过展开限额的正文按字节指纹核对。
- multipart 按顺序核对各分段的字段名、内容类型、文件名和内容。文件只展示长度与会话指纹。普通表单字段保留原始编码。
- 常规模式忽略 Host、User-Agent、Connection、Accept-Encoding、Content-Length、Transfer-Encoding、Expect、traceparent、tracestate、multipart 随机边界和原始正文排版。严格模式补比这些项，包括原始正文字节。两种模式都在 HTTP 解析后运行，无法验证网络分帧、原始头大小写和不同名头的排列顺序。
- 客户端名称从 User-Agent 推断。无标识时请按时间与编号认领。

## 数据边界

只绑定 IPv4 回环地址，接收 HTTP/1.x，单条正文上限 8 MiB，同时最多处理 8 条请求。超过时可能返回 413 或 503。约 500 KiB 以上的非 multipart 正文按字节核对。记录保留在内存中，最多 100 条，字段较多时会提前淘汰旧记录，优先保留选中的 A 和 B。退出后清空。WebView2 运行时可在本机用户目录写入浏览器配置和缓存。

常见认证头、Cookie、令牌和密码字段会按名称掩码，编号只在本次运行有效。路径、字段名、自定义字段、文本值和上传文件名仍可能包含敏感信息。请只使用测试数据，转发报告前检查字段名。模拟响应对能连接此端口的本机程序可见，请勿填入秘密。

## 从源码构建

用 Windows x64 和 .NET 11 SDK 在 ApixPress 仓库根目录运行。工具与主程序分别启动、独立打包，默认监听 `127.0.0.1:5286`，不读取 ApixPress 的项目数据。

```powershell
dotnet run --project tools/EchoDiff
dotnet publish tools/EchoDiff -c Release -o artifacts/echodiff/publish
```

## 界面回归

在仓库根目录运行下面的命令。测试版本向自己的本机端口发送测试流量，重写 `artifacts/echodiff/smoke` 下的截图和日志，完成后自动退出。通过时日志最后一行为 `PASS`。常规构建和发布不包含测试入口。

```powershell
dotnet build tools/EchoDiff -c Smoke
$test = Start-Process -FilePath .\tools\EchoDiff\bin\Smoke\net11.0-windows\win-x64\EchoDiff.exe -WorkingDirectory (Get-Location) -WindowStyle Hidden -PassThru -Wait
Get-Content .\artifacts\echodiff\smoke\run.log -Encoding utf8
if ($test.ExitCode -ne 0) { throw "EchoDiff 回归失败" }
```
