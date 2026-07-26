# AI 代码阅读与检索 UI 项目：现有后端说明与规划需求

> 请基于本文描述的真实现有代码，和我一起规划一个带 UI 的本地代码阅读、检索与调用关系分析工具。
>
> 当前阶段先讨论产品需求、系统架构、模块边界、技术选型和实施顺序，不要直接给出大量实现代码。对不确定的需求请主动提问；如果现有架构存在不合理之处，请明确指出并给出渐进式重构方案。

---

## 一、我想实现的产品

我希望在现有的 AI 代码索引和知识图谱工具基础上，开发一个方便人类使用的 UI。

目标用户不仅是 AI，也包括需要快速理解陌生代码库的开发人员。用户应该能够：

- 导入或打开本地代码仓库；
- 查看仓库、solution、project、scope 和文件结构；
- 阅读带语法高亮的源代码；
- 按名称、类型、签名、注解或自然语言检索代码；
- 从搜索结果跳转到源码的精确行列；
- 查看一个符号的定义、引用、调用者、被调用者、实现、测试和诊断；
- 可视化局部依赖图和多跳执行路径；
- 查看每一条关系的源码证据，而不是只有抽象连线；
- 分析修改某个符号可能影响哪些上游代码；
- 查看 WPF Binding、Command、事件、资源等 UI 到业务逻辑的关系；
- 查看 protobuf/gRPC 客户端、RPC、服务端实现之间的关系；
- 查看 C# P/Invoke 到 C/C++ export 和实现的关系；
- 查看索引进度、健康状态、失败项目、过期索引和修复建议；
- 清楚区分“没有找到关系”和“由于索引不完整，暂时无法证明不存在关系”。

第一版优先考虑单机、本地、单用户使用。以后可能发展成团队共享或多用户版本，但不能因此把第一版做得过重。

---

## 二、现有项目定位

现有项目不是普通的全文搜索工具，也不是 `grep`/ripgrep 的简单封装。

它是一个：

> 本地运行的、多语言代码知识图谱索引与查询服务，通过 MCP stdio 向 AI 客户端提供结构化的代码检索、依赖分析、调用链追踪、变更影响分析和跨语言分析能力。

当前产品信息：

| 项目 | 当前值 |
|---|---|
| 工具包 | `DevBitsLab.Mcp.SourceGraph.Tool` |
| 可执行命令 | `sourcegraph-mcp` |
| 工具版本 | `0.9.0` |
| 插件 SDK | `2.5.0` |
| 语言与运行时 | C# / .NET 10 |
| 当前工作分支 | `codex/improve-semantic-indexing` |
| 当前提交 | `63c132b` |
| 数据库 schema | v14 |
| 稳定只读 view schema | v3 |
| MCP 工具数量 | 49 |
| MCP Resource 数量 | 4 |

当前分支比 `main` 多 27 个提交，主要增强事件、异步调度、接口分派和执行路径分析。

---

## 三、当前运行形态

当前没有 UI，也没有 HTTP API。

服务通过 MCP stdio 运行：

```text
Codex / Claude / Cursor / 其他 MCP 客户端
                    │
                    │ JSON-RPC over stdin/stdout
                    ▼
          sourcegraph-mcp serve
                    │
                    ▼
       ScopeRouter + MCP 查询工具
                    │
                    ▼
       每个 scope 一个 SQLite 数据库
```

MCP 宿主基于：

```csharp
AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly();
```

多数工具同时返回：

1. 人类可读 Markdown；
2. 机器可读的 `structuredContent` JSON；
3. 可跳转的 `resource_link`。

未来 UI 应优先消费 `structuredContent`，不能依赖解析 Markdown。

---

## 四、总体架构

```mermaid
flowchart TD
    Source["本地代码仓库"] --> Policy["Scope、路径与隐私策略"]

    Policy --> Roslyn["Roslyn C# 语义索引"]
    Policy --> Xaml["XAML / WPF 索引"]
    Policy --> Proto["protobuf / protoc 索引"]
    Policy --> TS["Tree-sitter TypeScript 索引"]
    Policy --> Native["独立 Native Worker / Clang"]

    Roslyn --> Facts["统一 Symbol / Reference / Edge / Evidence"]
    Xaml --> Facts
    Proto --> Facts
    TS --> Facts
    Native --> Facts

    Facts --> Store["每个 Scope 一个 SQLite"]
    Store --> Linker["gRPC / Interop 派生 Linker"]
    Linker --> Store

    Store --> Router["ScopeRouter"]
    Router --> McpTools["49 个 MCP 工具"]
    McpTools --> ExistingClients["现有 AI 客户端"]
    Router -.未来适配.-> UiApi["UI Application / API 层"]
    UiApi --> Ui["代码阅读与检索 UI"]

    Watcher["文件、项目、Git HEAD、配置监听"] --> Roslyn
    Watcher --> Xaml
    Watcher --> Proto
    Watcher --> TS
    Watcher --> Native
```

