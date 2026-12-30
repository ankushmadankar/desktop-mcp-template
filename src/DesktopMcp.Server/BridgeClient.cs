using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using DesktopMcp.Protocol;
using ModelContextProtocol;

namespace DesktopMcp.Server;

/// <summary>
/// Sends one request to the bridge in the desktop app and returns the answer's data as JSON text.
/// Every failure becomes an <see cref="McpException"/> with a short text that the AI client can show.
/// </summary>
internal sealed class BridgeClient(BridgeClientOptions options)
{
	internal const int MaxResponseLength = 4 * 1024 * 1024;
	private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(3);

	/// <summary>
	/// How long a normal (read) call may wait for the answer. A call that waits for a person, such as a confirmation dialog, passes a longer time.
	/// </summary>
	public static readonly TimeSpan DefaultAnswerTimeout = TimeSpan.FromSeconds(60);
	private static readonly UTF8Encoding _encoding = new(encoderShouldEmitUTF8Identifier: false);

	private readonly BridgeClientOptions _options = options ?? throw new ArgumentNullException(nameof(options));

	public async Task<string> CallAsync(
		string operation,
		IReadOnlyDictionary<string, string>? arguments,
		CancellationToken cancellationToken,
		TimeSpan? answerTimeout = null)
	{
		ArgumentException.ThrowIfNullOrEmpty(operation);
		var connection = ReadConnection();

		// Without a limit, a frozen app or a dialog nobody answers would keep the AI client waiting forever.
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(answerTimeout ?? DefaultAnswerTimeout);
		try
		{
			return await CallAsync(connection, operation, arguments, timeout.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			throw new McpException(Texts.NoAnswerInTime);
		}
	}

	/// <summary>
	/// Asks the bridge what it offers. Throws <see cref="McpException"/> when the app is not running or answers with an unknown protocol version.
	/// </summary>
	public async Task<BridgeDescription> DescribeAsync(CancellationToken cancellationToken)
	{
		var json = await CallAsync(BridgeProtocolInfo.DescribeOperation, null, cancellationToken, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
		var description = JsonSerializer.Deserialize<BridgeDescription>(json) ?? throw new McpException(Texts.NoAnswer);
		if (description.ProtocolVersion != BridgeProtocolInfo.Version)
			throw new McpException(Texts.ProtocolMismatch(description.ProtocolVersion));

		return description;
	}

	private async Task<string> CallAsync(
		BridgeConnectionInfo connection,
		string operation,
		IReadOnlyDictionary<string, string>? arguments,
		CancellationToken cancellationToken)
	{
		var pipe = new NamedPipeClientStream(
			".", connection.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
		await using (pipe.ConfigureAwait(false))
		{
			try
			{
				await pipe.ConnectAsync(_connectTimeout, cancellationToken).ConfigureAwait(false);
			}
			catch (TimeoutException)
			{
				// The bridge serves one client at a time, so a pipe that exists but does not accept us is busy, not off.
				throw PipeExists(connection.PipeName)
					? new McpException(Texts.BridgeBusy(_options.AppName))
					: new BridgeNotRunningException(_options.AppName);
			}

			using var reader = new StreamReader(pipe, _encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
			var writer = new StreamWriter(pipe, _encoding, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };
			await using (writer.ConfigureAwait(false))
			{
				var request = new BridgeRequest(connection.Secret, operation, arguments?.ToDictionary(p => p.Key, p => p.Value));
				await writer.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), cancellationToken).ConfigureAwait(false);

				string? line;
				try
				{
					line = await BoundedLineReader.ReadLineAsync(reader, MaxResponseLength, cancellationToken).ConfigureAwait(false);
				}
				catch (InvalidDataException)
				{
					throw new McpException(Texts.AnswerTooLarge);
				}

				var response = (line is null ? null : JsonSerializer.Deserialize<BridgeResponse>(line))
					?? throw new McpException(Texts.NoAnswer);
				if (!response.Ok)
					throw new McpException(Texts.ForError(response.Error));

				return response.Data?.GetRawText() ?? "null";
			}
		}
	}

	private BridgeConnectionInfo ReadConnection()
	{
		var connection = BridgeConnectionFile.TryRead(_options.AppName)
			?? throw new BridgeNotRunningException(_options.AppName);

		// A file left behind by a crashed app points to a pipe that no longer exists: say so instead of waiting for a timeout.
		if (!IsProcessRunning(connection.ProcessId, connection.ProcessStartUtc))
			throw new BridgeNotRunningException(_options.AppName);

		return connection;
	}

	/// <summary>
	/// Looks in the list of pipes. (<see cref="File.Exists"/> would open the pipe and take the place of a real client.)
	/// </summary>
	private static bool PipeExists(string pipeName)
	{
		try
		{
			return Directory.EnumerateFiles(@"\\.\pipe\").Any(p => p.EndsWith(@"\" + pipeName, StringComparison.OrdinalIgnoreCase));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>
	/// Checks the start time too, because Windows can give a crashed app's process id to a new, unrelated process.
	/// </summary>
	private static bool IsProcessRunning(int processId, DateTime startUtc)
	{
		try
		{
			using var process = Process.GetProcessById(processId);
			return !process.HasExited &&
				(startUtc == default || (process.StartTime.ToUniversalTime() - startUtc).Duration() < TimeSpan.FromSeconds(1));
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
		{
			return false;
		}
	}
}

internal sealed record BridgeClientOptions(string AppName);

/// <summary>
/// The app is closed or its bridge is off. Other failures (busy, no answer in time) mean that the bridge is there.
/// </summary>
internal sealed class BridgeNotRunningException(string appName) : McpException(Texts.BridgeNotRunning(appName));
