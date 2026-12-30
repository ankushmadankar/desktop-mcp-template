using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DesktopMcp.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DesktopMcp.Server;

/// <summary>
/// Turns the bridge's operations into MCP tools at run time, so one generic server works for every app.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The tool list comes from the app (<see cref="BridgeProtocolInfo.DescribeOperation"/>) and is cached on disk, so the tools are still
/// listed when the app is closed; calling one then says the app is not running.</item>
/// <item>The built-in <c>bridge_status</c> tool tells whether the app's bridge is on.</item>
/// <item>When the app turns its bridge on or off, the server sends <c>notifications/tools/list_changed</c>, so the client lists the tools again.</item>
/// </list>
/// </remarks>
internal sealed class BridgeTools : IDisposable
{
	internal const string StatusToolName = BridgeProtocolInfo.StatusToolName;

	private readonly BridgeClient _client;
	private readonly string _appName;
	private readonly string _cachePath;
	private readonly ILogger<BridgeTools> _logger;
	private readonly FileSystemWatcher? _watcher;
	private readonly Lock _lock = new();
	private IReadOnlyList<BridgeOperationInfo> _operations;
	private McpServer? _server;
	private Timer? _notifyTimer;

	public BridgeTools(BridgeClient client, BridgeClientOptions options, ILogger<BridgeTools> logger)
	{
		_client = client ?? throw new ArgumentNullException(nameof(client));
		_appName = (options ?? throw new ArgumentNullException(nameof(options))).AppName;
		_logger = logger ?? throw new ArgumentNullException(nameof(logger));

		var connectionPath = BridgeConnectionFile.GetPath(_appName);
		var folder = Path.GetDirectoryName(connectionPath)!;
		_cachePath = Path.Combine(folder, "tools-cache.json");
		_operations = ReadCache();

		try
		{
			Directory.CreateDirectory(folder);
			_watcher = new FileSystemWatcher(folder, Path.GetFileName(connectionPath))
			{
				NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
			};
			_watcher.Created += OnConnectionFileChanged;
			_watcher.Deleted += OnConnectionFileChanged;
			_watcher.Changed += OnConnectionFileChanged;
			// The app writes a temporary file and moves it into place, which is a rename.
			_watcher.Renamed += OnConnectionFileChanged;
			_watcher.EnableRaisingEvents = true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			// Without the watcher the client only misses the "list changed" hint; the tools still work.
			_logger.LogWarning(ex, "Cannot watch the bridge connection file.");
		}
	}

	public async ValueTask<ListToolsResult> ListToolsAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
	{
		Remember(context.Server);
		var operations = await GetOperationsAsync(refresh: true, cancellationToken).ConfigureAwait(false);

		var tools = new List<Tool> { CreateStatusTool() };
		tools.AddRange(operations.Select(CreateTool));
		return new ListToolsResult { Tools = tools };
	}