核心设计原则：

1. 索引和查询分离。
2. 查询只读取持久化事实，不在查询时重新运行复杂编译分析。
3. 关键图关系带源码发生位置和 producer。
4. 不确定、歧义、失败、截断和 stale 状态不能伪装成确定结论。
5. 多 solution 使用独立 scope 数据库。
6. 文件更新采用事务式原子替换。
7. 跨语言关系由派生 linker 建立，不靠名称模糊猜测。
8. exact canonical key 查询不能退化成 fuzzy matching。

---

## 五、代码模块与职责

### 5.1 `DevBitsLab.Mcp.SourceGraph.Core`

负责：

- 基础领域模型；
- Symbol、Reference、Edge、Evidence；
- Scope；
- 路径和隐私策略；
- Native/Interop 归一化模型；
- 执行信任策略。

尽量不依赖 Roslyn、SQLite、MCP 等具体实现。

### 5.2 `DevBitsLab.Mcp.SourceGraph.Sdk`

负责公开插件合同：

- `ILanguageIndexer`
- `ILanguageProject`
- `IndexEvent`
- canonical key 规则
- Symbol kind
- Edge kind
- Payload key
- 插件扩展点

语言分析器统一输出：

- `SymbolDeclared`
- `EdgeEmitted`
- `AnnotationAttached`
- `ReferenceFound`
- `FileScanned`

插件不直接写数据库，宿主负责校验、解析 canonical key 并持久化。

### 5.3 `DevBitsLab.Mcp.SourceGraph.Indexing`

主要是 Roslyn/C# 索引。

可以提取：

- namespace、class、interface、struct、record、enum；
- method、constructor、property、field、event；
- 定义、引用、读、写；
- calls、inherits、implements、override；
- 接口成员到实现成员的执行分派；
- 类型使用、实例化、throw；
- 测试到生产代码的关系；
- Attribute；
- XML summary、accessibility、modifier、signature；
- source-generated document；
- compiler diagnostics；
- `ICommand` 到执行方法；
- event 订阅、退订、触发和派发；
- `Task.Run`、ThreadPool、Dispatcher 等调度关系；
- P/Invoke、managed struct layout、callback 生命周期信息。

### 5.4 `DevBitsLab.Mcp.SourceGraph.Indexing.Xaml`

支持：

- WPF
- Avalonia
- WinUI
- UWP
- Uno

可分析：

- `x:Class`
- view、element
- code-behind
- event handler
- Binding、Command、DataContext
- resource、merged dictionary、style
- attached property

WPF 专项诊断：

- `XAMLBINDING001`
- `XAMLCOMMAND001`
- `XAMLRESOURCE001`
- `WPFEVENT001`
- `WPFTHREAD001`

当前分支还支持从 code-behind 推断 DataContext，并把 XAML 事件纳入执行路径。

### 5.5 protobuf/gRPC

实现不是手写解析 `.proto`，而是：

1. 使用固定版本 `protoc`；
2. 生成 descriptor set；
3. 使用 `Google.Protobuf.Reflection` 解析；
4. 投影 message、field、service、RPC；
5. 将 generated C# client/server 与 proto RPC 做严格链接。

形成关系：

- `grpc-calls`
- `implements-rpc`
- `rpc-dispatches-to`

支持检查：

- RPC 没有服务端实现；
- 唯一可证明的 generated signature 不一致；
- protobuf field number 变化；
- streaming shape 变化。

数据库保存同一 canonical key 的首次完整成功合同，作为本地兼容性基线。

### 5.6 C/C++ 与 Interop

Native 分析运行在独立 worker，MCP 主进程不直接加载 libclang。

可以提取：

- C/C++ function；
- native export；
- struct、union、enum；
- typedef；
- 字段 offset；
- size、alignment、pack；
- calling convention；
- direct native call；
- include closure；
- PE export table。

可以形成：

```text
C# DllImport / LibraryImport
    └─ pinvoke-maps-to → C export
                           └─ calls → C/C++ implementation
```

Interop 风险规则 `Interop001` 到 `Interop006` 覆盖：

- calling convention；
- struct layout；
- 参数类型、方向、编码和宽度；
- callback rooting；
- exception 穿越 C ABI；
- native 分配与 managed 释放方式不匹配。

