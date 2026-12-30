using DesktopMcp.Bridge;
using DesktopMcp.Bridge.DependencyInjection;
using DesktopMcp.Protocol;
using Microsoft.Extensions.DependencyInjection;
using SampleDesktopApp;

namespace DesktopMcp.Tests;

public class DependencyInjectionTests
{
	private sealed class NameOnlyOperation(string name) : IBridgeOperation
	{
		public string Name { get; } = name;

		public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken) =>
			Task.FromResult(BridgeResponse.Success(null));
	}

	private sealed class AlwaysYes : IUserConfirmation
	{
		public bool Confirm(string summary, string details) => true;
	}

	[Fact]
	public void SampleAppResolvesWithAllOperations()
	{
		var services = new ServiceCollection();
		services.AddSampleApp();
		services.AddSingleton<IUiThread, InlineUiThread>();
		services.AddSingleton<IUserConfirmation, AlwaysYes>();
		using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

		var dispatcher = provider.GetRequiredService<BridgeDispatcher>();
		var server = provider.GetRequiredService<BridgeServer>();

		Assert.Equal(
			["app.info", "items.get", "items.getSelected", "items.list", "items.setStatus"],
			dispatcher.OperationNames.Order(StringComparer.Ordinal));
		Assert.False(server.IsRunning);
		Assert.Same(server, provider.GetRequiredService<BridgeServer>());
		Assert.Same(provider.GetRequiredService<ChangeApproval>(), provider.GetRequiredService<ChangeApproval>());
		Assert.False(provider.GetRequiredService<ChangeApproval>().AutoApprove);
	}

	[Fact]
	public void InvalidAppNameFailsWhenTheServerIsCreated()
	{
		var services = new ServiceCollection();
		services.AddDesktopMcpBridge(o => o.AppName = "bad name/with slash");
		using var provider = services.BuildServiceProvider();

		Assert.Throws<ArgumentException>(() => provider.GetRequiredService<BridgeServer>());
	}

	[Fact]
	public void DuplicateOperationNamesGiveAClearError()
	{
		var services = new ServiceCollection();
		services.AddDesktopMcpBridge(o => o.AppName = "DuplicateTest")
			.AddOperation(new NameOnlyOperation("items.list"))
			.AddOperation(new NameOnlyOperation("items.list"));
		using var provider = services.BuildServiceProvider();

		var error = Assert.Throws<ArgumentException>(() => provider.GetRequiredService<BridgeDispatcher>());

		Assert.Contains("items.list", error.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void OptionsReachTheServer()
	{
		var services = new ServiceCollection();
		services.AddDesktopMcpBridge(o =>
		{
			o.AppName = "OptionsTest";
			o.RequestTimeout = TimeSpan.Zero;
		});
		using var provider = services.BuildServiceProvider();

		// A zero timeout is not allowed, which proves the configured value was used.
		Assert.Throws<ArgumentOutOfRangeException>(() => provider.GetRequiredService<BridgeServer>());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void AllowAutoApproveReachesChangeApproval(bool allow)
	{
		var services = new ServiceCollection();
		services.AddSampleApp(allowAutoApprove: allow);
		services.AddSingleton<IUiThread, InlineUiThread>();
		services.AddSingleton<IUserConfirmation, AlwaysYes>();
		using var provider = services.BuildServiceProvider();

		var approval = provider.GetRequiredService<ChangeApproval>();

		Assert.Equal(allow, approval.CanAutoApprove);
		Assert.False(approval.AutoApprove);
	}
}
