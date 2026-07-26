# Code Graph Explorer

Code Graph Explorer is a local Windows desktop application for exploring
evidence-backed execution paths produced by
[`sourcegraph-mcp`](https://github.com/kkk855903-afk/DevBitsLab.Mcp.SourceGraph).
It combines a React interface, a local ASP.NET Core API, WPF WebView2, and a
managed MCP child process.

## Run the portable package

1. Extract the complete `CodeGraphExplorer-*-win-x64.zip` archive.
2. Run `DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe`.
3. Select a `.sln` or `.slnx` file.

The package includes the .NET runtime and `sourcegraph-mcp`. Microsoft Edge
WebView2 Evergreen Runtime is the only separately installed runtime
prerequisite. See [the quick start](docs/quick-start.md) for details.

## Build from source

The desktop repository and SourceGraph repository are sibling checkouts.
SourceGraph is pinned by `eng/sourcegraph.lock.json`.

```powershell
.\eng\bootstrap-sourcegraph.ps1
$env:SOURCEGRAPH_MCP_REPO_ROOT = '..\DevBitsLab.Mcp.SourceGraph'
.\eng\desktop\verify.ps1
```

Use `-SourceGraphRoot` when the sibling checkout has a different local folder
name. Build output, source indexes, model caches, and portable archives are not
committed.

## Package

```powershell
.\eng\desktop\package.ps1 -SourceGraphRoot ..\DevBitsLab.Mcp.SourceGraph
```

The package runs MCP with embeddings disabled. Name-based search, indexing,
source evidence, and cross-language path analysis do not require an embedding
model.

## License

Released under the [MIT License](LICENSE).