### 5.7 Embeddings

技术：

- ONNX Runtime
- `jinaai/jina-embeddings-v2-base-code`
- Microsoft.ML.Tokenizers
- sqlite-vec

用途是自然语言意图搜索，例如：

- “查找重试逻辑”
- “认证是在哪里做的”
- “哪些代码会屏蔽敏感信息”

模型约 640 MB，默认禁止自动联网下载。

### 5.8 Storage

技术：

- SQLite
- Dapper
- FTS5 trigram
- sqlite-vec
- WAL/事务

主要表：

| 表 | 内容 |
|---|---|
| `files` | 文件、SHA、索引时间、是否 generated |
| `symbols` | canonical key、FQN、kind、位置、签名、容器 |
| `refs` | 每一个引用发生位置 |
| `edges` | 去重后的逻辑关系 |
| `edge_evidence` | 每条逻辑关系的一到多个源码证据 |
| `annotations` | Attribute、XAML annotation 等 |
| `diagnostics` | 编译器及分析器诊断 |
| `embedding_meta` | embedding 指纹和模型版本 |
| `symbol_embeddings` | sqlite-vec 向量 |
| `symbol_history` | Git blame 缓存 |
| `grpc_contract_baselines` | protobuf 首次完整合同基线 |
| `index_metadata` | schema 和 semantic pipeline 元数据 |

`edges` 和 `edge_evidence` 分离：

```text
逻辑边：
A --calls--> B

发生点证据：
- A.cs:20:15
- A.cs:37:9
- Handler.cs:12:4
```

因此同一方法在多个位置调用另一个方法时，不会因逻辑边去重而丢失发生点。

已有稳定只读 view：

- `v_symbols`
- `v_files`
- `v_edges`
- `v_edge_evidence`
- `v_references`
- `v_scopes`
- `v_annotations`
- `v_diagnostics`
- `v_history`

底层表属于内部实现，UI 不应直接绑定底层 schema。

### 5.9 Server

负责：

- CLI；
- MCP stdio；
- DI/Host；
- scope 路由；
- live indexing；
- MCP 查询工具；
- gRPC linker；
- Native coordinator；
- 插件加载；
- 结构化输出和 Markdown 渲染；
- 健康检查、漂移修复和重建；
- 指标、usage log、heal log。

当前很多查询逻辑和 MCP 输出格式混合在 `GraphTools.cs` 等静态工具类中。

### 5.10 Watcher

监听：

- 注册语言的源码扩展名；
- `.csproj`；
- native 输入；
- `.git/HEAD`；
- `.sourcegraph.json`。

默认 debounce 为 200ms，支持修改、新增、删除、重命名、项目结构变化、分支切换和部分配置热更新。

---

## 六、Scope 与数据库布局

多 solution 仓库使用 `.sourcegraph.json`：

```json
{
  "scopes": [
    {
      "name": "frontend",
      "solutions": ["src/frontend.slnx"]
    },
    {
      "name": "backend",
      "solutions": ["src/backend.slnx"],
      "exclude": ["**/Generated/**"]
    }
  ],
  "default_scope": "backend"
}
```

磁盘布局：

```text
<repo>/.sourcegraph/
    _meta.db
    scopes/
        frontend.db
        backend.db
    usage.jsonl
    heals.jsonl
    orphans/
```

Scope 支持：

- `solutions`
- `projects`
- `paths/include`
- `exclude`
- `isolated`
- `language`
- `enrichment.lsp`
- `interop`

限制：

- 当前 live server 真正完整支持的是 `solutions` scope；
- `projects` 和 `paths` 可被配置解析器接受，但 live indexing 尚不完整；
- `language` 和 `enrichment.lsp` 主要是预留配置；
- scope 之间可以查询 fan-out，但没有真正的跨 scope 图边。

---

## 七、索引生命周期

服务启动大致执行：

1. 解析 CLI；
2. 加载或合成 `.sourcegraph.json`；
3. 初始化 `_meta.db`；
4. 为每个 scope 创建或打开 SQLite；
5. 检查 schema version；
6. 检查 semantic pipeline fingerprint；
7. 初始化 sqlite-vec 和每 scope embedding channel；
8. 创建 `RoslynIndexer`；
9. 打开 MSBuild workspace；
10. 执行 C# 冷索引；
11. 执行 XAML、proto、TypeScript 等语言 dispatcher；
12. 执行 gRPC linker；
13. 执行 Native/Interop 投影；
14. 将 scope 标记成 `ok`、`partial`、`degraded` 或 `indexing`；
15. 标记 scope ready；
16. 启动文件、Git 和配置 watcher。

