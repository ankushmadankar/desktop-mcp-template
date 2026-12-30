using DesktopMcp.Protocol;

namespace DesktopMcp.Server;

/// <summary>
/// Texts the AI client sees. Keep them short and say what the user can do; never put data or stack traces here.
/// </summary>
internal static class Texts
{
	public const string NoAnswer = "The desktop app did not answer. Try again.";
	public const string AnswerTooLarge = "The answer from the desktop app was too large.";
	public const string NoAnswerInTime = "The desktop app did not answer in time. It may be busy, or waiting for the user to answer a dialog.";

	public static string ProtocolMismatch(int appVersion) =>
		$"The desktop app uses bridge protocol {appVersion}, but this MCP server uses {BridgeProtocolInfo.Version}. Update the one that is older.";

	public static string MissingArgument(string name) => $"The argument '{name}' is required.";

	public static string UnknownTool(string name) => $"There is no tool named '{name}'. The desktop app may have changed; list the tools again.";

	public static string BridgeNotRunning(string appName) =>
		$"The AI bridge in '{appName}' is not running. Start the app and turn on its AI bridge, then try again.";

	public static string BridgeBusy(string appName) =>
		$"'{appName}' is busy with another request. It may be waiting for the user to answer a dialog. Try again when that is done.";

	public static string ForError(string? code) => code switch
	{
		BridgeErrors.Unauthorized => "The desktop app refused the request. Turn the AI bridge off and on again in the app.",
		BridgeErrors.UnknownOperation => "The desktop app does not offer this operation. The app and the MCP server may be different versions.",
		BridgeErrors.InvalidArgument => "An argument was missing or not valid.",
		BridgeErrors.NotFound => "The item was not found in the desktop app.",
		BridgeErrors.TooLarge => "The request was too large.",
		BridgeErrors.Denied => "The user said no in the desktop app. Nothing was changed.",
		BridgeErrors.BadRequest => "The desktop app could not read the request.",
		_ => "The desktop app could not complete the request. See the app's log for details.",
	};
}
