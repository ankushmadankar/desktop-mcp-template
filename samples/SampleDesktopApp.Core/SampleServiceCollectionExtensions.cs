using DesktopMcp.Bridge.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using SampleDesktopApp.Operations;

namespace SampleDesktopApp;

public static class SampleServiceCollectionExtensions
{
	public const string AppName = "SampleDesktopApp";

	/// <summary>
	/// Registers the sample app's data and its bridge. The host app must also register <see cref="DesktopMcp.Bridge.IUiThread"/> and <see cref="DesktopMcp.Bridge.IUserConfirmation"/>.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="allowAutoApprove"><see langword="false"/> to require a confirmation for every change (no "without asking" switch).</param>
	public static IServiceCollection AddSampleApp(this IServiceCollection services, bool allowAutoApprove = true)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddSingleton<TaskStore>();
		services.AddSingleton<SelectionState>();

		services.AddDesktopMcpBridge(o =>
			{
				o.AppName = AppName;
				o.AllowAutoApprove = allowAutoApprove;
			})
			.AddOperation<AppInfoOperation>()
			.AddOperation<ListItemsOperation>()
			.AddOperation<GetItemOperation>()
			.AddOperation<GetSelectedItemOperation>()
			.AddOperation<SetItemStatusOperation>();

		return services;
	}
}
