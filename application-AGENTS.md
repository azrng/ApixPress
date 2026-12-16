---
rule_id: application-agents
version: 3.38.11
last_updated: 2026-12-16
dependencies: [agents-root]
---

# 应用层规则

## 适用范围

- 作用域：ViewModel、Service、命令、业务编排、结果包装与应用层测试
- 触发场景：涉及业务流程、命令逻辑、状态流转、应用服务或应用层测试时阅读

---

## 技术栈


### 核心库
- `CommunityToolkit.Mvvm`：`[ObservableProperty]`、`[RelayCommand]`、`IMessenger`
- `Azrng.Core`：实体基类、扩展方法、工具类、结果包装、异常体系
- 引用 Azrng 系列包（`Azrng.*` / `Common.*`）前先查包文档站 <https://azrng.github.io/nuget-packages/>：`llms.txt` 索引定位包 → 分包页 `packages/<程序集名>.md` 取用法与完整签名；新增包默认取最新稳定版即可照抄。站点不可达、页面未覆盖或项目锁定的版本与分包页不同时，才回退该版本 nupkg 解包 → 分包页「源码」直链 → 反射 / IL，并向用户说明文档缺失；禁止凭名猜 API。
- `Azrng.Core.Json`：基于 `System.Text.Json` 的 JSON 序列化

## 主动建议规则
- 发现业务逻辑放错层、ViewModel 与 Service 职责混杂、DTO 契约不稳定、结果包装不一致或异常处理不统一时，应主动提醒
- 发现状态流转、命令执行、消息传递或业务规则可能影响既有流程、用户可见结果或数据一致性时，必须先说明风险，不得直接扩大修改
- 发现可以复用既有 ViewModel、Service、命令封装、DTO 映射或结果包装时，应优先建议复用
- 不确定状态流转、命令边界或业务规则时，应按根 `AGENTS.md` 的查证优先级处理，禁止按通用经验补写规则

---

## 推荐目录结构

- 应用层目录建议聚焦在 `src/AppName/ViewModels/`、`src/AppName/Services/`、`src/AppName/Models/` 下组织，优先复用现有结构，不强制迁移。

```text
src/AppName/
├── ViewModels/
│   ├── Base/
│   ├── Dialogs/
│   └── Pages/
├── Services/
│   ├── Interfaces/           # 服务接口定义
│   └── Implementations/      # 服务实现
└── Models/
    ├── Entities/             # 数据实体
    └── DTOs/                 # 数据传输对象
```

### 目录职责映射

按职责将类放到对应目录，文件命名与类名保持一致；View（`.axaml`）的组织见 `ui-AGENTS.md`。

| 目录 | 放什么类 | 命名约定 |
| --- | --- | --- |
| `ViewModels/Base/` | ViewModel 基类 | `*ViewModelBase.cs` |
| `ViewModels/Pages/`、`ViewModels/Dialogs/` | 页面 / 对话框 ViewModel（状态 + 命令编排） | `{名称}ViewModel.cs` |
| `Services/Interfaces/` | 服务接口 | `I{业务域}Service.cs` |
| `Services/Implementations/` | 服务实现 | `{业务域}Service.cs` |
| `Models/Entities/` | 数据实体，一类一文件 | `{实体名}.cs` |
| `Models/DTOs/` | DTO（视图与业务层契约），一类一文件 | `{名称}Dto.cs` |

---

## 阶段 2 — 业务逻辑实现（业务实现角色主导）

**触发条件**：用户发出「开始业务逻辑开发」指令

**入场要求**：前端视图已完成，`src/AppName/Models/DTOs/` 契约文件已明确

**工作内容**：
1. 严格按照 DTO 中的类型定义实现 ViewModel 命令编排与 Service 层逻辑。
2. 遵循 `ViewModel → Service → Repository → Model` 完整分层。
3. 涉及数据访问或数据库结构变更时，结合 `infrastructure-AGENTS.md` 同步补齐仓储实现与迁移脚本。
4. 每个关键服务方法和关键 ViewModel 命令都应能通过测试独立验证。

**字段命名约定**：
- C# 类型 / 属性：PascalCase
- DTO / 序列化字段：遵循当前协议约定并保持一致
- 数据库存储字段和映射规则见 `infrastructure-AGENTS.md`

**门控规则**：
- 核心业务逻辑测试通过后，才允许进入阶段 3。

---

## 应用层规则

