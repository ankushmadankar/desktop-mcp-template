using System.Windows;
using DesktopMcp.Bridge;
using Microsoft.Extensions.DependencyInjection;

namespace SampleDesktopApp;

/// <summary>
/// The composition root: every service is registered here and the window is resolved from the container.
/// </summary>
public partial class App : Application
{
	private ServiceProvider? _services;

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);

		var services = new ServiceCollection();
		services.AddSampleApp();

		// The UI pieces that only the WPF app can supply.
		services.AddSingleton<IUiThread>(new WpfUiThread(Dispatcher));
		services.AddSingleton<IUserConfirmation, WpfConfirmation>();
		services.AddSingleton<MainWindow>();

		_services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
		var window = _services.GetRequiredService<MainWindow>();
		MainWindow = window;
		window.Show();
	}

	protected override void OnExit(ExitEventArgs e)
	{
		// Disposes the BridgeServer too, which deletes the connection file without waiting on the UI thread.
		_services?.Dispose();
		base.OnExit(e);
	}
}
