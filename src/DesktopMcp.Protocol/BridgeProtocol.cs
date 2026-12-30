using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopMcp.Protocol;

/// <summary>
/// One request from the MCP server to the desktop app, sent as a single JSON line on the pipe.
/// </summary>
public sealed record BridgeRequest(
	[property: JsonPropertyName("secret")] string? Secret,
	[property: JsonPropertyName("op")] string? Operation,
	[property: JsonPropertyName("args")] Dictionary<string, string>? Arguments);

/// <summary>
/// The answer to one <see cref="BridgeRequest"/>, also a single JSON line. <see cref="Error"/> holds a code from <see cref="BridgeErrors"/>.
/// </summary>
public sealed record BridgeResponse(
	[property: JsonPropertyName("ok")] bool Ok,
	[property: JsonPropertyName("error")] string? Error,
	[property: JsonPropertyName("data")] JsonElement? Data)
{
	public static BridgeResponse Success(object? data) =>
		new(true, null, data is null ? null : JsonSerializer.SerializeToElement(data, BridgeJson.Options));

	public static BridgeResponse Failure(string error) => new(false, error, null);
}

/// <summary>
/// Where the MCP server finds the bridge of one running app: the pipe name, the session secret, and the app's process id and start time.
/// The start time tells a running app apart from a new process that got the same id after the app crashed.
/// </summary>
public sealed record BridgeConnectionInfo(
	[property: JsonPropertyName("pipeName")] string PipeName,
	[property: JsonPropertyName("secret")] string Secret,
	[property: JsonPropertyName("processId")] int ProcessId,
	[property: JsonPropertyName("processStartUtc")] DateTime ProcessStartUtc);

/// <summary>
/// Error codes on the wire. They are codes, not user texts: the MCP server turns them into text for the AI client.
/// Add your own app-specific codes next to these (for example <c>no_document_open</c>).
/// </summary>
public static class BridgeErrors
{
	public const string BadRequest = "bad_request";
	public const string Unauthorized = "unauthorized";
	public const string UnknownOperation = "unknown_operation";
	public const string InvalidArgument = "invalid_argument";
	public const string NotFound = "not_found";
	public const string TooLarge = "too_large";
	public const string Denied = "denied";
	public const string Failed = "failed";
}

public static class BridgeJson
{
	/// <summary>
	/// Camel-case names, and non-ASCII letters (é, ü, ø …) kept as they are: the answer goes to an AI client, never into HTML.
	/// </summary>
	public static JsonSerializerOptions Options { get; } = new()
	{
		Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
	};
}
