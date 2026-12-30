using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DesktopMcp.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DesktopMcp.Bridge;

/// <summary>
/// Checks one request line (format, secret, operation name) and runs the operation it names.
/// It also answers the built-in <see cref="BridgeProtocolInfo.DescribeOperation"/>, which lists the operations for the MCP server.
/// </summary>
public sealed partial class BridgeDispatcher
{
	private readonly Dictionary<string, IBridgeOperation> _operations;
	private readonly BridgeDescription _description;
	private readonly ILogger _logger;

	public BridgeDispatcher(IEnumerable<IBridgeOperation> operations, ILogger<BridgeDispatcher>? logger = null)
	{
		_operations = ToDictionary(operations);
		_description = new BridgeDescription(
			BridgeProtocolInfo.Version,
			_operations.Values.OrderBy(o => o.Name, StringComparer.Ordinal).Select(Describe).ToList());
		_logger = (ILogger?)logger ?? NullLogger.Instance;
	}

	public IReadOnlyCollection<string> OperationNames => _operations.Keys;

	/// <summary>
	/// The MCP tool name for an operation: the name with '.' replaced by '_' (MCP tool names allow only letters, digits, '_' and '-').
	/// </summary>
	public static string ToToolName(string operationName)
	{
		ArgumentException.ThrowIfNullOrEmpty(operationName);
		return operationName.Replace('.', '_');
	}

	public async Task<BridgeResponse> DispatchAsync(string line, string secret, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(line);
		ArgumentException.ThrowIfNullOrEmpty(secret);

		BridgeRequest? request;
		try
		{
			request = JsonSerializer.Deserialize<BridgeRequest>(line);
		}
		catch (JsonException)
		{
			return BridgeResponse.Failure(BridgeErrors.BadRequest);
		}

		if (request is null)
			return BridgeResponse.Failure(BridgeErrors.BadRequest);

		if (!IsSecretValid(request.Secret, secret))
		{
			_logger.LogWarning("Bridge rejected a request with a wrong secret.");
			return BridgeResponse.Failure(BridgeErrors.Unauthorized);
		}

		if (request.Operation == BridgeProtocolInfo.DescribeOperation)
			return BridgeResponse.Success(_description);

		if (request.Operation is null || !_operations.TryGetValue(request.Operation, out var operation))
			return BridgeResponse.Failure(BridgeErrors.UnknownOperation);

		try
		{
			return await operation.ExecuteAsync(request.Arguments ?? [], cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex)
		{
			// The client gets only a code; details (paths, data, stack traces) stay in the app's log.
			_logger.LogError(ex, "Bridge operation {Operation} failed.", operation.Name);
			return BridgeResponse.Failure(BridgeErrors.Failed);
		}
	}

	private static BridgeOperationInfo Describe(IBridgeOperation operation) => new(
		operation.Name,
		ToToolName(operation.Name),
		operation.Description,
		operation.IsReadOnly,
		operation.IsIdempotent,
		operation.AnswerTimeout is { } timeout ? (int)Math.Ceiling(timeout.TotalSeconds) : null,
		operation.Parameters);

	/// <summary>
	/// Checks the operations once, so a mistake shows up when the app starts and not when the AI calls a tool.
	/// </summary>
	private static Dictionary<string, IBridgeOperation> ToDictionary(IEnumerable<IBridgeOperation> operations)
	{
		ArgumentNullException.ThrowIfNull(operations);

		var result = new Dictionary<string, IBridgeOperation>(StringComparer.Ordinal);
		var toolNames = new HashSet<string>(StringComparer.Ordinal);
		foreach (var operation in operations)
		{
			if (operation.Name == BridgeProtocolInfo.DescribeOperation)
				throw new ArgumentException($"'{BridgeProtocolInfo.DescribeOperation}' is built into the bridge and cannot be registered.", nameof(operations));

			if (!OperationNamePattern().IsMatch(operation.Name))
				throw new ArgumentException($"The operation name '{operation.Name}' may only contain letters, digits, '.', '_' and '-' (max 64).", nameof(operations));

			if (!result.TryAdd(operation.Name, operation))
				throw new ArgumentException($"Two bridge operations have the same name '{operation.Name}'.", nameof(operations));

			if (ToToolName(operation.Name) == BridgeProtocolInfo.StatusToolName)
				throw new ArgumentException($"'{operation.Name}' gives the tool name '{BridgeProtocolInfo.StatusToolName}', which the MCP server uses itself.", nameof(operations));

			if (!toolNames.Add(ToToolName(operation.Name)))
				throw new ArgumentException($"Two bridge operations give the same tool name '{ToToolName(operation.Name)}'.", nameof(operations));

			foreach (var parameter in operation.Parameters)
			{
				if (parameter.Type is not (BridgeParameter.StringType or BridgeParameter.IntegerType or BridgeParameter.NumberType or BridgeParameter.BooleanType))
					throw new ArgumentException($"Parameter '{parameter.Name}' of '{operation.Name}' has an unknown type '{parameter.Type}'.", nameof(operations));
			}
		}

		return result;
	}

	private static bool IsSecretValid(string? given, string expected) =>
		given is not null &&
		CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));

	[GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
	private static partial Regex OperationNamePattern();
}
