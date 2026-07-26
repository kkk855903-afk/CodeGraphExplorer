# 故障诊断

## 应用无法显示界面

先运行 `--check-webview2`。退出码 `2` 表示缺少 Microsoft Edge WebView2
Runtime。本候选采用自动更新的 Evergreen 模式，不在压缩包内重复携带 Runtime。
在线或离线安装器应只从 Microsoft 的
[WebView2 分发说明](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)
进入；安装后重新启动应用。

如果退出码为 `0`，确认压缩包已完整解压，且 `wwwroot\index.html`、
`mcp\sourcegraph-mcp.exe` 和主程序位于原有相对位置。不要单独移动 exe。

## 选择 solution 后一直索引

- 首次索引大型 solution 可能需要数分钟。查看 scope 状态和失败摘要。
- 关闭占用 solution 或图数据库的旧进程，再重试。
- 确认源码目录可读，应用数据目录可写，磁盘空间充足。
- SDK 风格、C++、生成代码或特殊工作负载可能需要项目本身使用的构建工具链才能
  获得完整投影；应用仍会明确显示 `partial`，不会把空结果伪装成确定结论。
- 如果图数据库疑似损坏，退出应用，先备份后删除对应 graph 数据库，让应用重建。
  不要删除独立的 `app.db`，否则会丢失保存路径。

## 搜索不到符号或路径断开

1. 检查 scope 是否为 `partial`、`degraded` 或被截断。
2. 用文件名或限定名缩小搜索；确认重载、同名类型和多实现的候选。
3. 放宽 `maxDepth` 或 `maxCandidates`，检查 `mustPass` 和排除模块。
4. 阅读最后解析节点、候选下一跳和断点理由。手工补边始终标为 `manual`。
5. 源码比索引新时先重新索引或重新验证保存路径。

## Host 或 MCP 异常退出

关闭主窗口后，主程序拥有的 Host 和 MCP 应在 20 秒内退出。若任务管理器仍显示
`sourcegraph-mcp.exe`：

1. 记录应用版本、solution、scope 状态和最后操作；
2. 结束该残留进程；
3. 重新启动并检查应用数据目录权限；
4. 用候选包同目录的 `docs\goal-10-hardening.md` 查看故障注入和发布阻断条件。

## IDE 打开失败

IDE 桥只允许 Visual Studio、Rider 和 VS Code，并再次验证 scope、文件、行列和
可执行文件。确认目标 IDE 已安装且文件仍在授权 scope 内。失败不会回退到任意
shell 命令；可从证据面板复制相对路径后手工打开。

## 收集可分享的诊断

可分享版本号、scope 完整性、错误类别、计数和耗时。不要分享源码、绝对用户路径、
会话令牌、`app.db` 或包含业务名称的导出文件。候选包校验问题应同时提供
`SHA256SUMS.txt` 与本机 `Get-FileHash` 结果。