	public async ValueTask<CallToolResult> CallToolAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
	{
		Remember(context.Server);
		var name = context.Params?.Name ?? string.Empty;
		try
		{
			if (name == StatusToolName)
				return Text(await GetStatusAsync(cancellationToken).ConfigureAwait(false));

			var operation = await FindAsync(name, cancellationToken).ConfigureAwait(false) ?? throw new McpException(Texts.UnknownTool(name));
			var arguments = ToBridgeArguments(operation, context.Params?.Arguments);
			var timeout = operation.AnswerTimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
			return Text(await _client.CallAsync(operation.Name, arguments, cancellationToken, timeout).ConfigureAwait(false));
		}
		catch (McpException ex)
		{
			// A tool error the AI can read and act on, not a protocol failure.
			return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = ex.Message }] };
		}
	}

	public void Dispose()
	{
		_watcher?.Dispose();
		lock (_lock)
			_notifyTimer?.Dispose();
	}

	/// <summary>
	/// Makes the JSON Schema for a tool's arguments from the operation's parameters.
	/// </summary>
	internal static JsonElement BuildInputSchema(IReadOnlyList<BridgeParameter> parameters)
	{
		var properties = new JsonObject();
		var required = new JsonArray();
		foreach (var parameter in parameters)
		{
			properties[parameter.Name] = new JsonObject { ["type"] = parameter.Type, ["description"] = parameter.Description };
			if (parameter.Required)
				required.Add(parameter.Name);
		}

		var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
		if (required.Count > 0)
			schema["required"] = required;

		return JsonSerializer.SerializeToElement(schema);
	}

	/// <summary>
	/// Turns the JSON arguments into the text values the bridge expects. Only declared parameters pass; required ones must be there.
	/// </summary>
	internal static Dictionary<string, string> ToBridgeArguments(BridgeOperationInfo operation, IDictionary<string, JsonElement>? arguments)
	{
		var result = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var parameter in operation.Parameters)
		{
			if (arguments is null || !arguments.TryGetValue(parameter.Name, out var value) || value.ValueKind == JsonValueKind.Null)
			{
				if (parameter.Required)
					throw new McpException(Texts.MissingArgument(parameter.Name));
				continue;
			}

			result[parameter.Name] = value.ValueKind switch
			{
				JsonValueKind.String => value.GetString()!,
				JsonValueKind.True => "true",
				JsonValueKind.False => "false",
				JsonValueKind.Number => value.GetRawText(),
				_ => value.GetRawText(),
			};
		}

		return result;
	}

	internal static Tool CreateTool(BridgeOperationInfo operation) => new()
	{
		Name = operation.ToolName,
		Description = operation.Description,
		InputSchema = BuildInputSchema(operation.Parameters),
		Annotations = new ToolAnnotations
		{
			ReadOnlyHint = operation.ReadOnly,
			IdempotentHint = operation.Idempotent,
			// The bridge does not say whether a write only adds data, so tell the client the careful answer.
			DestructiveHint = operation.ReadOnly ? null : true,
		},
	};

	private Tool CreateStatusTool() => new()
	{
		Name = StatusToolName,
		Description = string.Create(
			CultureInfo.InvariantCulture,
			$"Tells whether the AI bridge in the desktop app '{_appName}' is on, and which operations it offers. Use it when another tool says the app is not running."),
		InputSchema = BuildInputSchema([]),
		Annotations = new ToolAnnotations { ReadOnlyHint = true, IdempotentHint = true },
	};

	private async Task<string> GetStatusAsync(CancellationToken cancellationToken)
	{
		try
		{
			var description = await _client.DescribeAsync(cancellationToken).ConfigureAwait(false);
			Store(description.Operations);
			return JsonSerializer.Serialize(new { app = _appName, running = true, operations = description.Operations.Select(o => o.ToolName) }, BridgeJson.Options);
		}
		catch (McpException ex)
		{
			return JsonSerializer.Serialize(new { app = _appName, running = ex is not BridgeNotRunningException, message = ex.Message }, BridgeJson.Options);
		}
	}

	/// <summary>
	/// Finds an operation by its tool name. Throws when the app cannot be asked, so the AI hears "not running" or "busy" and not "no such tool".
	/// </summary>
	internal async Task<BridgeOperationInfo?> FindAsync(string toolName, CancellationToken cancellationToken)
	{
		var found = (await GetOperationsAsync(refresh: false, cancellationToken).ConfigureAwait(false)).FirstOrDefault(o => o.ToolName == toolName);
		if (found is not null)
			return found;

		// The app may have more operations than the cached list: ask it once.
		var description = await _client.DescribeAsync(cancellationToken).ConfigureAwait(false);
		Store(description.Operations);
		return description.Operations.FirstOrDefault(o => o.ToolName == toolName);
	}

	private async Task<IReadOnlyList<BridgeOperationInfo>> GetOperationsAsync(bool refresh, CancellationToken cancellationToken)
	{
		if (refresh)
		{
			try
			{
				Store((await _client.DescribeAsync(cancellationToken).ConfigureAwait(false)).Operations);
			}
			catch (McpException ex)
			{
				_logger.LogInformation("Bridge not reachable, using the cached tool list: {Reason}", ex.Message);
			}
		}

		lock (_lock)
			return _operations;
	}

	private void Store(IReadOnlyList<BridgeOperationInfo> operations)
	{
		lock (_lock)
			_operations = operations;

		try
		{
			File.WriteAllText(_cachePath, JsonSerializer.Serialize(operations));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "Cannot write the tool cache.");
		}
	}

	private IReadOnlyList<BridgeOperationInfo> ReadCache()
	{
		try
		{
			return File.Exists(_cachePath)
				? JsonSerializer.Deserialize<List<BridgeOperationInfo>>(File.ReadAllText(_cachePath)) ?? []
				: [];
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
		{
			return [];
		}
	}

	private void Remember(McpServer server)
	{
		lock (_lock)
			_server ??= server;
	}

	/// <summary>
	/// The file changes several times when the bridge starts, so wait a moment and send one notification.
	/// </summary>
	private void OnConnectionFileChanged(object sender, FileSystemEventArgs e)
	{
		lock (_lock)
		{
			_notifyTimer?.Dispose();
			_notifyTimer = new Timer(_ => _ = NotifyToolsChangedAsync(), null, TimeSpan.FromMilliseconds(500), Timeout.InfiniteTimeSpan);
		}
	}

	private async Task NotifyToolsChangedAsync()
	{
		McpServer? server;
		lock (_lock)
			server = _server;

		if (server is null)
			return;

		try
		{
			await server.SendNotificationAsync(NotificationMethods.ToolListChangedNotification, CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.LogDebug(ex, "Could not send the tool list notification.");
		}
	}

	private static CallToolResult Text(string text) => new() { Content = [new TextContentBlock { Text = text }] };
}