多个 scope 可以并行准备和索引。一个 scope 失败不会拖垮其他 scope。

文件更新使用事务原子替换：

- 新事实全部验证成功后再提交；
- 失败时保留上一份完整投影；
- 文件删除清理其拥有的 symbol、ref、edge evidence、annotation、diagnostic、history 和 embedding；
- 最后一条 evidence 消失时，相应逻辑 edge 才删除。

---

## 八、现有查询能力

### 8.1 符号导航

- `find_definition`
- `find_references`
- `list_symbols_in_file`
- `list_members`
- `list_callers`
- `list_callees`
- `find_implementations`
- `neighborhood`
- `module_summary`

### 8.2 搜索

- `search_symbols`
- `search_code`
- `find_symbol`
- `semantic_search`
- `find_by_annotation`

其中：

- `search_symbols` 使用 FTS5 trigram，适合名称、FQN 和签名片段；
- `semantic_search` 使用向量，适合自然语言意图；
- `find_by_annotation` 检索 Attribute 和其他 annotation。

### 8.3 图分析

- `impact_of_change`
- `impact_analysis`
- `trace_call_path`
- `trace_call`
- `query_graph`
- `describe_schema`

`query_graph` 是只读 SQL 入口，只能查询稳定 `v_*` view，并有：

- 默认 5 秒超时；
- 默认 5,000 行上限；
- 单语句限制；
- 只读连接；
- 明确的 truncated 标志。

### 8.4 XAML/WPF

- `find_data_bindings`
- `find_event_handlers`
- `trace_binding`
- `trace_command`
- `check_resources`

### 8.5 gRPC/Native

- `trace_rpc`
- `check_proto_contract`
- `match_pinvoke`
- `compare_struct`
- `analyze_native_boundary`

### 8.6 诊断、测试和历史

- `find_diagnostics`
- `list_generated_files`
- `list_tests_for`
- `who_authored`
- `recent_changes`

### 8.7 运行维护

- `list_scopes`
- `verify_scope`
- `repair_scope`
- `reconcile_drift`
- `graph_stats`
- `usage_stats`
- `ping`
- `embeddings_status`
- `embeddings_pull`
- `embeddings_remove`
- `embeddings_verify`

其中 `repair_scope`、应用型 `reconcile_drift`、`embeddings_pull` 和 `embeddings_remove` 属于修改状态的操作，UI 必须有清楚的确认和反馈。

---

## 九、当前执行路径能力

旧版本重点验证过一条八跳链：

```text
XAML element
  --binds-path--> ICommand property
  --command-executes--> ViewModel method
  --calls--> managed service
  --grpc-calls--> protobuf RPC
  --rpc-dispatches-to--> server handler
  --calls--> managed P/Invoke declaration
  --pinvoke-maps-to--> native export
  --calls--> C/C++ implementation
```

当前分支又增加或强化了：

- C# event symbol；
- event subscribe/unsubscribe/raise；
- event 到 subscriber handler 的分派；
- 外部 framework event 到已解析 handler 的投影；
- `Task.Run`、ThreadPool、Dispatcher 调度；
- 接口调用到唯一实现成员的分派；
- XAML event 到 handler 的执行路径；
- 路径起点和终点歧义检测；
- 精确截断原因和遍历边界；
- 根据实际路径涉及的语言域判断空结果是否权威。

新增关系包括：

- `interface-dispatches-to`
- `subscribes-event`
- `unsubscribes-event`
- `raises-event`
- `event-dispatches-to`
- `subscribes-handler`
- `schedules`
- `dispatches`

所以当前执行链可以包含：

```text
XAML Binding / Event
    ↓
Command / Handler
    ↓
calls / schedules / dispatches
    ↓
interface-dispatches-to / event-dispatches-to
    ↓
managed service
    ↓
grpc-calls
    ↓
rpc-dispatches-to
    ↓
server calls
    ↓
pinvoke-maps-to
    ↓
native calls
```

每个路径 hop 返回：

- source symbol；
- target symbol；
- relation；
- confidence；
- occurrence evidence；
- producer；
- file/range；
- metadata；
- evidence 是否截断。

路径结果还会返回：

- `partial`
- `truncated`
- `expanded_nodes`
- `truncated_by`
- `depth_reached`
- `absence_authoritative`
- `retained_last_good`
- 各投影状态和失败原因

这些状态必须在 UI 中成为一等概念，不能只显示“找到/没找到”。

---

## 十、现有结果格式

典型 MCP 结果：