### 分层边界规则
- `View → ViewModel → Service → Repository → Model`：View 负责展示，ViewModel 负责状态与命令编排，Service 负责业务逻辑，Repository 负责数据访问边界，Model 负责领域数据表达
- View 只负责展示，不承载业务逻辑
- ViewModel 负责状态管理、命令触发、调用 Service 与处理用户可见结果
- Service 负责业务逻辑、流程编排和规则校验，不直接操作 View
- Repository 是数据访问边界，具体实现细则见 `infrastructure-AGENTS.md`
- Model / DTO 负责承载业务数据，不在其中夹带 UI 行为

### ViewModel 规则
- 命令执行后的成功、失败、空状态必须显式反馈到界面状态
- 异常在 ViewModel 层转换为用户友好的提示信息，不把底层异常原样暴露给用户
- 跨 ViewModel 协作优先使用 `IMessenger` 或显式服务，不依赖静态全局状态

### Service 层规则
- 服务类必须实现接口，接口定义在 `Services/Interfaces/` 目录
- 服务方法必须优先采用异步形式（返回 `Task<T>` 或 `ValueTask<T>`）
- 服务层处理所有业务逻辑，不直接承担视图渲染、控件操作与数据访问实现细节
- 服务层异常必须统一封装，抛出 Azrng 异常体系的业务异常类型
- 服务类实现 `ITransientDependency` / `IScopedDependency` / `ISingletonDependency` 接口表达生命周期，按对应生命周期显式 `AddTransient` / `AddScoped` / `AddSingleton` 注册（`RegisterBusinessServices` 属 `Azrng.AspNetCore.Core`，桌面项目不使用）
- 禁止在 ViewModel、Service、Repository、Model、DTO 等 C# 类中使用主构造函数（Primary Constructor），统一使用显式构造函数

### DTO 与模型规则
- DTO 是视图层与业务逻辑层之间的稳定契约，变更时必须同步更新相关映射和调用方
- 若仓库已有真实实体或 DTO 结构，优先沿用现状，不为模板强行改名或重组
- 数据转换规则应集中放在 Service 或明确的映射层，不散落在 View 或 Repository 调用点

### 代码组织规范
- 一个文件只放一个主类型：ViewModel、Service 接口与实现、Entity、DTO 等，默认一个类一个文件，文件名与类名一致。
- DTO 目录组织：DTO 放 `Models/DTOs/`，一类一文件，不合并到 `Dtos.cs`。
- 触发拆分的信号：职责混杂、同文件出现多个主类型、参数或字段持续堆叠、方法跨多个不相关业务时，应主动拆分。
- 允许例外：`private` / `internal` 且只服务当前文件的小辅助类型、与主类型强绑定的局部 mapping extension、测试文件中只服务当前测试类的小型 fixture。

### 核心逻辑可读性（KISS）
- 核心逻辑优先直白写法；聚合、分组排序、失败边界和稳定顺序等场景，不为形式简洁压成难读的链。
- 只有真正复用、降低认知负担或隔离复杂边界时才抽取 helper；单调用点且无特殊职责的方法直接内联。
- 不要仅为消除少量重复而提取 helper、接口、基类或通用抽象；判断重复是否表达同一项稳定的业务规则或不变量，以及抽象能否统一行为、隐藏真实复杂度并让调用处更清晰。代码短小直白、语义相同但未来可能独立变化时可以保留重复；若抽象能集中维护重要规则，即使实现只有几行也可以提取。
- 提交前确认读者能看懂核心逻辑、抽象没有增加跳转成本，并选择当前需求的最简单可行实现。

### 统一结果包装
- 桌面 / 移动应用没有 Web 那样的全局结果包装过滤器：Service 方法默认返回裸业务对象（`Task<T>`），参数校验等可预期错误抛 Azrng 业务异常，由 ViewModel 捕获并转为用户提示
- 仅当调用方需要「有结果但失败」的流程型返回时使用 `IResultModel<T>`，构造用 `ResultModelFactory.Success(data)` / `ResultModelFactory.Failure(message)`（`Azrng.Core` 提供；`Failure` 默认 code 为 `"ERROR"`）
- `IResultModel<T>` 仅暴露 `Data`；成败标志与错误信息（`IsSuccess` / `Message` / `Errors`）在非泛型 `IResultModel` 上，实现类 `ResultModel<T>` 同时实现两个接口，消费侧按 `is IResultModel` 判别
- 对于仅表示操作结果的方法，也应保持统一的结果语义，不返回随意结构

