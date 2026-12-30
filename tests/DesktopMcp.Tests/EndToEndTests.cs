using System.IO.Pipes;
using DesktopMcp.Bridge;
using DesktopMcp.Protocol;
using DesktopMcp.Server;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DesktopMcp.Tests;

/// <summary>
/// Runs the real bridge server and the real MCP-side client over a named pipe in this process.
/// </summary>
public sealed class EndToEndTests : IAsyncLifetime
{
	private static readonly TimeSpan _shortTimeout = TimeSpan.FromMilliseconds(300);
	private readonly string _appName = $"DesktopMcpTest-{Guid.NewGuid():N}"[..40];
	private readonly TaskCompletionSource _requestCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private BridgeServer? _server;

	public Task InitializeAsync()
	{
		var operations = new IBridgeOperation[]
		{
			new BridgeOperation("items.get", (args, _) => Task.FromResult(
				args.TryGetValue("id", out var id) && id == "7"
					? BridgeResponse.Success(new { Id = 7, Title = "Café opening hours" })
					: BridgeResponse.Failure(BridgeErrors.NotFound))),
			// Stands in for a frozen app or a dialog nobody answers.
			new BridgeOperation("never.answers", async (_, ct) =>
			{
				using var registration = ct.Register(_requestCancelled.SetResult);
				await Task.Delay(Timeout.Infinite, ct);
				return BridgeResponse.Success(null);
			}),
		};
		_server = new BridgeServer(_appName, new BridgeDispatcher(operations), requestTimeout: _shortTimeout);
		_server.Start();
		return Task.CompletedTask;
	}

	public async Task DisposeAsync()
	{
		if (_server is not null)
			await _server.DisposeAsync();

		var folder = Path.GetDirectoryName(BridgeConnectionFile.GetPath(_appName))!;
		if (Directory.Exists(folder))
			Directory.Delete(folder, recursive: true);
	}

	private BridgeClient CreateClient() => new(new BridgeClientOptions(_appName));

	private BridgeTools CreateTools() => new(CreateClient(), new BridgeClientOptions(_appName), NullLogger<BridgeTools>.Instance);

	[Fact]
	public async Task ClientGetsDataThroughThePipe()
	{
		var json = await CreateClient().CallAsync("items.get", new Dictionary<string, string> { ["id"] = "7" }, default);

		Assert.Equal("""{"id":7,"title":"Café opening hours"}""", json);
	}

	[Fact]
	public async Task ErrorCodeBecomesAReadableText()
	{
		var error = await Assert.ThrowsAsync<McpException>(() =>
			CreateClient().CallAsync("items.get", new Dictionary<string, string> { ["id"] = "8" }, default));

		Assert.Equal(Texts.ForError(BridgeErrors.NotFound), error.Message);
	}

	[Theory]
	[InlineData(BridgeServer.DefaultMaxRequestLength + 1)]
	[InlineData(2_000_000)] // Much more than the pipe buffers: both sides once waited for each other.
	public async Task TooLargeRequestIsRefused(int length)
	{
		var huge = new Dictionary<string, string> { ["id"] = new string('9', length) };

		var error = await Assert.ThrowsAsync<McpException>(() => CreateClient().CallAsync("items.get", huge, default));

		Assert.Equal(Texts.ForError(BridgeErrors.TooLarge), error.Message);
	}

	[Fact]
	public async Task ClientStopsWaitingWhenTheAppDoesNotAnswer()
	{
		var error = await Assert.ThrowsAsync<McpException>(() =>
			CreateClient().CallAsync("never.answers", null, default, answerTimeout: _shortTimeout));

		Assert.Equal(Texts.NoAnswerInTime, error.Message);
	}

