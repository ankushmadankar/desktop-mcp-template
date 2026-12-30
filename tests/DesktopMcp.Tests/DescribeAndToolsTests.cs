using System.Text.Json;
using DesktopMcp.Bridge;
using DesktopMcp.Protocol;
using DesktopMcp.Server;
using ModelContextProtocol;

namespace DesktopMcp.Tests;

public class DescribeAndToolsTests
{
	private const string Secret = "secret-123";

	private static readonly BridgeOperation _setStatus = new(
		"items.setStatus",
		(_, _) => Task.FromResult(BridgeResponse.Success(null)),
		description: "Changes the status.",
		isReadOnly: false,
		parameters: [BridgeParameter.Integer("id", "The id."), BridgeParameter.Text("note", "A note.", required: false)],
		answerTimeout: TimeSpan.FromMinutes(5));

	private static string Line(string op) => JsonSerializer.Serialize(new BridgeRequest(Secret, op, null));

	[Fact]
	public async Task DescribeListsTheOperationsWithTheirMetadata()
	{
		var dispatcher = new BridgeDispatcher([_setStatus, new BridgeOperation("app.info", (_, _) => Task.FromResult(BridgeResponse.Success(null)))]);

		var response = await dispatcher.DispatchAsync(Line(BridgeProtocolInfo.DescribeOperation), Secret, default);
		var description = response.Data!.Value.Deserialize<BridgeDescription>()!;

		Assert.Equal(BridgeProtocolInfo.Version, description.ProtocolVersion);
		Assert.Equal(["app.info", "items.setStatus"], description.Operations.Select(o => o.Name));
		var setStatus = description.Operations[1];
		Assert.Equal("items_setStatus", setStatus.ToolName);
		Assert.False(setStatus.ReadOnly);
		Assert.Equal(300, setStatus.AnswerTimeoutSeconds);
		Assert.Equal(["id", "note"], setStatus.Parameters.Select(p => p.Name));
	}

	[Fact]
	public async Task DescribeNeedsTheSecretToo()
	{
		var response = await new BridgeDispatcher([_setStatus]).DispatchAsync(
			JsonSerializer.Serialize(new BridgeRequest("wrong", BridgeProtocolInfo.DescribeOperation, null)), Secret, default);

		Assert.Equal(BridgeErrors.Unauthorized, response.Error);
	}

	[Theory]
	[InlineData(BridgeProtocolInfo.DescribeOperation)]
	[InlineData("bridge.status")]
	[InlineData("bridge_status")]
	[InlineData("has space")]
	[InlineData("")]
	public void RejectsBadOperationNames(string name)
	{
		var operation = new NamedOperation(name);

		Assert.Throws<ArgumentException>(() => new BridgeDispatcher([operation]));
	}

	[Fact]
	public void RejectsNamesThatGiveTheSameToolName()
	{
		Assert.Throws<ArgumentException>(() => new BridgeDispatcher([new NamedOperation("items.list"), new NamedOperation("items_list")]));
	}

	[Fact]
	public void SchemaHasTypesDescriptionsAndRequiredNames()
	{
		var schema = BridgeTools.BuildInputSchema(_setStatus.Parameters);

		Assert.Equal("object", schema.GetProperty("type").GetString());
		Assert.Equal("integer", schema.GetProperty("properties").GetProperty("id").GetProperty("type").GetString());
		Assert.Equal(["id"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
	}

	[Fact]
	public void ArgumentsBecomeTextAndUnknownOnesAreDropped()
	{
		var info = Describe(_setStatus);
		var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"id":2,"note":"ok","extra":"x"}""")!;

		var arguments = BridgeTools.ToBridgeArguments(info, json);

		Assert.Equal(new Dictionary<string, string> { ["id"] = "2", ["note"] = "ok" }, arguments);
	}

	[Fact]
	public void WriteToolsAreMarkedAsPossiblyDestructive()
	{
		var read = BridgeTools.CreateTool(Describe(new NamedOperation("items.list")));
		var write = BridgeTools.CreateTool(Describe(_setStatus));

		Assert.True(read.Annotations!.ReadOnlyHint);
		Assert.Null(read.Annotations.DestructiveHint);
		Assert.False(write.Annotations!.ReadOnlyHint);
		Assert.True(write.Annotations.DestructiveHint);
	}

	[Fact]
	public void MissingRequiredArgumentIsAReadableError()
	{
		var error = Assert.Throws<McpException>(() => BridgeTools.ToBridgeArguments(Describe(_setStatus), null));

		Assert.Equal(Texts.MissingArgument("id"), error.Message);
	}

	private static BridgeOperationInfo Describe(IBridgeOperation operation) => new(
		operation.Name, BridgeDispatcher.ToToolName(operation.Name), operation.Description, operation.IsReadOnly, operation.IsIdempotent, null, operation.Parameters);

	private sealed class NamedOperation(string name) : IBridgeOperation
	{
		public string Name { get; } = name;

		public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken) =>
			Task.FromResult(BridgeResponse.Success(null));
	}
}
