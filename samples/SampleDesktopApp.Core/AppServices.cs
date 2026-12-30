namespace SampleDesktopApp;

/// <summary>
/// The row the user has selected. The window sets it on the UI thread; operations read it through <see cref="DesktopMcp.Bridge.IUiThread"/>.
/// </summary>
public sealed class SelectionState
{
	public TaskItem? Selected { get; set; }
}