```json
{
  "content": [
    {
      "type": "text",
      "text": "找到 3 个结果……"
    },
    {
      "type": "resource_link",
      "uri": "graph://symbol/12",
      "name": "Calculator"
    }
  ],
  "structuredContent": {
    "hits": [
      {
        "fqn": "Sample.Domain.Calculator",
        "kind": "class",
        "file_path": "Calculator.cs",
        "line": 12,
        "column": 18
      }
    ]
  }
}
```

已有 Resource：

- `graph://symbol/{symbolId}`
- `graph://file/{path}`
- `graph://namespace/{name}`
- `graph://help`

对于 UI：

- 优先使用结构化 DTO；
- Markdown 只适合作为兼容输出；
- `resource_link` 可以映射为 UI 内部路由；
- 应避免让 UI 依赖 MCP SDK 的 `CallToolResult` 类型。

---

## 十一、可直接复用的能力

现有后端已经解决：

- 多语言解析；
- C# 编译级语义；
- 增量索引和删除；
- SQLite 数据模型；
- 多 scope；
- 调用、继承、引用等代码图；
- occurrence-level 源码证据；
- FTS5 模糊搜索；
- ONNX 向量搜索；
- WPF/gRPC/Native 专项分析；
- scope 健康状态；
- 结构化查询 DTO；
- 查询预算、截断、歧义和完整性状态；
- MCP 客户端兼容；
- 插件扩展模型。

因此 UI 项目不应重新实现代码索引器。

---

## 十二、当前缺失的 UI 基础设施

现有项目没有：

- HTTP/WebSocket API；
- 浏览器认证；
- 仓库管理 API 和页面；
- 完整文件树 API；
- 完整源文件读取 API；
- 代码高亮和 Monaco 集成；
- Git diff 页面；
- 图可视化布局；
- 查询历史；
- 收藏、标签、注释；
- UI 状态持久化；
- 索引进度的统一推送事件；
- 多用户权限。

一个非常重要的事实：

> 数据库保存代码结构、位置、关系和短证据，但不保存完整源文件内容。

因此 UI 代码阅读器必须增加安全的源码读取能力，并复用当前 `ScopePathPolicy`：

- 路径必须属于已打开仓库；
- 必须属于允许的 scope；
- 必须处理符号链接、junction 和 reparse point；
- 必须阻止 `..`、越界路径和隐私排除目录；
- 最好支持按行段读取，避免大文件一次全部返回；
- 需要检测文件 SHA 与索引 SHA 是否一致；
- 当文件已经变化时，应提示“代码内容可能比索引新”。

---

## 十三、可选的 UI 接入路线

### 路线 A：UI 启动现有 MCP 子进程

```text
桌面壳或本地 Web 后端
        │ MCP stdio
        ▼
sourcegraph-mcp serve
```

优点：

- 改动最小；
- 可以立即复用 49 个工具；
- 进程隔离清晰；
- 现有 MCP 行为不受影响；
- 适合快速做搜索、符号详情、调用图和诊断页。

缺点：

- MCP 工具粒度不完全适合高频 UI；
- 文件树和源码正文仍需额外能力；
- 复杂图浏览会有较多 round-trip；
- MCP progress 不是完整 UI 事件流；
- UI 会受 MCP DTO 和工具命名约束。

### 路线 B：直接引用现有 .NET 项目

桌面应用直接引用 Core、Storage、Indexing、Server 中的类型。

优点：

- 调用开销小；
- 可以直接使用 ScopeRouter 和 Store；
- 适合纯 .NET 桌面客户端。

缺点：

- UI 与当前宿主强耦合；
- `GraphTools.cs` 中查询和 MCP 渲染混在一起；
- 生命周期、DI、索引线程和 UI 线程容易耦合；
- 不利于以后增加浏览器版或多进程架构。

### 路线 C：抽取 Application/Query 层

建议的长期结构：

```text
Indexing / Storage
        │
        ▼
SourceGraph.Application
        ├─ WorkspaceService
        ├─ ScopeService
        ├─ SymbolQueryService
        ├─ SearchService
        ├─ ReferenceQueryService
        ├─ PathQueryService
        ├─ DiagnosticsQueryService
        ├─ SourceFileService
        └─ IndexStatusService
               │
       ┌───────┴────────┐
       ▼                ▼
   MCP Adapter       HTTP/IPC Adapter
       │                │
       ▼                ▼
   AI 客户端         浏览器/桌面 UI
```

优点：

- 查询逻辑只有一份；
- MCP 和 UI 分别只是协议适配器；
- UI 不依赖 `CallToolResult`；
- 可以返回纯 DTO；
- 便于增加 HTTP、WebSocket、Named Pipe 或其他本地 IPC；
- 测试 Application service 比测试协议输出更直接。