	[Fact]
	public async Task RequestIsCancelledWhenTheClientStopsWaiting()
	{
		await Assert.ThrowsAsync<McpException>(() =>
			CreateClient().CallAsync("never.answers", null, default, answerTimeout: _shortTimeout));

		await _requestCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));

		// The bridge is free for the next request.
		var json = await CreateClient().CallAsync("items.get", new Dictionary<string, string> { ["id"] = "7" }, default);
		Assert.Contains("\"id\":7", json, StringComparison.Ordinal);
	}

	[Fact]
	public async Task BusyBridgeIsNotReportedAsNotRunning()
	{
		using var stop = new CancellationTokenSource();
		var first = CreateClient().CallAsync("never.answers", null, stop.Token);
		await Task.Delay(_shortTimeout);

		var error = await Assert.ThrowsAsync<McpException>(() =>
			CreateClient().CallAsync("items.get", new Dictionary<string, string> { ["id"] = "7" }, default));

		Assert.Equal(Texts.BridgeBusy(_appName), error.Message);
		await stop.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
	}

	[Fact]
	public async Task StoppingOneInstanceKeepsTheConnectionFileOfAnother()
	{
		await using var second = new BridgeServer(_appName, new BridgeDispatcher([
			new BridgeOperation("who", (_, _) => Task.FromResult(BridgeResponse.Success("second")))]));
		second.Start();

		await _server!.StopAsync();

		Assert.Equal("\"second\"", await CreateClient().CallAsync("who", null, default));
	}

	[Fact]
	public async Task UnknownToolIsOnlyReportedWhenTheAppAnswered()
	{
		using var tools = CreateTools();

		Assert.Null(await tools.FindAsync("no_such_tool", default));
		Assert.Equal("items.get", (await tools.FindAsync("items_get", default))!.Name);
	}

	[Fact]
	public async Task CallWithoutACachedToolListSaysThatTheAppIsNotRunning()
	{
		await _server!.StopAsync();
		using var tools = CreateTools();

		await Assert.ThrowsAsync<BridgeNotRunningException>(() => tools.FindAsync("items_get", default));
	}

	[Fact]
	public async Task CallWithoutACachedToolListSaysThatTheAppIsBusy()
	{
		using var stop = new CancellationTokenSource();
		var first = CreateClient().CallAsync("never.answers", null, stop.Token);
		await Task.Delay(_shortTimeout);
		using var tools = CreateTools();

		var error = await Assert.ThrowsAsync<McpException>(() => tools.FindAsync("items_get", default));

		Assert.Equal(Texts.BridgeBusy(_appName), error.Message);
		await stop.CancelAsync();
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
	}

	/// <summary>
	/// Starts the real MCP server program, as an AI client does.
	/// </summary>
	[Fact]
	public async Task McpServerTellsTheClientWhenTheBridgeTurnsOnAndOff()
	{
		await _server!.StopAsync();
		var changes = new SemaphoreSlim(0);
		await using var client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
		{
			Command = Path.Combine(AppContext.BaseDirectory, "DesktopMcp.Server.exe"),
			Arguments = ["--app", _appName],
		}));
		await using var registration = client.RegisterNotificationHandler(
			NotificationMethods.ToolListChangedNotification,
			(_, _) =>
			{
				changes.Release();
				return default;
			});
		Assert.Equal(["bridge_status"], (await client.ListToolsAsync()).Select(t => t.Name));

		_server.Start();
		Assert.True(await changes.WaitAsync(TimeSpan.FromSeconds(5)), "No notification after the bridge turned on.");
		Assert.Contains("items_get", (await client.ListToolsAsync()).Select(t => t.Name));

		await _server.StopAsync();
		Assert.True(await changes.WaitAsync(TimeSpan.FromSeconds(5)), "No notification after the bridge turned off.");
	}

	[Fact]
	public async Task SilentClientDoesNotBlockTheBridge()
	{
		var connection = BridgeConnectionFile.TryRead(_appName)!;
		await using var silent = new NamedPipeClientStream(".", connection.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
		await silent.ConnectAsync(3000);

		// The bridge serves one client at a time; without its request timeout this call would wait until the connect time-out.
		var json = await CreateClient().CallAsync("items.get", new Dictionary<string, string> { ["id"] = "7" }, default);

		Assert.Contains("\"id\":7", json, StringComparison.Ordinal);
	}

	[Fact]
	public async Task StoppedBridgeIsReportedAsNotRunning()
	{
		await _server!.StopAsync();

		var error = await Assert.ThrowsAsync<BridgeNotRunningException>(() => CreateClient().CallAsync("items.get", null, default));

		Assert.Equal(Texts.BridgeNotRunning(_appName), error.Message);
	}

	[Fact]
	public async Task FileFromAnotherProcessStartIsReportedAsNotRunning()
	{
		// Same process id, other start time: what a crashed app's file looks like after Windows reuses its id.
		var connection = BridgeConnectionFile.TryRead(_appName)!;
		BridgeConnectionFile.Write(_appName, connection with { ProcessStartUtc = connection.ProcessStartUtc.AddHours(-1) });

		var error = await Assert.ThrowsAsync<BridgeNotRunningException>(() => CreateClient().CallAsync("items.get", null, default));

		Assert.Equal(Texts.BridgeNotRunning(_appName), error.Message);
	}
}
