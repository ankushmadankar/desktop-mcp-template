namespace DesktopMcp.Bridge;

/// <summary>
/// Settings for <see cref="BridgeServer"/>. With dependency injection, set them in <c>AddDesktopMcpBridge(o => …)</c>.
/// </summary>
public sealed class BridgeOptions
{
	/// <summary>
	/// The app name. It must match the MCP server's <c>--app</c> value: both find each other through
	/// <c>%LOCALAPPDATA%\DesktopMcp\&lt;app name&gt;\bridge.json</c>. Letters, digits, '.', '-' and '_' only.
	/// </summary>
	public string AppName { get; set; } = string.Empty;

	/// <summary>
	/// The longest request, in characters, that the bridge reads.
	/// </summary>
	public int MaxRequestLength { get; set; } = BridgeServer.DefaultMaxRequestLength;

	/// <summary>
	/// How long a connected client may take to send its request before the bridge drops it.
	/// </summary>
	public TimeSpan RequestTimeout { get; set; } = BridgeServer.DefaultRequestTimeout;

	/// <summary>
	/// Whether the user may turn on <see cref="ChangeApproval.AutoApprove"/> (changes without a dialog, per session).
	/// Set it to <see langword="false"/> to require a confirmation for every change, for example by company policy.
	/// It can only forbid auto-approve; it can never turn it on.
	/// </summary>
	public bool AllowAutoApprove { get; set; } = true;
}