缺点：

- 前期需要渐进式重构；
- 不能一次性大改所有 MCP 工具；
- 必须设计兼容层，保持现有 49 个工具行为稳定。

请重点判断是否应采用：

> 第一阶段以 MCP 子进程快速验证 UI；同时建立 Application 层，逐步把高频查询从 MCP 工具类中抽出。

---

## 十四、期望的第一版 UI

### 14.1 工作区首页

显示：

- 当前仓库；
- solution/project/scope；
- scope 状态；
- 文件、符号、引用、边和诊断数量；
- 最后索引时间；
- 当前索引进度；
- failed projects/files；
- embedding 状态；
- stale、partial、degraded 提示。

### 14.2 全局搜索

统一入口支持：

- 名称/FQN/签名搜索；
- 自然语言搜索；
- annotation 搜索；
- 文件路径搜索；
- kind、scope、accessibility 过滤；
- generated code 开关；
- 最近查询；
- 键盘导航。

### 14.3 文件与代码阅读器

布局可以参考 IDE：

```text
┌──────────────┬────────────────────────────┬──────────────────┐
│ 文件/符号树 │ Monaco 只读代码阅读器      │ 当前符号详情     │
│              │                            │ callers/callees  │
│              │                            │ tests/diagnostics │
└──────────────┴────────────────────────────┴──────────────────┘
```

需要：

- 点击搜索结果定位到行列；
- 当前符号高亮；
- 点击引用跳转；
- 前进/后退导航历史；
- breadcrumb；
- index SHA 与磁盘 SHA 不一致提示；
- 大文件分段加载策略。

### 14.4 符号详情页

显示：

- name/FQN/canonical key；
- kind、signature、accessibility、modifiers；
- documentation；
- 定义位置；
- container 和 members；
- references；
- callers/callees；
- implementations/overrides；
- tests；
- diagnostics；
- Git blame；
- annotations；
- resource links。

### 14.5 图浏览器

至少支持：

- 一跳 neighborhood；
- 多跳 path；
- relation 类型过滤；
- 按语言域分色；
- 节点折叠；
- 点击节点打开源码；
- 点击边查看 occurrence evidence；
- 同一逻辑边多 evidence 列表；
- 截断提示；
- 渐进加载而不是一次渲染整个仓库。

### 14.6 执行路径页

输入：

- 起点；
- 可选终点；
- scope；
- relation 模式或 execution profile；
- max depth/path/node。

结果用时间线或分段图展示：

```text
UI → Command/Event → Managed → gRPC → Server → P/Invoke → Native
```

每一跳可展开：

- 关系名称；
- confidence；
- producer；
- 文件和 range；
- occurrence metadata；
- 完整源码片段；
- “为什么认为这条边成立”。

### 14.7 诊断与专项分析

统一诊断页：

- Roslyn warnings/errors；
- WPF Binding/Command/Resource；
- WPF event/thread；
- gRPC contract；
- P/Invoke/ABI；
- scope/index failures。

支持按 severity、code、project、文件和领域过滤。

### 14.8 索引管理

提供：

- `verify_scope`；
- `reconcile_drift` dry run；
- 应用 drift reconciliation；
- minimal repair；
- rebuild；
- embedding status/pull/remove/verify；
- usage/heal log 查看。

破坏性操作必须：

- 明确标记；
- 显示影响范围；
- 二次确认；
- 显示执行进度；
- 显示是否可以恢复以及 archive 路径。

---

## 十五、需要重点处理的产品语义

### 15.1 不完整结果

UI 不能把下面状态都显示成空白页：

- 真正没有结果；
- scope 还在 indexing；
- compilation error；
- project load failure；
- gRPC linker partial；
- Native 未授权；
- stale retained-last-good；
- 查询发生时图版本改变；
- max depth/path/node 截断；
- evidence 超限；
- 起点或终点歧义。

需要设计统一状态模型，例如：

```ts
type ResultCompleteness =
  | "complete"
  | "partial"
  | "stale"
  | "truncated"
  | "ambiguous"
  | "indexing"
  | "degraded";
```

但请判断是否应使用更丰富的组合模型，而不是单一枚举，因为 partial、stale、truncated 可能同时出现。

### 15.2 “不存在”的权威性

执行路径结果有 `absence_authoritative`。

例如：

- 返回了路径：路径仍然是有证据的；
- 没有返回路径且 `absence_authoritative=true`：在当前静态分析范围内可以较有把握地说没找到；
- 没有返回路径且 `absence_authoritative=false`：只能说当前没有形成完整证据，不能说不存在。