### 异常处理规范
- 业务异常继承 `BaseException` 或其子类：
  - `LogicBusinessException`：业务逻辑异常
  - `ParameterException`：参数校验异常
  - `NotFoundException`：资源不存在
  - `ForbiddenException`：禁止访问
  - `InternalServerException`：服务器内部错误
- 禁止抛出非 Azrng 体系的随意自定义异常
- 异常处理应尽量保留可定位信息，同时对用户输出友好、可理解的提示

### 代码注释规范
- 必须补 XML 注释的位置：
  - ViewModel 公共命令与关键属性：用 `<summary>` 说明用户操作意图与可观察状态。
  - Service 接口方法：说明该能力做什么，不写实现细节。
  - 不来自接口的实现类自有方法（接口未约束的核心方法）：补 `<summary>` 说明该能力做什么。
  - 例外：ViewModel 公共命令需要向使用者说明绑定约定、关联属性、触发条件等对外信息时，可保留精简后的 `<remarks>`，但不写内部实现说明。

### 注释通用纪律

以下口径跨语言通用，各子规则只在本节之上补充「必须补注释的位置」「`<remarks>` / 实现说明块的例外场景」等栈特异条目：

- 接口或类型已注释时，实现处不重复注释，也不加 `/// <inheritdoc />` 类继承标记；只有实现类自有的、接口未定义的方法才需要补注释。
- 默认不写 `<remarks>` / 实现说明块：多为实现细节，按“不写实现细节”原则省略。
- 优先补行内注释的位置：权限 / 安全、状态流转、事务、缓存、幂等、重试 / 降级等复杂分支，说明“为什么这样做”——包括 fail fast 的原因、为什么跳过某类输入、为什么保留某一层结构。
- 单条行内注释不超过 3 行，一行能说清的不写两行：“为什么”只点结论级约束（如“分离进程与终端抢同一控制台，故不自动拉起”），不展开过程叙事。
- 设计决策、多轮权衡、踩坑与修复历史不进代码注释：写入 commit message 或设计文档，代码处至多留一行指引；按时间或因果讲故事（“曾经 / 后来 / 之所以”式）的注释一律压缩为结论式一行。
- 单个方法内注释行数明显多于代码行数时，先删注释或拆方法，不加新注释。
- 不要补的注释：普通属性读写、简单 `if` / `return`、“返回结果”这类复述代码的低价值注释。
- 注释统一使用中文，必要的英文标识、协议字段名或框架关键字可保留原文；不在注释里泄露密钥、token、连接串或真实生产地址。

### 反模式与修根因清单
- 这是根 `AGENTS.md`「修 Bug 必须定位根因」的具体禁止项，禁止用下列方式掩盖问题：
  - 空 `catch` 或 `catch (Exception)` 吞异常后静默继续
  - 用 `!`（null-forgiving）压制可空告警而非真正处理 null；`as any`、`@ts-ignore`、`@ts-expect-error` 等类型系统规避同罪
  - 在异步上下文用 `.Result` / `.Wait()` 同步阻塞
  - `#pragma warning disable`、关闭 lint / 分析器告警掩盖问题
  - 删除或注释测试让构建通过
  - 用一层抽象重写掩盖原始复杂度，而不是简化它
- 实现复杂度或理解成本上升时，先回退并简化，再检查是否针对根因修复。


---

## 测试规则

### 提交前最小回归
- 默认执行：项目现有的编译、静态检查或单元测试
- ViewModel、命令、Provider、Service 改动：至少验证一项业务流程、状态流转或错误分支
- DTO、映射、结果包装改动：至少验证输入输出结构和边界条件
- 与数据访问、集成或配置相关的改动：至少补一项联调或等价验证，证明真实链路生效

> 「总体要求」已在 `ui-AGENTS.md` 展开，本文件不重复维护，需要时按需阅读。

### 应用层测试
- ViewModel 命令执行、属性变更、消息发送发生变化时，应补充对应测试
- Service 层业务逻辑、数据转换、异常处理发生变化时，应补充对应测试
- 推荐使用 xUnit 作为测试框架

