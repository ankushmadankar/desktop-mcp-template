using DesktopMcp.Protocol;
using DesktopMcp.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

// One generic MCP server for every app: the tools come from the app's bridge at run time.
// The app name picks the connection file %LOCALAPPDATA%\DesktopMcp\<app>\bridge.json.
// Give it as "--app <name>" or in the DESKTOP_MCP_APP environment variable; it must match the name the app uses for its bridge.
var appName = GetAppName(args) ?? Environment.GetEnvironmentVariable("DESKTOP_MCP_APP");
if (string.IsNullOrWhiteSpace(appName))
{
	await Console.Error.WriteLineAsync("Usage: desktop-mcp --app <app name>   (or set DESKTOP_MCP_APP)");
	return 2;
}

BridgeConnectionFile.ValidateAppName(appName);

var builder = Host.CreateApplicationBuilder(args);

// stdout carries the MCP messages, so every log line must go to stderr.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton(new BridgeClientOptions(appName));
builder.Services.AddSingleton<BridgeClient>();
builder.Services.AddSingleton<BridgeTools>();
builder.Services
	.AddMcpServer(o =>
	{
		o.ServerInfo = new Implementation { Name = "desktop-mcp", Version = typeof(BridgeTools).Assembly.GetName().Version?.ToString() ?? "0.0.0" };
		// The tools change when the app turns its bridge on or off; the server says so with notifications/tools/list_changed.
		o.Capabilities = new ServerCapabilities { Tools = new ToolsCapability { ListChanged = true } };
	})
	.WithStdioServerTransport()
	.WithListToolsHandler((context, cancellationToken) =>
		context.Services!.GetRequiredService<BridgeTools>().ListToolsAsync(context, cancellationToken))
	.WithCallToolHandler((context, cancellationToken) =>
		context.Services!.GetRequiredService<BridgeTools>().CallToolAsync(context, cancellationToken));

await builder.Build().RunAsync();
return 0;

static string? GetAppName(string[] args)
{
	var index = Array.IndexOf(args, "--app");
	return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