UI 必须用人类可理解的语言解释。

### 15.3 Confidence

关系证据分为：

- Exact
- Semantic
- Inferred

路径整体 confidence 不能高于最弱 hop。

图 UI 应避免把三类边画得完全一样。

---

## 十六、安全与隐私约束

当前默认硬排除包括：

```text
bin obj .vs Debug Release Images PatientData Database Logs
.git .sourcegraph node_modules
*.dcm *.jpg *.jpeg *.png
```

路径策略同时检查 lexical path 和物理路径，处理 symlink、junction 和 reparse point。

未来 UI/API 必须延续同样的边界。

现有残余风险：

- MSBuild evaluation、analyzer、source generator 仍可能在主机权限下执行；
- 插件 `AssemblyLoadContext` 只是依赖隔离，不是权限隔离；
- Native worker 是进程隔离，不是 OS 级沙箱；
- SQLite、日志、MCP transcript 可能包含源码路径、符号和证据；
- 本地运行不等于匿名化；
- 如果以后开放远程访问，需要重新设计认证、授权、仓库隔离和敏感信息策略。

第一版应默认：

- 只监听 loopback；
- 不允许任意远程连接；
- 不允许 API 传入任意磁盘绝对路径；
- 所有文件操作绑定已打开的 repository/scope；
- 明确标识并限制修改状态的操作。

---

## 十七、当前已知技术限制

- 静态分析无法完整覆盖反射、动态代理、运行时 DI、任意 delegate/function pointer；
- TypeScript 当前主要依赖 tree-sitter，跨文件语义有限；
- WPF 动态 DataContext、动态资源和复杂 converter 会保守返回 unknown；
- protobuf baseline 是本地首次完整观察，不是组织级 API registry；
- Native/ABI 只对配置的 target、architecture、pack 和 compiler arguments 有效；
- scope 间没有真正的图边；
- 底层 SQLite schema 不是 UI 公共合同；
- 现有 MCP 工具多为 limit 型接口，缺少统一 cursor pagination；
- 当前没有完整源码正文服务；
- 当前没有统一的 UI 实时事件协议；
- 当前很多工具把 query、DTO、Markdown 和 MCP 组装混在同一静态方法中。

---

## 十八、已发现的文档漂移

规划时不要完全相信旧 README：

1. README 部分位置仍写 `find_by_attribute`，当前实际实现对应 `find_by_annotation`；
2. `ScopeConfigLoader` 已支持 `language` 和 `enrichment.lsp`，但发布的 JSON Schema 尚未完全同步；
3. 旧架构文档主要描述固定 Command 八跳链，当前分支已经增加 event、schedule、dispatch 和 interface dispatch；
4. UI 前最好从实际 MCP `tools/list` 和结构化 DTO 生成一份机器可验证的接口清单。

---

## 十九、当前验证状态

- Git 工作树干净；
- 当前分支与远程同步；
- Release 可执行文件报告版本：
  `0.9.0+63c132b5cc468ba80821248a90f5f841b7f54fb7`；
- 当前运行时为 `.NET 10.0.9`；
- 针对当前分支重点能力运行了：
  - `SemanticPipelineFingerprintTests`
  - `TraceCallPathToolsTests`
  - `VersionInfoTests`
- 34 个专项测试全部通过，0 失败；
- 全仓库约有 1,543 个测试声明；
- 本次检查中全量测试未在工具时限内完成，所以不能声称全量测试已通过。

当前仓库已有一个本地索引快照：

- 552 个文件；
- 8,663 个符号；
- 52,903 个引用；
- 10,659 条逻辑边；
- SQLite 约 31 MB。

这个快照早于当前分支，启动当前服务时可能因 semantic pipeline fingerprint 改变而冷重建。

---

## 二十、请你重点回答和规划的问题

请不要只给泛泛建议。请结合上述现有架构，分阶段回答：

### 20.1 产品范围

1. 第一版 MVP 应包含哪些页面和核心用户流程？
2. 哪些能力应推迟，避免第一版变成 IDE 重写？
3. 主要用户是“阅读陌生代码的人”，应该怎样组织信息层级？
4. 搜索、文件阅读和调用图三者的主导航关系是什么？

### 20.2 技术选型

请比较并给出明确建议：

- WPF
- Avalonia
- Electron
- Tauri
- 本地 ASP.NET Core + 浏览器
- 其他更合适方案

比较维度至少包括：

- 与现有 .NET 后端集成成本；
- Windows 优先和未来跨平台；
- Monaco 集成；
- 图可视化生态；
- 安装包大小；
- 子进程与 IPC；
- 自动更新；
- 调试体验；
- UI 开发效率；
- 长期维护；
- 将来支持远程/多用户的迁移成本。

