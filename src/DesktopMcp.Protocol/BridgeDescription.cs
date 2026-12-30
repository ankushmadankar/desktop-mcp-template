using System.Text.Json.Serialization;

namespace DesktopMcp.Protocol;

/// <summary>
/// Facts both sides must agree on.
/// </summary>
public static class BridgeProtocolInfo
{
	/// <summary>
	/// Raised when the request or answer format changes in a way an older server or app cannot read.
	/// </summary>
	public const int Version = 1;

	/// <summary>
	/// The built-in operation that returns a <see cref="BridgeDescription"/>. Apps cannot register an operation with this name.
	/// </summary>
	public const string DescribeOperation = "bridge.describe";

	/// <summary>
	/// The MCP server's own status tool. Apps cannot register an operation that gives this tool name.
	/// </summary>
	public const string StatusToolName = "bridge_status";
}

/// <summary>
/// What a bridge offers: its protocol version and its operations. The generic MCP server turns each operation into an MCP tool.
/// </summary>
public sealed record BridgeDescription(
	[property: JsonPropertyName("protocolVersion")] int ProtocolVersion,
	[property: JsonPropertyName("operations")] IReadOnlyList<BridgeOperationInfo> Operations);

/// <summary>
/// One operation as the AI client sees it: tool name, description, parameters and whether it changes data.
/// </summary>
public sealed record BridgeOperationInfo(
	[property: JsonPropertyName("name")] string Name,
	[property: JsonPropertyName("toolName")] string ToolName,
	[property: JsonPropertyName("description")] string Description,
	[property: JsonPropertyName("readOnly")] bool ReadOnly,
	[property: JsonPropertyName("idempotent")] bool Idempotent,
	[property: JsonPropertyName("answerTimeoutSeconds")] int? AnswerTimeoutSeconds,
	[property: JsonPropertyName("parameters")] IReadOnlyList<BridgeParameter> Parameters);

/// <summary>
/// One parameter of an operation. The value travels as text; <see cref="Type"/> tells the AI client what to send and the operation must still check it.
/// </summary>
public sealed record BridgeParameter(
	[property: JsonPropertyName("name")] string Name,
	[property: JsonPropertyName("type")] string Type,
	[property: JsonPropertyName("description")] string Description,
	[property: JsonPropertyName("required")] bool Required)
{
	public const string StringType = "string";
	public const string IntegerType = "integer";
	public const string NumberType = "number";
	public const string BooleanType = "boolean";

	public static BridgeParameter Text(string name, string description, bool required = true) => new(name, StringType, description, required);

	public static BridgeParameter Integer(string name, string description, bool required = true) => new(name, IntegerType, description, required);

	public static BridgeParameter Number(string name, string description, bool required = true) => new(name, NumberType, description, required);

	public static BridgeParameter Boolean(string name, string description, bool required = true) => new(name, BooleanType, description, required);
}
