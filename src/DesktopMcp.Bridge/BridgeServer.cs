using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopMcp.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DesktopMcp.Bridge;

/// <summary>
/// The named-pipe server inside the desktop app that answers the MCP server.
/// </summary>
/// <remarks>
/// Security model (keep it when you copy the template):
/// <list type="bullet">
/// <item>the pipe accepts only the current Windows user (<see cref="PipeOptions.CurrentUserOnly"/>);</item>
/// <item>the pipe name is random and changes on every start;</item>
/// <item>every request must carry the session secret from the connection file in the user's profile;</item>
/// <item>request size is limited, a client that sends nothing is dropped after a timeout, and only registered operations can run;</item>
/// <item>the bridge is off until the user turns it on, and stops when the app closes.</item>
/// </list>
/// </remarks>
public sealed class BridgeServer : IAsyncDisposable, IDisposable
{
	public const int DefaultMaxRequestLength = 64 * 1024;
	public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
	private static readonly UTF8Encoding _encoding = new(encoderShouldEmitUTF8Identifier: false);

	private readonly string _appName;
	private readonly BridgeDispatcher _dispatcher;
	private readonly int _maxRequestLength;
	private readonly TimeSpan _requestTimeout;
	private readonly ILogger _logger;
	private readonly object _lock = new();
	private CancellationTokenSource? _cancellation;
	private Task? _loop;
	private BridgeConnectionInfo? _info;

