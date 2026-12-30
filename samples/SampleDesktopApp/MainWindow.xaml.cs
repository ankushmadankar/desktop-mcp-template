using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesktopMcp.Bridge;

namespace SampleDesktopApp;

/// <summary>
/// The window gets everything from the DI container. It owns only UI: the grid, the selection, the bridge toggle and the auto-approve switch.
/// </summary>
public partial class MainWindow : Window
{
	private readonly BridgeServer _bridge;
	private readonly SelectionState _selection;
	private readonly ChangeApproval _approval;

	public MainWindow(TaskStore store, BridgeServer bridge, SelectionState selection, ChangeApproval approval)
	{
		ArgumentNullException.ThrowIfNull(store);
		_bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
		_selection = selection ?? throw new ArgumentNullException(nameof(selection));
		_approval = approval ?? throw new ArgumentNullException(nameof(approval));

		InitializeComponent();
		ItemsGrid.ItemsSource = store.Items;

		// The app forbids auto-approve (BridgeOptions.AllowAutoApprove = false): do not even show the switch.
		if (!_approval.CanAutoApprove)
			AutoApproveCheck.Visibility = Visibility.Collapsed;

		// Raised on the UI thread (the operation runs there), so the text can be set directly.
		_approval.AutoApproved += (_, summary) => LastChange.Text = $"Changed by the AI without asking ({DateTime.Now:HH:mm:ss}): {summary}";
		_approval.ApprovedTooLate += (_, summary) => LastChange.Text = $"NOT changed, the AI client had stopped waiting ({DateTime.Now:HH:mm:ss}): {summary}";
	}

	private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
		_selection.Selected = ItemsGrid.SelectedItem as TaskItem;

	private void OnBridgeOn(object sender, RoutedEventArgs e)
	{
		try
		{
			_bridge.Start();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Start throws when it cannot write the connection file; nothing has started then.
			BridgeToggle.IsChecked = false;
			MessageBox.Show(this, $"The AI bridge could not start:\n\n{ex.Message}", "AI bridge", MessageBoxButton.OK, MessageBoxImage.Warning);
			return;
		}

		BridgeToggle.Content = "AI bridge: on";
		AutoApproveCheck.IsEnabled = _approval.CanAutoApprove;
		ShowBridgeStatus();
	}

	private async void OnBridgeOff(object sender, RoutedEventArgs e)
	{
		// Auto-approve never outlives the bridge: turning the bridge on again starts with a dialog per change.
		AutoApproveCheck.IsChecked = false;
		AutoApproveCheck.IsEnabled = false;

		// async void: an exception here would close the app, so catch everything and tell the user.
		try
		{
			await _bridge.StopAsync();
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, $"The AI bridge did not stop cleanly:\n\n{ex.Message}", "AI bridge", MessageBoxButton.OK, MessageBoxImage.Warning);
		}

		// The user may have turned the bridge on again while the old one was still stopping.
		if (_bridge.IsRunning)
			return;

		BridgeToggle.Content = "AI bridge: off";
		BridgeStatus.Text = "The AI client cannot reach this app until you turn the bridge on.";
	}

	private void OnAutoApproveOn(object sender, RoutedEventArgs e)
	{
		var answer = MessageBox.Show(
			this,
			"The AI client will be able to change items without asking you first, until you clear this box or turn the AI bridge off.\n\n" +
			"Each change is shown at the bottom of the window.\n\nTurn this on?",
			"AI bridge: allow changes without asking",
			MessageBoxButton.YesNo,
			MessageBoxImage.Warning,
			MessageBoxResult.No);
		if (answer != MessageBoxResult.Yes)
		{
			AutoApproveCheck.IsChecked = false;
			return;
		}

		_approval.AutoApprove = true;
		ShowBridgeStatus();
	}

	private void OnAutoApproveOff(object sender, RoutedEventArgs e)
	{
		_approval.AutoApprove = false;
		if (_bridge.IsRunning)
			ShowBridgeStatus();
	}

	private void ShowBridgeStatus() =>
		BridgeStatus.Text = _approval.AutoApprove
			? "An AI client on this PC, as your Windows user, can now read the items and CHANGE them without asking you."
			: "An AI client on this PC, as your Windows user, can now read the items and ask to change them. You confirm every change.";
}
