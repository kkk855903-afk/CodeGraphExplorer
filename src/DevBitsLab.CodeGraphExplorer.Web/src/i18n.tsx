import {
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import {
  I18nContext,
  interpolate,
  type I18nValue,
  type Language,
} from "./i18n-context";

const storageKey = "code-graph-explorer.language";

const zhCN: Record<string, string> = {
  "Language": "语言",
  "English": "English",
  "Chinese": "中文",
  "Startup failed": "启动失败",
  "Code Graph Explorer could not load": "Code Graph Explorer 无法加载",
  "Connecting to the local evidence graph…": "正在连接本地证据图…",
  "Execution path": "执行路径",
  "Saved investigations": "已保存的分析",
  "Primary": "主导航",
  "Path": "路径",
  "Evidence": "证据",
  "Definition": "定义",
  "Saved": "已保存",
  "Scope": "作用域",
  "No scope": "无作用域",
  "Index": "索引",
  "Projects": "项目",
  "Unknown": "未知",
  "Index is partial; results may be incomplete.": "索引不完整，结果可能有缺失。",
  "Start": "起点",
  "Target": "终点",
  "Choose with Ctrl+K": "使用 Ctrl+K 选择",
  "Choose or recommend a terminal": "选择终点或让系统推荐",
  "Recent": "最近使用",
  "Recommend terminal": "推荐终点",
  "Run selected path": "运行所选路径",
  "Cancel query": "取消查询",
  "Strategy": "策略",
  "Shortest": "最短路径",
  "Highest confidence": "最高置信度",
  "Key boundaries": "关键边界优先",
  "HighestConfidence": "最高置信度",
  "KeyBoundaries": "关键边界优先",
  "Depth": "深度",
  "Candidates": "候选数",
  "Must pass": "必须经过",
  "module or canonical key": "模块或规范键",
  "Exclude modules": "排除模块",
  "Recommended terminals": "推荐终点",
  "Golden path": "黄金路径",
  "Preset golden query": "预设黄金查询",
  "{count} visible steps": "{count} 个可见步骤",
  "Breakpoint": "断点",
  "Path candidates": "路径候选",
  "No evidence-backed path exists within the selected constraints.":
    "在当前约束内不存在有证据支持的路径。",
  "No path is proven yet; the partial or truncated index cannot make an authoritative absence claim.":
    "尚未证明存在路径；索引不完整或已截断，因此不能权威地断言路径不存在。",
  "Selected step": "所选步骤",
  "No step selected": "未选择步骤",
  "Role": "角色",
  "Boundary": "边界",
  "Relation": "关系",
  "Entry": "入口",
  "Confidence": "置信度",
  "Exact": "精确",
  "Location": "位置",
  "Completeness": "完整性",
  "Partial": "部分",
  "Truncated": "已截断",
  "Absence authoritative": "不存在结论可信",
  "First-step evidence": "首步证据",
  "No occurrence evidence returned.": "未返回出现位置证据。",
  "Why this rank": "排名原因",
  "Desktop load failed.": "桌面数据加载失败。",
  "Path query failed.": "路径查询失败。",
  "Path query cancelled.": "路径查询已取消。",
  "Finding recommended terminals…": "正在查找推荐终点…",
  "No terminal can be recommended until indexing completes.":
    "索引完成前无法可靠地推荐终点。",
  "No evidence-backed terminal was found from this start.":
    "从当前起点未找到有证据支持的终点。",
  "Select a start and target to run a path query.":
    "请选择起点和终点，然后运行路径查询。",
  "Resize scope and path panels": "调整作用域与路径面板宽度",
  "Resize path and evidence panels": "调整路径与证据面板宽度",
  "Review the scope completeness warning before widening query limits.":
    "扩大查询限制前，请先检查作用域完整性警告。",
  "Suggested action: {label}": "建议操作：{label}",
  "Ready": "就绪",
  "Starting": "正在启动",
  "Indexing": "索引中",
  "Degraded": "已降级",
  "Cancelled": "已取消",
  "Completed": "已完成",
  "Failed": "失败",
  "ready": "就绪",
  "Ok": "正常",
  "complete": "完整",
  "partial": "部分",
  "indexing": "索引中",
  "degraded": "已降级",
  "unknown": "未知",
  "true": "是",
  "false": "否",
  "Workspace": "工作区",
  "WORKSPACE": "工作区",
  "method": "方法",
  "METHOD": "方法",
  "class": "类",
  "interface": "接口",
  "property": "属性",
  "field": "字段",
  "event": "事件",
  "enum": "枚举",
  "struct": "结构",
  "namespace": "命名空间",
  "csharp": "C#",
  "xaml": "XAML",
  "cpp": "C++",
  "code": "代码",
  "UI entry": "界面入口",
  "native code": "原生代码",
  "gRPC boundary": "gRPC 边界",
  "P/Invoke boundary": "P/Invoke 边界",
  "implementation choice": "实现选择",
  "next": "下一步",
  "calls": "调用",
  "binds-path": "绑定路径",
  "command-executes": "命令执行",
  "grpc-calls": "gRPC 调用",
  "rpc-dispatches-to": "RPC 分派至",
  "pinvoke-maps-to": "P/Invoke 映射至",
  "implements": "实现",
  "interface-dispatches-to": "接口分派至",
  "handles-event": "处理事件",
  "raises-event": "触发事件",
  "schedules": "调度",
  "awaits": "等待",
  "starts-process": "启动进程",
  "writes": "写入",
  "reads-file": "读取文件",
  "writes-file": "写入文件",
  "throws": "抛出异常",
  "catches": "捕获异常",
  "Semantic": "语义",
  "Inferred": "推断",
  "Runtime": "运行时",
  "Manual": "手工",
  "IndexIncomplete": "索引不完整",
  "AmbiguousSymbol": "符号有歧义",
  "ExcludedModule": "命中排除模块",
  "MissingWaypoint": "缺少必经点",
  "NoEvidence": "没有证据",
  "Path query accepted.": "路径查询已接受。",
  "Requesting evidence-backed candidates from MCP.":
    "正在从 MCP 请求有证据支持的候选路径。",
  "Path search stopped at an explained breakpoint.":
    "路径搜索已在可解释的断点处停止。",
  "MCP reported a bounded/truncated search.": "MCP 报告查询已达到限制或被截断。",
  "Path query completed.": "路径查询已完成。",
  "No path returned.": "未返回路径。",
  "Review incomplete projections before concluding no path.":
    "在断定没有路径前，请先检查不完整的投影。",
  "Choose another endpoint or inspect dynamic dispatch.":
    "请选择其他终点或检查动态分派。",
  "No complete path was returned, but the index or query was incomplete; absence is not authoritative.":
    "未返回完整路径，但索引或查询并不完整，因此不能确定路径不存在。",
  "Review failed projections or increase query limits.":
    "请检查失败的投影，或提高查询限制。",
  "No evidence-backed path exists in the complete indexed universe.":
    "完整索引范围内不存在有证据支持的路径。",
  "Select one exact canonical symbol.": "请选择一个准确的规范符号。",
  "Allow the excluded module or choose another target.":
    "请允许被排除的模块，或选择其他终点。",
  "Select a reachable required waypoint.": "请选择一个可到达的必经点。",
  "mcp-order": "MCP 候选顺序",
  "Candidate order and weakest-hop confidence returned by trace_call_path.":
    "依据 trace_call_path 返回的候选顺序和最弱一跳置信度。",
  "Locate symbol": "定位符号",
  "Locate a symbol": "定位符号",
  "Selection role": "选择用途",
  "Close locator": "关闭定位器",
  "Partial scope — candidates may be missing; no empty result is authoritative.":
    "作用域不完整——候选可能缺失，空结果不能作为确定结论。",
  "Name, qualified name, signature, or file:Service.cs":
    "名称、限定名、签名，或 file:Service.cs",
  "Symbol search": "符号搜索",
  "Recent queries": "最近查询",
  "Searching indexed symbols…": "正在搜索已索引符号…",
  "No indexed symbol matched.": "没有匹配的已索引符号。",
  "No candidate yet; this index is incomplete.": "暂无候选；当前索引不完整。",
  "{count} candidates — choose the exact declaration.":
    "找到 {count} 个候选——请选择准确声明。",
  "Symbol candidates": "符号候选",
  "Set start": "设为起点",
  "Set target": "设为终点",
  "Advanced identity": "高级标识",
  "Load more": "加载更多",
  "↑↓ navigate · Enter select · Esc close": "↑↓ 导航 · Enter 选择 · Esc 关闭",
  "start": "起点",
  "target": "终点",
  "Search failed.": "搜索失败。",
  "Path view": "路径视图",
  "steps": "步骤",
  "list": "列表",
  "graph": "关系图",
  "Full path": "完整路径",
  "Compressed path": "压缩路径",
  "Hide allowed wrappers": "隐藏允许折叠的包装层",
  "hidden": "个隐藏节点",
  "pin": "固定",
  "Pin {name}": "固定 {name}",
  "Laying out…": "正在布局…",
  "Showing {count} nodes": "显示 {count} 个节点",
  "Graph layout unavailable; use the list view.": "关系图布局不可用，请使用列表视图。",
  "Path relationship graph": "路径关系图",
  "{name}, {role}, {boundary} boundary": "{name}，{role}，{boundary}边界",
  "Graph limited to {limit} of {count} nodes.":
    "关系图限制为 {count} 个节点中的前 {limit} 个。",
  "Continue with next 100": "继续显示后 100 个",
  "Path architecture map": "路径架构图",
  "Architecture context": "架构上下文",
  "{prefix} shared prefix steps · {suffix} shared suffix steps · {branches} branches":
    "公共前缀 {prefix} 步 · 公共后缀 {suffix} 步 · {branches} 个分支",
  "{count} steps": "{count} 步",
  "Path breakpoint": "路径断点",
  "Candidate next: {name}": "候选下一步：{name}",
  "Continue from {name}": "从 {name} 继续",
  "In-process": "进程内",
  "Application": "应用",
  "Framework": "框架",
  "Infrastructure": "基础设施",
  "UnknownRole": "未知角色",
  "None": "无",
  "Interface": "接口",
  "Conditional": "条件",
  "Async": "异步",
  "Event": "事件",
  "Process": "进程",
  "Grpc": "gRPC",
  "PInvoke": "P/Invoke",
  "Native": "原生",
  "StateChange": "状态变更",
  "InputOutput": "输入/输出",
  "Exception": "异常",
  "Source preview failed.": "源码预览失败。",
  "Read-only source evidence": "只读源码证据",
  "IDE opening is available only in the desktop app.": "仅桌面应用支持在 IDE 中打开。",
  "Opening in IDE…": "正在 IDE 中打开…",
  "Select a path step to view source evidence.": "请选择路径步骤以查看源码证据。",
  "Source evidence": "源码证据",
  "Evidence occurrences": "证据位置",
  "Loading source…": "正在加载源码…",
  "This file is newer than the index; the highlighted range may be stale.":
    "此文件比索引更新，高亮范围可能已过期。",
  "File": "文件",
  "Version": "版本",
  "Open at line": "在对应行打开",
  "Saved paths and history": "保存路径与历史",
  "Current result": "当前结果",
  "Save this path": "保存此路径",
  "Name": "名称",
  "Notes": "备注",
  "Optional investigation notes": "可选的分析备注",
  "Git revision": "Git 版本",
  "Optional commit SHA": "可选的提交 SHA",
  "Optional manual metadata": "可选手工元数据",
  "Manual relation from": "手工关系起点",
  "Manual relation to": "手工关系终点",
  "Manual relation label": "手工关系标签",
  "From canonical key": "起点规范键",
  "To canonical key": "终点规范键",
  "User-authored label": "用户填写的标签",
  "Save current path": "保存当前路径",
  "Reusable investigations": "可复用的分析",
  "Saved paths": "已保存路径",
  "No saved paths yet.": "还没有保存路径。",
  "Rename {name}": "重命名 {name}",
  "Open": "打开",
  "Rename": "重命名",
  "Unfavorite": "取消收藏",
  "Favorite": "收藏",
  "Copy": "复制",
  "Revalidate": "重新验证",
  "Accept update": "接受更新",
  "Export": "导出",
  "Delete": "删除",
  "{status}: {missing} missing, {added} added":
    "{status}：缺失 {missing} 个，新增 {added} 个",
  "Include short evidence metadata": "包含简短证据元数据",
  "Include relative paths": "包含相对路径",
  "Markdown export": "Markdown 导出",
  "Local privacy": "本地隐私",
  "Query history": "查询历史",
  "Keep local query history": "保留本地查询历史",
  "Clear history": "清空历史",
  "Load failed": "加载失败",
  "Working…": "处理中…",
  "Action failed": "操作失败",
  "Path saved.": "路径已保存。",
  "Saved path opened.": "已打开保存路径。",
  "Path renamed.": "路径已重命名。",
  "Favorite updated.": "收藏状态已更新。",
  "Path copied.": "路径已复制。",
  "Revalidation complete.": "重新验证完成。",
  "Current path accepted.": "已接受当前路径。",
  "Markdown generated.": "Markdown 已生成。",
  "Path deleted.": "路径已删除。",
  "History enabled.": "历史记录已启用。",
  "History disabled.": "历史记录已禁用。",
  "History cleared.": "历史记录已清空。",
};

export function LanguageProvider({ children }: { children: ReactNode }) {
  const [language, setLanguage] = useState<Language>(readLanguage);
  useEffect(() => {
    window.localStorage.setItem(storageKey, language);
    document.documentElement.lang = language;
  }, [language]);
  const value = useMemo<I18nValue>(() => ({
    language,
    setLanguage,
    t(message, parameters) {
      const translated = language === "zh-CN"
        ? translateZhCN(message)
        : message;
      return interpolate(translated, parameters);
    },
  }), [language]);
  return (
    <I18nContext.Provider value={value}>
      {children}
    </I18nContext.Provider>
  );
}

function translateZhCN(message: string): string {
  const exact = zhCN[message];
  if (exact) return exact;

  const candidate = /^Candidate (\d+) ranked\.$/.exec(message);
  if (candidate) return `候选路径 ${candidate[1]} 已完成排序。`;

  const continuation = /^Continue from (.+)$/.exec(message);
  if (continuation) return `从 ${continuation[1]} 继续`;

  const failure = /^Path query failed: (.+)\.$/.exec(message);
  if (failure) return `路径查询失败：${failure[1]}。`;

  const ambiguity = /^The (.+) selector matched multiple symbols\.$/
    .exec(message);
  if (ambiguity) return `${ambiguity[1]} 选择条件匹配到多个符号。`;

  const missingSymbol =
    /^No source symbol matches `(.+)`\. The relevant projections are partial, so this is not an authoritative current absence\.$/
      .exec(message);
  if (missingSymbol) {
    return `没有源码符号匹配 \`${missingSymbol[1]}\`。相关投影并不完整，因此不能据此确定该符号不存在。`;
  }

  return message;
}

function readLanguage(): Language {
  const stored = window.localStorage.getItem(storageKey);
  if (stored === "en" || stored === "zh-CN") return stored;
  return window.navigator.language.toLowerCase().startsWith("zh")
    ? "zh-CN"
    : "en";
}
