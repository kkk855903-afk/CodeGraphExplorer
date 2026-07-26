# Code Graph Explorer 快速开始

此候选版面向 64 位 Windows，采用免安装便携包。应用、ASP.NET Core
Host、Sourcegraph MCP 和 .NET 运行时均在压缩包内；启动时不需要 Visual
Studio、.NET SDK、Node.js、Vite、命令行或外部浏览器。系统必须已有
Microsoft Edge WebView2 Evergreen Runtime。

## 五分钟完成第一条路径

1. 将 `CodeGraphExplorer-0.1.0-rc.1-win-x64.zip` 解压到普通用户可写目录。
   不要直接从压缩包内运行。
2. 双击 `DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe`。
3. 在自动出现的文件选择器中选择一个 `.sln` 或 `.slnx`。首次索引期间保持
   应用打开；顶部会持续显示 scope 的 `indexing`、`partial` 或就绪状态。
4. 右上角的 **语言 / Language** 选择器可在中文和 English 间即时切换；选择会
   保存在本机，下次启动继续使用。
5. 选择 **起点 / Start**，按名称、限定名、签名或文件搜索入口。重载或同名候选出现
   时，根据项目、语言、kind 和源码范围明确选择，不要跳过消歧。
6. 选择 **终点 / Target**，或使用推荐终点；选择最短、最高置信度或关键边界优先，
   然后运行路径。
7. 在关键步骤、关系图和架构小地图之间切换。选择步骤可查看证据；分支、断点、
   async、事件、gRPC、P/Invoke 和 native 边界都有文字标记。
8. 需要保留结果时选择 **保存 / Save**。在 **已保存 / Saved** 中可重新验证、复制、记录说明
   或导出已脱敏的 Markdown。

`MedInteropChain` 的本机验收从打开解决方案到完整八跳链低于五分钟。实际项目的
首次时间取决于项目数量和本机 I/O；如果 scope 仍是 `partial`，空结果不能解释为
“没有关系”。

## 完整性与校验

在 PowerShell 中验证下载内容：

```powershell
Get-FileHash .\CodeGraphExplorer-0.1.0-rc.1-win-x64.zip -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

两处 SHA-256 必须一致。候选包中的 `VERSION` 是应用版本；仓库
`artifacts/desktop/manifest.json` 是逐文件大小和 SHA-256 清单。

## WebView2 诊断

双击启动出现 WebView2 缺失错误时，安装 Microsoft 的 Evergreen Runtime。也可在
PowerShell 中运行：

```powershell
.\DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe --check-webview2
$LASTEXITCODE
```

退出码 `0` 表示可用，`2` 表示缺少 Runtime。安装来源和离线方案见
[故障诊断](troubleshooting.md)。

## 便携升级与卸载

- 升级：退出应用，保留旧压缩包作为回滚点，将新版本解压到新目录，验证保存路径
  后再删除旧目录。不要把新旧版本文件混合覆盖。
- 卸载：退出应用后删除解压目录。
- 默认卸载保留 `%LocalAppData%\DevBitsLab\CodeGraphExplorer` 中的保存路径、历史
  和偏好。只有确认不需要恢复时才手工删除该目录。

隐私与数据边界见 [隐私说明](privacy.md)。
