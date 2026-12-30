using DesktopMcp.Protocol;

namespace DesktopMcp.Bridge;

/// <summary>
/// One operation that the bridge offers to the MCP server, for example <c>items.list</c>.
/// Only registered operations can be called, so this list is the whole surface the AI can reach.
/// The MCP server turns each operation into an MCP tool, using the description members below.
/// </summary>
/// <remarks>
/// <see cref="ExecuteAsync"/> runs on a background thread. Read app state through <see cref="IUiThread"/>.
/// </remarks>
public interface IBridgeOperation
{
	/// <summary>
	/// The operation name, for example <c>items.setStatus</c>. The MCP tool name is made from it (<c>items_setStatus</c>).
	/// </summary>
	string Name { get; }

	/// <summary>
	/// What the tool does and returns, for the AI. Say clearly when it CHANGES data.
	/// </summary>
	string Description => string.Empty;

	/// <summary>
	/// <see langword="true"/> when the operation only reads. Write operations must ask the user in the app before they change anything.
	/// </summary>
	bool IsReadOnly => true;

	/// <summary>
	/// <see langword="true"/> when calling it twice with the same arguments has the same effect as calling it once.
	/// </summary>
	bool IsIdempotent => IsReadOnly;

	/// <summary>
	/// The parameters the AI client must or may send.
	/// </summary>
	IReadOnlyList<BridgeParameter> Parameters => [];

	/// <summary>
	/// How long the MCP server waits for the answer, when longer than its default (for example when the user must answer a dialog).
	/// </summary>
	TimeSpan? AnswerTimeout => null;

	/// <param name="arguments">The arguments as text. Check every one.</param>
	/// <param name="cancellationToken">Cancelled when the AI client stops waiting or the bridge stops. Do not change data after that.</param>
	Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken);
}

/// <summary>
/// An operation made from a delegate, for small operations that need no class of their own.
/// </summary>
public sealed class BridgeOperation(
	string name,
	Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<BridgeResponse>> execute,
	string description = "",
	bool isReadOnly = true,
	IReadOnlyList<BridgeParameter>? parameters = null,
	TimeSpan? answerTimeout = null) : IBridgeOperation
{
	private readonly Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<BridgeResponse>> _execute =
		execute ?? throw new ArgumentNullException(nameof(execute));

	public string Name { get; } = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A name is required.", nameof(name)) : name;

	public string Description { get; } = description ?? string.Empty;

	public bool IsReadOnly { get; } = isReadOnly;

	public bool IsIdempotent => IsReadOnly;

	public IReadOnlyList<BridgeParameter> Parameters { get; } = parameters ?? [];

	public TimeSpan? AnswerTimeout { get; } = answerTimeout;

	public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken) =>
		_execute(arguments, cancellationToken);
}
