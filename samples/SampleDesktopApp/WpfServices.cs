using System.Windows;
using System.Windows.Threading;
using DesktopMcp.Bridge;

namespace SampleDesktopApp;

/// <summary>
/// Runs bridge work on the WPF UI thread.
/// </summary>
internal sealed class WpfUiThread(Dispatcher dispatcher) : IUiThread
{
	private readonly Dispatcher _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

	public Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken) =>
		_dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
}

/// <summary>
/// Asks the user with a Yes/No dialog in front of the main window. No is the default, so Enter or Esc never allows a change.
/// </summary>
internal sealed class WpfConfirmation : IUserConfirmation
{
	private const string Title = "AI bridge: confirm change";

	public bool Confirm(string summary, string details)
	{
		var owner = Application.Current.MainWindow;
		owner?.Activate();
		var answer = owner is null
			? MessageBox.Show(details, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
			: MessageBox.Show(owner, details, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
		return answer == MessageBoxResult.Yes;
	}
}