### 20.3 后端接入

请判断：

1. MVP 是否先让 UI 启动 `sourcegraph-mcp serve` 子进程并使用 MCP stdio？
2. 是否应该立即抽取 `SourceGraph.Application`？
3. 哪些查询最先从 `GraphTools.cs` 提取？
4. MCP、HTTP、UI 三层 DTO 怎样划分？
5. 应选 MCP stdio、Named Pipe、Unix Domain Socket、loopback HTTP 还是混合模式？
6. 如何保持现有 49 个 MCP 工具完全兼容？

### 20.4 API 与 DTO

请设计建议的：

- Repository DTO
- Scope DTO
- File DTO
- SourceTextSlice DTO
- Symbol DTO
- Reference DTO
- Edge DTO
- EdgeEvidence DTO
- GraphNeighborhood DTO
- Path DTO
- Diagnostic DTO
- IndexStatus DTO
- QueryCompleteness DTO
- Pagination DTO
- Push event DTO

需要说明：

- 哪些字段来自现有数据库；
- 哪些需要新增；
- canonical key 和每 scope 数字 id 的使用边界；
- 如何表达 partial/stale/truncated/ambiguous；
- 如何做版本兼容。

### 20.5 源码阅读服务

请详细规划：

- 文件树如何生成；
- 文件正文如何安全读取；
- 大文件如何分段；
- 如何校验磁盘 SHA 与索引 SHA；
- 如何从 symbol range 跳转；
- 如何防止路径穿越；
- 如何处理 generated 虚拟文档；
- 如何处理文件已删除或已改变；
- 是否需要 LSP 或 TextMate 做高亮；
- Monaco 与后端 symbol range 如何同步。

### 20.6 图可视化

请建议：

- 使用哪种前端图组件；
- neighborhood 和 path 应使用不同视图还是同一组件；
- 大图如何渐进加载；
- 如何防止“毛线团”；
- relation、语言域和 confidence 如何编码；
- edge evidence 如何交互展示；
- 如何表示 truncation 和 incomplete；
- 是否需要保存用户展开状态。

### 20.7 实时索引状态

请规划：

- 冷索引进度；
- 每 scope 状态；
- 文件 watcher 更新；
- Git branch 切换；
- scope 配置变化；
- embedding 下载；
- repair/rebuild；
- error/heal 事件；
- UI 断线重连和状态恢复。

### 20.8 数据与性能

请讨论：

- 31 MB / 8,663 symbols 只是小规模样例，大型仓库如何设计；
- 搜索分页；
- 引用分页；
- 图查询缓存；
- SQLite 并发读写；
- WAL；
- UI 虚拟列表；
- Monaco 文件缓存；
- 图节点和 evidence 上限；
- 多 scope fan-out；
- 索引和 UI 是否必须分进程。

### 20.9 安全

请给出第一版本地应用的威胁模型：

- 恶意仓库；
- MSBuild/source generator；
- 插件；
- Native worker；
- 路径穿越；
- loopback API 被其他本机进程调用；
- 日志和数据库泄露；
- 自动下载 embedding；
- 未来远程访问。

### 20.10 测试与交付

请规划：

- Application service 单元测试；
- API contract 测试；
- MCP 兼容测试；
- UI component 测试；
- Playwright/E2E；
- 大仓库性能基准；
- Windows/macOS/Linux 打包；
- 安装后首次运行；
- 崩溃恢复；
- 数据库升级；
- 自动更新。

---

## 二十一、希望你最终交付的规划文档结构

请最终整理为：

1. 产品目标与非目标；
2. 三到五个核心用户画像和使用流程；
3. MVP 功能清单；
4. 第二阶段、第三阶段功能；
5. 推荐技术选型和否决理由；
6. 目标系统架构图；
7. 进程模型和通信方式；
8. 模块与项目目录规划；
9. API/DTO 初稿；
10. 数据流和状态机；
11. 关键 UI 信息架构和页面草图；
12. 渐进式重构步骤；
13. 里程碑和每个里程碑的验收标准；
14. 风险清单；
15. 需要我进一步确认的问题；
16. 第一批应创建的 issue/任务列表，按依赖顺序排列。

请明确区分：

- 现有能力；
- 可直接复用能力；
- 必须重构的地方；
- UI 新增能力；
- MVP 必需；
- 可以推迟；
- 你基于现有信息做出的假设。

如果你认为某项需求不合理，请说明原因并提出替代方案。不要为了显得完整而把第一版规划成完整 IDE。
