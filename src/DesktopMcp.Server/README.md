# desktop-mcp

A generic MCP server (stdio) for desktop apps that host a `DesktopMcp.Bridge`. It reads the app's operations at run time and offers them as MCP tools, plus `bridge_status`.

```powershell
dotnet tool install -g DesktopMcp.Server
claude mcp add my-app -- desktop-mcp --app MyApp
```

`--app` must match the app name the app uses for its bridge. The tools are listed even while the app is closed (from a cache); calling one then says the app is not running. When the app turns its bridge on or off, the server sends `notifications/tools/list_changed`.
