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
doc/                   需求、设计、契约与联调手册
tasks/                 任务交接档案
```

## 环境要求

- 开发：.NET 11 SDK（本机 `dotnet --version` 需为 11.x）。
- 运行发布产物：自包含单文件 exe 免装运行时；framework-dependent 包需目标机安装 .NET 11 Desktop Runtime。
- 仅支持 `win-x64`。

## 快速开始

```powershell
dotnet build ApixPress.slnx          # 构建整个解决方案
dotnet run --project src/ApixPress.App   # 开发态启动主程序
dotnet test tests/ApixPress.App.Tests    # 运行单元测试
```

联调时先启动测试服务器，再在 ApixPress 中建环境变量 `baseURL = http://127.0.0.1:5180`：

```powershell
dotnet run --project tools/ApixPress.TestApi
```

完整回归步骤见 `doc/ApixPress-TestApi-联调测试流程.md`。

## 使用说明

### 打包发布

| 脚本 | 形态 | 输出 |
| --- | --- | --- |
| `.\package.ps1` | 自包含单文件（默认，推荐） | `artifacts/package/win-x64/ApixPress.exe` |
| `.\package-selfcontained.bat` | 自包含文件夹 + zip | `dist\apixpress-selfcontained`、`dist\ApixPress-selfcontained-win-x64.zip` |
| `.\package-framework.bat` | framework-dependent + zip | `dist\apixpress-framework`、`dist\ApixPress-framework-win-x64.zip` |
| `.\package-aot.bat` | NativeAOT 实验链路 | `dist\apixpress-aot`、`dist\ApixPress-aot-win-x64.zip` |

`package.ps1` 可用 `-OutputDirectory`、`-Runtime`、`-Configuration` 覆盖输出目录、运行时与构建配置。更新流程内置在主程序的隐藏更新模式中，无独立更新器程序。

### 配置与数据

- 默认配置 `appsettings.json` 与迁移脚本 `Data/Migrations/001_Initial.sql` 内嵌到程序集；发布目录旁若再放一份 `appsettings.json`，程序先读内嵌默认值再叠加外部文件覆盖，便于按环境调整更新源或本地路径。
- 数据库目录可在设置中心「存储」分组选择；默认为 `%LOCALAPPDATA%\ApixPress\data`，数据库文件名固定为 `ApixPress.db`。目录设置写在用户数据目录下的 `app-shell-settings.json`，重启后生效。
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
- 请求体：Raw（Text/JSON/XML/HTML）、Form-data（含文件上传）、x-www-form-urlencoded、二进制文件。
- 响应：状态码、耗时、大小、格式化 JSON/XML、响应头、下载文件、网络日志；大响应截断时正文与复制菜单标明当前为预览。
- 多个标签可并发发送，取消只影响当前标签；网络失败同样写入历史并保留请求快照与错误信息。
- SSL 证书忽略选项（开发环境用）。

## 相关文档

- 需求基线：[`doc/requirements/baseline.md`](doc/requirements/baseline.md)
- 架构总览：[`doc/design/architecture.md`](doc/design/architecture.md)
- 文档索引：[`doc/index.md`](doc/index.md)
- 联调测试手册：[`doc/ApixPress-TestApi-联调测试流程.md`](doc/ApixPress-TestApi-联调测试流程.md)
- AI 协作规则：[`AGENTS.md`](AGENTS.md)；活动任务：[`TASK.md`](TASK.md)
- 发布工作流：`.github/workflows/release.yml`（仅发布主程序，发布目录压缩为更新包）