	public BridgeServer(
		string appName,
		BridgeDispatcher dispatcher,
		int maxRequestLength = DefaultMaxRequestLength,
		TimeSpan? requestTimeout = null,
		ILogger<BridgeServer>? logger = null)
	{
		_appName = BridgeConnectionFile.ValidateAppName(appName);
		_dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequestLength);
		_maxRequestLength = maxRequestLength;
		_requestTimeout = requestTimeout ?? DefaultRequestTimeout;
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_requestTimeout, TimeSpan.Zero);
		_logger = (ILogger?)logger ?? NullLogger.Instance;
	}

	/// <summary>
	/// Creates the server from <see cref="BridgeOptions"/>; this is the constructor dependency injection uses.
	/// </summary>
	public BridgeServer(BridgeOptions options, BridgeDispatcher dispatcher, ILogger<BridgeServer>? logger = null)
		: this(
			(options ?? throw new ArgumentNullException(nameof(options))).AppName,
			dispatcher,
			options.MaxRequestLength,
			options.RequestTimeout,
			logger)
	{
	}

	public bool IsRunning
	{
		get
		{
			lock (_lock)
				return _loop is not null;
		}
	}

	/// <summary>
	/// Starts the bridge. Throws when the connection file cannot be written (for example <see cref="IOException"/>); nothing is started then.
	/// </summary>
	public void Start()
	{
		lock (_lock)
		{
			if (_loop is not null)
				return;

			var info = new BridgeConnectionInfo(
				$"DesktopMcp.{_appName}.{Guid.NewGuid():N}",
				Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
				Environment.ProcessId,
				GetProcessStartUtc());

			BridgeConnectionFile.Write(_appName, info);
			var cancellation = new CancellationTokenSource();
			_cancellation = cancellation;
			_info = info;
			_loop = Task.Run(() => RunAsync(info, cancellation.Token));
		}

		_logger.LogInformation("Bridge for {App} started.", _appName);
	}

	public async Task StopAsync()
	{
		Task? loop;
		CancellationTokenSource? cancellation;
		BridgeConnectionInfo? info;
		lock (_lock)
		{
			loop = _loop;
			cancellation = _cancellation;
			info = _info;
			_loop = null;
			_cancellation = null;
			_info = null;
		}

		if (loop is null || cancellation is null || info is null)
			return;

		// Delete the file first, so the MCP server stops finding the bridge even if the app closes before the loop ends.
		// A failed delete must not stop the cancel below: the pipe would keep serving while the app says the bridge is off.
		try
		{
			BridgeConnectionFile.Delete(_appName, info);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "Bridge could not delete its connection file; the MCP server will see that the pipe is gone.");
		}

		await cancellation.CancelAsync().ConfigureAwait(false);
		try
		{
			await loop.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// Ignore cancelled operation.
		}
		finally
		{
			cancellation.Dispose();
		}

		_logger.LogInformation("Bridge for {App} stopped.", _appName);
	}

	public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

	/// <summary>
	/// Stops without waiting for the pipe loop: deletes the connection file and cancels the loop.
	/// Safe on a UI thread and when a DI container is disposed at app exit (waiting there could deadlock with an operation that waits for the UI thread).
	/// </summary>
	public void Dispose() => _ = StopAsync();

	private async Task RunAsync(BridgeConnectionInfo info, CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			try
			{
				// One client at a time is enough for a local MCP server and keeps the app's state simple.
				var pipe = new NamedPipeServerStream(
					info.PipeName,
					PipeDirection.InOut,
					maxNumberOfServerInstances: 1,
					PipeTransmissionMode.Byte,
					PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
				await using (pipe.ConfigureAwait(false))
				{
					await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
					await HandleConnectionAsync(pipe, info.Secret, cancellationToken).ConfigureAwait(false);
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				return;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Bridge connection failed.");
				// A short pause keeps a broken pipe from filling the log in a tight loop.
				await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
			}
		}
	}

	private async Task HandleConnectionAsync(Stream pipe, string secret, CancellationToken cancellationToken)
	{
		using var reader = new StreamReader(pipe, _encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
		var writer = new StreamWriter(pipe, _encoding, bufferSize: 1024, leaveOpen: true) { AutoFlush = true };
		await using (writer.ConfigureAwait(false))
		{
			var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			var nextLine = BoundedLineReader.ReadLineAsync(reader, _maxRequestLength, readCancellation.Token);
			try
			{
				while (true)
				{
					// Only one client is served at a time, so a client that connects and sends nothing must not hold the pipe.
					readCancellation.CancelAfter(_requestTimeout);
					string? line;
					try
					{
						line = await ReadRequestAsync(nextLine, reader, readCancellation.Token).ConfigureAwait(false);
					}
					catch (InvalidDataException)
					{
						await WriteAsync(writer, BridgeResponse.Failure(BridgeErrors.TooLarge), cancellationToken).ConfigureAwait(false);
						return;
					}
					catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
					{
						_logger.LogInformation("Bridge dropped a client that sent no request in time.");
						return;
					}

					if (line is null)
						return;

					// Reading on while the operation runs is how the bridge notices that the client is gone.
					readCancellation.Dispose();
					readCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
					nextLine = BoundedLineReader.ReadLineAsync(reader, _maxRequestLength, readCancellation.Token);

					var response = await DispatchAsync(line, secret, nextLine, cancellationToken).ConfigureAwait(false);
					if (response is null)
						return;

					await WriteAsync(writer, response, cancellationToken).ConfigureAwait(false);
					if (response.Error == BridgeErrors.Unauthorized)
						return;
				}
			}
			finally
			{
				// The read must end before the reader and the pipe are disposed.
				await readCancellation.CancelAsync().ConfigureAwait(false);
				await ((Task)nextLine).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
				readCancellation.Dispose();
			}
		}
	}

	/// <summary>
	/// Waits for the request line. When it is too long, reads and drops the rest first:
	/// the client reads the answer only after it has sent everything, so answering earlier would make both sides wait for each other.
	/// </summary>
	private static async Task<string?> ReadRequestAsync(Task<string?> nextLine, StreamReader reader, CancellationToken cancellationToken)
	{
		try
		{
			return await nextLine.ConfigureAwait(false);
		}
		catch (InvalidDataException)
		{
			var buffer = new char[4096];
			int read;
			do
				read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
			while (read > 0 && !buffer.AsSpan(0, read).Contains('\n'));

			throw;
		}
	}

	/// <summary>
	/// Runs one request, and cancels it when the client disconnects. Returns <see langword="null"/> when nobody waits for the answer any more.
	/// </summary>
	private async Task<BridgeResponse?> DispatchAsync(string line, string secret, Task<string?> nextLine, CancellationToken cancellationToken)
	{
		using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

		// Task.Run, so that an operation that blocks its thread does not stop the bridge from noticing a lost client.
		var dispatch = Task.Run(() => _dispatcher.DispatchAsync(line, secret, requestCancellation.Token), CancellationToken.None);
		await Task.WhenAny(dispatch, nextLine).ConfigureAwait(false);

		var clientIsGone = !dispatch.IsCompleted && !cancellationToken.IsCancellationRequested &&
			(nextLine.Exception?.InnerException is IOException || (nextLine.IsCompletedSuccessfully && await nextLine.ConfigureAwait(false) is null));
		if (clientIsGone)
		{
			_logger.LogInformation("The client stopped waiting; the bridge cancels its request.");
			await requestCancellation.CancelAsync().ConfigureAwait(false);
		}

		try
		{
			var response = await dispatch.ConfigureAwait(false);
			return clientIsGone ? null : response;
		}
		catch (OperationCanceledException) when (clientIsGone && !cancellationToken.IsCancellationRequested)
		{
			return null;
		}
	}

	private static DateTime GetProcessStartUtc()
	{
		using var process = System.Diagnostics.Process.GetCurrentProcess();
		return process.StartTime.ToUniversalTime();
	}

	private static Task WriteAsync(StreamWriter writer, BridgeResponse response, CancellationToken cancellationToken) =>
		writer.WriteLineAsync(JsonSerializer.Serialize(response, BridgeJson.Options).AsMemory(), cancellationToken);
}
