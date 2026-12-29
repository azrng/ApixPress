# ApixPress

本地单用户 API 联调桌面工具（Windows x64）：导入 OpenAPI 文档 → 管理接口 → 环境变量 → 发送调试请求 → 保存用例与历史。以「项目」为工作区单元，接口文档、环境、用例和请求历史随项目隔离，数据本地 SQLite 持久化。

## 界面预览

### 请求调试

![ApixPress 快捷请求工作台，展示 HTTP 200、响应耗时和格式化 JSON](doc/screenshots/request-workbench.png)

### 导入 OpenAPI

![ApixPress 导入窗口，已选择 OpenAPI JSON 文件，底部可开始导入](doc/screenshots/import-openapi.png)

## 技术栈

| 项 | 选型 |
| --- | --- |
| 运行时 | .NET 11（`net11.0`） |
| UI | Avalonia 12.2.1 + Semi.Avalonia 12.1.0.2 + Ursa 2.3.2 |
| MVVM | CommunityToolkit.Mvvm 8.4.2 |
| 数据访问 | Microsoft.Data.Sqlite 11.0.0 + Dapper 2.1.89 |
| 编辑器 | Avalonia.AvaloniaEdit（JSON 高亮） |
| 测试 | xUnit |

## 项目结构

```text
src/ApixPress.App      桌面主程序（视图、ViewModel、服务、仓储、SQLite 迁移）
src/ApixPress.Core     与 UI 无关的模型、消息与仓储契约
tests/ApixPress.App.Tests  应用层单元测试
tools/ApixPress.TestApi    本地全格式 HTTP 测试服务器（联调用，端点参考 httpbin）
tools/EchoDiff             对拍，核对 ApixPress 与生成代码实际发出的 HTTP 请求
doc/                   需求、设计、契约与联调手册
tasks/                 任务交接档案
```

## 环境要求

- 开发：.NET 11 SDK（本机 `dotnet --version` 需为 11.x）。
- 运行发布产物：Windows x64 原生 AOT 版免装运行时，直接打开 ApixPress.exe；FW 包需 .NET 11 运行时。
- 仅支持 `win-x64`。

## 快速开始

```powershell
dotnet build ApixPress.slnx          # 构建整个解决方案
dotnet run --project src/ApixPress.App   # 开发态启动主程序
dotnet test tests/ApixPress.App.Tests    # 运行单元测试
```

联调时先启动测试服务器，然后在项目工作台的环境菜单打开「管理环境…」，把前置 URL 设置为 `http://127.0.0.1:5180` 并保存。

```powershell
dotnet run --project tools/ApixPress.TestApi
```

完整回归步骤见 `doc/ApixPress-TestApi-联调测试流程.md`。

验证生成代码时，可独立运行 [EchoDiff 对拍](tools/EchoDiff/README.md)（Windows x64，需 Edge WebView2 Runtime）。在临时环境中把前置 URL 设为窗口顶部的本机地址，先用 ApixPress 发送请求，再运行生成的代码，即可查看差异。工具单独发布。

```powershell
dotnet run --project tools/EchoDiff
```

## 使用说明

### 打包发布

```powershell
.\package.ps1           # 自包含压缩单文件（JIT）：zip 分发约 52MB，冷启动约 3.3s
.\package.ps1 -Aot      # NativeAOT：zip 分发约 33MB，启动约 0.7s，与 CI 默认更新包同形态
```

默认输出 `artifacts/package/win-x64/ApixPress.exe`；`-Aot` 输出 `artifacts/package/win-x64-aot/ApixPress.exe`（两种产物分目录存放，避免覆盖）。可用 `-OutputDirectory`、`-Runtime`、`-Configuration` 覆盖输出目录、运行时与构建配置。更新流程内置在主程序的隐藏更新模式中，无独立更新器程序。

### 配置与数据

