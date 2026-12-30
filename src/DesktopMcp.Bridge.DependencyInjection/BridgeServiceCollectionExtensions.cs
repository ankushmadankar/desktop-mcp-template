using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DesktopMcp.Bridge.DependencyInjection;

public static class BridgeServiceCollectionExtensions
{
	/// <summary>
	/// Registers the bridge: <see cref="BridgeServer"/> and <see cref="BridgeDispatcher"/> as singletons, configured by <see cref="BridgeOptions"/>.
	/// Add operations with the returned builder. The server does not start by itself: inject <see cref="BridgeServer"/> where the user turns it on.
	/// </summary>
	/// <example>
	/// <code>
	/// services.AddDesktopMcpBridge(o => o.AppName = "MyApp")
	///     .AddOperation&lt;ListItemsOperation&gt;()
	///     .AddOperation&lt;SetItemStatusOperation&gt;();
	/// </code>
	/// </example>
	public static IBridgeBuilder AddDesktopMcpBridge(this IServiceCollection services, Action<BridgeOptions> configure)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configure);

		services.AddOptions<BridgeOptions>().Configure(configure);

		// Factories, because BridgeDispatcher's logger is optional and BridgeServer has two constructors.
		services.TryAddSingleton(sp => new BridgeDispatcher(
			sp.GetServices<IBridgeOperation>(),
			sp.GetService<ILogger<BridgeDispatcher>>()));
		services.TryAddSingleton(sp => new BridgeServer(
			sp.GetRequiredService<IOptions<BridgeOptions>>().Value,
			sp.GetRequiredService<BridgeDispatcher>(),
			sp.GetService<ILogger<BridgeServer>>()));

		// For write operations. Needs an IUserConfirmation from the host app, but only when an operation asks for ChangeApproval.
		services.TryAddSingleton(sp => new ChangeApproval(
			sp.GetRequiredService<IUserConfirmation>(),
			sp.GetRequiredService<IOptions<BridgeOptions>>().Value.AllowAutoApprove));

		return new BridgeBuilder(services);
	}
}

/// <summary>
/// Adds operations to the bridge. Each operation is a singleton <see cref="IBridgeOperation"/>, so it can take its own dependencies.
/// </summary>
public interface IBridgeBuilder
{
	IServiceCollection Services { get; }

	IBridgeBuilder AddOperation<TOperation>()
		where TOperation : class, IBridgeOperation;

	IBridgeBuilder AddOperation(IBridgeOperation operation);
}

internal sealed class BridgeBuilder(IServiceCollection services) : IBridgeBuilder
{
	public IServiceCollection Services { get; } = services ?? throw new ArgumentNullException(nameof(services));

	public IBridgeBuilder AddOperation<TOperation>()
		where TOperation : class, IBridgeOperation
	{
		Services.TryAddEnumerable(ServiceDescriptor.Singleton<IBridgeOperation, TOperation>());
		return this;
	}

	public IBridgeBuilder AddOperation(IBridgeOperation operation)
	{
		ArgumentNullException.ThrowIfNull(operation);
		Services.AddSingleton(operation);
		return this;
	}
}
