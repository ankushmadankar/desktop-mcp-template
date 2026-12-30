namespace DesktopMcp.Bridge;

/// <summary>
/// Runs work on the app's UI thread. Bridge operations run on a background thread, so they read app state through this.
/// </summary>
/// <remarks>
/// One small implementation per host:
/// <list type="bullet">
/// <item>WPF: <c>dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task</c> (see the sample app);</item>
/// <item>WinForms: <c>control.Invoke(action)</c> wrapped in a task.</item>
/// </list>
/// In unit tests use <see cref="InlineUiThread"/>.
/// </remarks>
public interface IUiThread
{
	Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken);
}

/// <summary>
/// Runs the work at once on the calling thread. For unit tests and for hosts without a UI thread (console, service).
/// </summary>
public sealed class InlineUiThread : IUiThread
{
	public Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(action);
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(action());
	}
}
