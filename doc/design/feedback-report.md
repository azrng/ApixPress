# DES-T142 反馈问题（诊断报告）

状态：implemented ｜ 关联任务：T142 ｜ 基线：设置中心沉淀型页面（`SettingsDialogView.axaml`）

## 需求
参考 Files 应用「反馈问题」面板：在设置中心新增「反馈」小节，一键生成含环境与设置快照的 Markdown 诊断报告，供粘贴到 GitHub Issue；支持隐私脱敏与附带最近日志。

## 交互（经用户确认）
- 侧栏导航「通用 / 存储 / 反馈 / 关于」，「反馈」位于存储与关于之间。
- 进入小节自动生成报告（以打开时刻为准）；右上两个开关 + 「刷新」按钮。
  - 「隐藏文件和文件夹名称」（默认开）：日志内项目名与绝对路径替换为占位符。
  - 「附上最近的日志」（默认开）：crash/perf 日志各取最近 3 个文件、每个尾部 120 行。
- 报告正文：环境（版本/OS/区域/.NET）+ 设置快照（不含存储目录）+ 项目数量（不列名称）+ 最近日志尾部。
- 报告预览为只读等宽文本域；操作按钮：「在 GitHub 上反馈」（主按钮，打开 `Feedback:IssuesUrl`）、「复制反馈内容」、「保存为文本文件」（*.md 保存对话框）、「打开日志目录」（explorer）。
- 不设邮箱兜底；两个开关偏好随壳层设置持久化（`FeedbackMaskNames` / `FeedbackIncludeLogs`，JSON 文件迁移零成本）。
- 日志本体只保留最近 7 天（`Helpers/LogRetention`：启动即清 + 24h 周期，删除 7 天未写入的 crash/perf 日志），报告附录的日志集合天然有界。

## 实现
| 件 | 位置 |
| --- | --- |
| 契约 | `Core/Services/Interfaces/IFeedbackReportService.cs`、DTO `FeedbackReportDto` / `FeedbackReportOptionsDto` |
| 生成 | `App/Services/Implementations/FeedbackReportService.cs`：环境（版本/OS/区域/.NET）+ 设置快照 + 项目数量 + 日志尾部反向块读（FileShare.ReadWrite）+ 脱敏（项目名、盘符路径正则） |
| 反馈地址 | appsettings.json `Feedback:IssuesUrl`，未配置回落 `https://github.com/azrng/ApixPress/issues/new` |
| 外部启动 | `Helpers/ExternalLauncher.cs`（浏览器/资源管理器，失败静默 false） |
| VM | `MainWindowSettingsViewModel` 第四分区 + 5 命令；进页自动生成，防重入 |
| 视图 | `SettingsDialogView.axaml` 导航钮 + 小节；样式 `TextBox.FeedbackReportInput` |

## 验证
- `FeedbackReportServiceTests`：环境/设置/项目段落、脱敏替换、日志尾部截取、URL 配置回落、保存落盘。
- `FeedbackReportSettingsTests`（VM）：进页生成、选项透传、复制、保存路径、偏好持久化。
- 全量 543 测试通过；构建 0 警告 0 错误。