### .NET 并行隔离
- 测试：`dotnet build <测试项目.csproj> -o artifacts/test/<任务名>` 后 `dotnet vstest <测试程序集.dll>`（该输出缺配置与 wwwroot，不能直接运行）；运行验收：`dotnet build <入口项目.csproj> -p:OutputPath=artifacts/run/<任务名>/`（`-p:OutputPath` 相对项目文件目录解析，需落仓库根时改用绝对路径，否则产物落在项目目录下的 artifacts 而非仓库根约定位置）；`dotnet publish -o` 仍写默认 `bin`，不能绕过输出锁。隔离只改输出目录（`-o` / `OutputPath`），保持项目默认 `obj` 中间目录，不自定义 `BaseIntermediateOutputPath`（会引发重复生成代码）。
- 输出目录随任务收敛：同一任务重复构建、测试复用同一 `artifacts/<用途>/<任务名>/` 目录（构建输出自然覆盖），禁止按时间戳或递增序号新开目录累积；单个任务输出目录异常膨胀（如超过 1GB）时停止继续构建并先诊断——常见根因：自包含发布复制整套运行时、多 RID 产物并存、把还原缓存或日志指进了输出目录，不带病堆产物。
- 启动隔离实例时确认 `ContentRoot` 与迁移脚本等按物理路径读取的资源指向预期；直接 `dotnet <dll>` 时 `ContentRoot` 默认为当前工作目录。
- 冒烟实例的用户目录隔离不得依赖环境变量：Windows 下 `Environment.GetFolderPath` 走 Shell Known Folder API、**不读 `APPDATA` 等环境变量**——前缀注入即便成功传入进程也不生效（bash / PowerShell 同理），实例照读真实用户目录的配置（错端口、污染真实数据根）。可靠口径是「备份真实配置文件 → 注入隔离配置（独立数据根与端口）→ 冒烟 → 还原备份」；环境变量方式不得作为隔离依据。
### 后台写与级联迁移竞态
- 主流程保存后以 fire-and-forget（`Task.Run` 等）补写附属文件 / 目录（版本快照、派生索引、缓存副本）时，凡该数据另有删除 / 搬移路径（软删、彻底删除、目录整迁移），必须按业务键登记在途任务，级联删除 / 迁移前等待落定；迟到补记会把已迁走的目录原地重建（数据「复活」），不得只靠异常自吞兜底。
- 后台写线程可能持有刚写文件的句柄：测试 fixture 清理、目录删除等与后台写并发的路径必须做短重试，不得假设写完成即句柄释放。
- 路径解析辅助的入参契约必须先核对：枚举返回**全路径**时直接喂给按**文件名**解析的辅助（前缀 / 文件名格式判定）必静默失败返回 null（不抛错），合并窗、去重等逻辑随之静默失效；传参前确认是文件名还是全路径，解析辅助内部对两种形态显式断言或归一。
#### 后台任务（Worker）基线

- 仅在引入进程内后台任务（`BackgroundService` / `IHostedService`、定时扫描、生命周期循环等）时适用以下口径。
- **编排归属**：Worker 类本体放宿主 / Service 层，只负责调度（触发、节奏、重试）；业务编排 MUST 经应用层服务接口（洋葱架构：`IApplication` 接口）完成，NEVER 在 Worker 内直接查询 EF / 数据库或写业务规则。
- **scope 粒度**：Worker 是单例、活在整个进程生命周期；每个处理单元（每轮 / 每条记录）MUST 用 `IServiceScopeFactory.CreateScope()` 创建独立 DI scope 并在完成后立即释放，NEVER 持有长生命周期 scope 或跨处理单元复用同一个 scope——单次失败不得拖垮整个循环的回滚上下文。
- **多实例幂等**：同一服务可能多实例部署时，记录级领取 / 状态推进与副作用写入 MUST 由数据库侧裁决（CAS 条件更新、唯一键抢占、`FOR UPDATE SKIP LOCKED`，成败以影响行数 / 唯一键冲突显式检出），NEVER 依赖进程内锁、内存状态或 `lock` 裁决跨进程互斥——跨进程锁不存在。
- **作业级互斥**：整跑不允许跨实例并行的任务 SHOULD 用分布式锁（Redis / 数据库锁包）；锁不是裁决层，有外部副作用的作业锁内仍 MUST 留数据库侧幂等断言（CAS / 批次唯一键），NEVER 拿"拿到了锁"替代幂等。
- **启动时序**：依赖已迁移表的后台任务 MUST 推迟到启动迁移完成后才首轮扫描（初始等待，或 `IHostedService.StartedAsync`），NEVER 假定迁移与 Worker 顺序自然正确；时序是否成立按 backend-testing 的「空库真实启动冒烟」验证。

> 「外部依赖与数据」已在 `ui-AGENTS.md` 展开，本文件不重复维护，需要时按需阅读。

> 「无法执行测试时」已在 `ui-AGENTS.md` 展开，本文件不重复维护，需要时按需阅读。

---
