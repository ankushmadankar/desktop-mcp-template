using System.Text.Json;
using DesktopMcp.Bridge;
using DesktopMcp.Protocol;

namespace DesktopMcp.Tests;

public class BridgeDispatcherTests
{
	private const string Secret = "secret-123";

	private static BridgeDispatcher CreateDispatcher() => new(
	[
		new BridgeOperation("echo", (args, _) => Task.FromResult(BridgeResponse.Success(args))),
		new BridgeOperation("boom", (_, _) => throw new InvalidOperationException("internal details")),
	]);

	private static string Line(string? secret, string? op, Dictionary<string, string>? args = null) =>
		JsonSerializer.Serialize(new BridgeRequest(secret, op, args));

	[Fact]
	public async Task RunsTheNamedOperation()
	{
		var response = await CreateDispatcher().DispatchAsync(Line(Secret, "echo", new() { ["a"] = "1" }), Secret, default);

		Assert.True(response.Ok);
		Assert.Equal("1", response.Data!.Value.GetProperty("a").GetString());
	}

	[Theory]
	[InlineData(null)]
	[InlineData("wrong")]
	public async Task RejectsAWrongSecret(string? secret)
	{
		var response = await CreateDispatcher().DispatchAsync(Line(secret, "echo"), Secret, default);

		Assert.Equal(BridgeErrors.Unauthorized, response.Error);
	}

	[Fact]
	public async Task RejectsAnUnknownOperation()
	{
		var response = await CreateDispatcher().DispatchAsync(Line(Secret, "files.delete"), Secret, default);

		Assert.Equal(BridgeErrors.UnknownOperation, response.Error);
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("null")]
	public async Task RejectsABadLine(string line)
	{
		var response = await CreateDispatcher().DispatchAsync(line, Secret, default);

		Assert.Equal(BridgeErrors.BadRequest, response.Error);
	}

	[Fact]
	public async Task HidesExceptionDetails()
	{
		var response = await CreateDispatcher().DispatchAsync(Line(Secret, "boom"), Secret, default);

		Assert.Equal(BridgeErrors.Failed, response.Error);
		Assert.Null(response.Data);
	}
}
