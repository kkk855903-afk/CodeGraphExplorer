# Goal 4 desktop vertical slice

The Windows entry point owns one in-process ASP.NET Core host and one WebView2
window. The host binds to an operating-system-selected loopback port, creates a
256-bit per-launch token, and passes only the API origin and token to React in
the initial URL fragment. React removes that fragment immediately and sends the
token in `X-SourceGraph-Session` for `/api/v1` calls.

API requests are accepted only when the token, exact `Host`, and approved
`Origin` match the current desktop session. A production same-origin request
without an `Origin` header must carry `Sec-Fetch-Site: same-origin`. Development
CORS preflight is restricted to the configured Vite origin.

## Resource modes

- Production/source mode serves the built React `dist` directory through the
  in-process host.
- Development mode is enabled only by
  `CODE_GRAPH_EXPLORER_DEV_ORIGIN`; WebView2 navigates to that exact Vite origin
  while API calls continue to use the random loopback host.

The WPF bridge currently accepts only the literal `desktop.handshake` message.
React has no file-system or process primitive. Startup failures and a missing
WebView2 Runtime are shown in the native error surface so diagnostics do not
depend on the web application.

## Lifecycle evidence

`DesktopHostSmokeTests` starts the real host and MCP server against
`MedInteropChain`, executes an authenticated managed golden-path query, closes
the host, verifies that its port is unavailable, and removes the temporary MCP
database. A second test runs the packaged entry point in headless smoke mode.
API security tests cover missing/wrong tokens, host and origin rejection,
approved preflight, and production static-resource fallback.
