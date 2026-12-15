---
doc_id: DES-005
doc_type: design
module: project
status: approved
last_updated: 2026-12-12
source: 原 doc/design/设计文档.md §5（阶段 0 草案 → 已实施，状态修正）
related_docs:
  requirement: ../requirements/index.md
  architecture: ../architecture.md
---

# 多项目与多环境扩展（已实施）

> 项目 Tab、环境管理与项目隔离均已落地。原「阶段 0 草案」全文见 archive/design-doc-v1.md §5。

## 模块增量

| 模块 | 职责 | 设计说明 |
| ---- | ---- | ---- |
| ProjectWorkspace | 项目列表、当前项目选择、默认项目记忆 | 延续单窗口 Shell |
| EnvironmentScope | 项目下环境列表、激活环境、BaseUrl 和变量 | 环境面板从「单环境变量列表」升级为「环境列表 + 环境详情」 |
| WorkspaceIsolation | 文档、用例、历史按项目隔离 | 减少跨项目串用 |
| Persistence | SQLite 迁移脚本扩展 | projects / project_environments 等表 |

## 项目内标签列表

2026-12-12 已确认 [所有标签弹层](../../src/ApixPress.App/Views/Controls/ProjectInnerTabBarView.axaml) 的实际预览。标题旁显示打开的标签数，每行高 36，当前标签整行高亮并在右侧显示勾选。圆点表示未保存，长标题可悬停查看全文。选择标签后弹层关闭，底部保留「恢复关闭的标签」和 `Ctrl+Shift+T` 提示。

同日确认标签栏预览。新建、更多操作和所有标签按钮高 28，关闭按钮点击区域为 24 × 24。标签栏和弹层共用黄色未保存标记。长标题省略时为关闭按钮保留空间。

## 数据模型

`projects`（id/name/description/is_default/…）、`project_environments`（project_id/name/base_url/is_active/sort_order）、`environment_variables` 改挂 environment_id；`api_documents` / `request_cases` / `request_history` 均加 `project_id`。

## 关键技术决策

| 决策点 | 方案 | 原因 |
| ---- | ---- | ---- |
| 项目承载 | 首页项目浏览 + 项目管理对话框 | 与工作台兼容 |
| 环境承载 | 顶部环境下拉 + 居中环境管理弹窗 | 工作台快速切换，弹窗集中编辑 |
| BaseUrl 建模 | 环境一级字段单独存储 | 便于校验展示 |
| 变量解析顺序 | BaseUrl 先参与 URL 组装，再解析自定义变量 | 拼装规则稳定可预测 |
| 数据迁移 | 新增迁移脚本兼容旧版 Default 环境数据 | 降低升级成本 |

## 业务规则（现行口径）

1. 启动优先进入默认项目；无项目展示创建引导
2. 每项目至少一个已保存环境；空 BaseUrl 可保存，但不能发送相对路径请求
3. 删除激活环境前先切换或自动指定新激活
4. 请求仅使用当前项目激活环境，禁止跨项目读变量
5. 相对路径按「当前环境 BaseUrl + Path」组装
6. 环境名称、BaseUrl 和变量先编辑为草稿；保存成功后作为整体生效，请求和预览使用已保存配置。关闭弹窗或切换环境时草稿保留在当前项目会话，关闭项目或应用后不保留。
7. 新建环境先创建草稿，保存后可主动激活；已有环境可切换激活，其未保存的草稿不参与请求。变量的增删和启停同样在保存成功后生效。

环境及其完整变量集合在同一 SQLite 事务中保存；验证失败或事务失败时保留原有已保存配置，草稿留待修正。

### T152 环境管理弹窗

项目工作台顶部环境菜单的「管理环境…」打开已确认的居中弹窗 [EnvironmentManagerView](../../src/ApixPress.App/Views/Controls/EnvironmentManagerView.axaml)。弹窗内左侧是环境列表，右侧集中编辑单个环境。选择编辑对象只改变编辑区，通过「设为当前环境」显式切换请求上下文，切换成功后才更新工作台的已保存配置。工作台顶部环境菜单也可快速切换。弹窗内按 Ctrl+S 保存右侧正在编辑的环境。

```text
环境管理                           [新建环境]
开发  当前请求 │ 测试           [设为当前环境]
测试  有修改   │ 环境名称  前置 URL
生产          │ 变量            [新增变量]
              │ 启用 / 变量名 / 变量值 / 操作
              │ 保存状态        [关闭] [保存全部修改] [保存此环境]
```

新建后聚焦环境名，保存后可主动启用。切换编辑对象或关闭弹窗均保留当前项目会话中的草稿。底栏支持保存此环境和保存全部修改，批量保存遇到失败时保留待保存草稿。删除环境保留确认步骤及至少一个已保存环境的约束。变量行提供启停、删除、复制引用与字段提示。

Debug 外观预览的「环境管理」页使用相同弹窗和内存示例数据。关闭弹窗后可用「模拟发送」查看当前环境已保存的 URL 和 Auth 变量来源。

### 请求历史搜索

输入关键词后，点击搜索框右侧的清除按钮或在搜索框内按 Esc，即可退出筛选并恢复搜索前的浏览位置和选中记录。