- 默认配置 `appsettings.json` 与迁移脚本 `Data/Migrations/001_Initial.sql` 内嵌到程序集；发布目录旁若再放一份 `appsettings.json`，程序先读内嵌默认值再叠加外部文件覆盖，便于按环境调整更新源或本地路径。
- 设置中心「通用 → 外观」提供五套内置皮肤，可即时切换皮肤和强调色，偏好保存在本地并在下次启动时恢复。
- 工作台背景图默认关闭，可在「通用 → 外观」切换七张内置背景，或选择本地 PNG、JPEG、WebP 图片、调节遮罩并恢复纯色。可同时在首页、项目起始页和请求历史详情显示背景；设置与图片副本仅保存在本机。
- 在「设置 → 网络代理」配置调试请求和 OpenAPI URL 导入的代理。支持跟随系统、直连或手动使用 HTTP/SOCKS5 代理，可用指定地址测试连接。
- 数据库目录可在设置中心「存储」分组选择；默认为 `%LOCALAPPDATA%\ApixPress\data`，数据库文件名固定为 `ApixPress.db`。目录设置写在用户数据目录下的 `app-shell-settings.json`，重启后生效。
- 云同步（设置中心「云同步」）：支持坚果云等 WebDAV 网盘的自动备份与手动拉取。整库快照经口令加密（AES-GCM）后上传到网盘 `ApixPress/` 目录，按保留数量自动清理旧快照；拉取覆盖前会先把本机现状上传为回退点，覆盖后需重启应用。备份口令缺失时不会执行任何上传/拉取。
- 崩溃与性能日志：`%LOCALAPPDATA%\ApixPress\logs`。
- 设置中心支持一键清空系统数据（二次确认后删除全部项目、接口、用例、环境配置与请求历史）。

开发验证的临时产物统一放仓库根 `artifacts/`，构建规则已排除该目录，不参与提交。

### 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl+Enter` | 发送当前请求 |
| `Ctrl+S` | 保存当前请求；已保存的快捷请求直接更新，首次保存填写名称 |
| `Ctrl+Shift+S` | 另存为独立副本 |
| `Ctrl+W` | 关闭请求标签 |
| `Ctrl+Shift+T` | 恢复本项目最近关闭的标签（最多 10 项，保留未保存配置与响应，仅当前项目会话） |
| `Ctrl+F` | 聚焦响应正文查找，`Enter` / `Shift+Enter` 跳下一个 / 上一个匹配 |

### 请求能力

- 请求方法 GET/POST/PUT/DELETE；URL 支持路径参数占位符（如 `/api/users/:id`）与 `{{变量}}` 环境变量替换。
- 参数：Query 键值对批量编辑、Path 参数自动提取、Header 常用预设与自定义、Cookie 设置与自动携带。
- `Auth` 页支持继承接口根认证、无自动认证、Bearer Token、Basic Auth 和 API Key。认证字段可引用当前环境变量。
- 请求体：Raw（Text/JSON/XML/HTML）、Form-data（含文件上传）、x-www-form-urlencoded、二进制文件。
- 响应：状态码、耗时、大小、格式化 JSON/XML、响应头、下载文件、网络日志；大响应截断时正文与复制菜单标明当前为预览。
- 多个标签可并发发送，取消只影响当前标签；网络失败同样写入历史并保留请求快照与错误信息。
- 历史搜索覆盖当前项目保留的全部记录。「继续请求」在空白或新标签中打开记录，「重新发送」只发送成功载入的那条历史。
- 响应区的「复制本次请求为 cURL」使用发送时采集的实际地址、请求头和正文。编辑器的「生成代码」使用当前草稿。
- SSL 证书忽略选项（开发环境用）。

## 许可

本软件为非开源软件（源码可见），适用随附的 [LICENSE](LICENSE) 自定义中文许可协议，要点：

- ✅ 允许：个人与商业使用（企业内可任意部署）、修改自用、免费再分发、提供收费技术服务
- ❌ 禁止：售卖（卖副本/授权、捆绑销售、收费下载渠道）、去品牌改名再提供、再许可转让
- ⚠️ 再分发须保留许可与版权声明，修改版须注明改动；第三方组件仍适用各自原始许可证
- 作者保留自行销售与另行授予商业许可的权利

## 相关文档

- 需求基线：[`doc/requirements/baseline.md`](doc/requirements/baseline.md)
- 架构总览：[`doc/design/architecture.md`](doc/design/architecture.md)
- 文档索引：[`doc/index.md`](doc/index.md)
- 联调测试手册：[`doc/ApixPress-TestApi-联调测试流程.md`](doc/ApixPress-TestApi-联调测试流程.md)
- AI 协作规则：[`AGENTS.md`](AGENTS.md)；活动任务：[`TASK.md`](TASK.md)
- 发布工作流：`.github/workflows/release.yml`（仅发布主程序，发布目录压缩为更新包）
