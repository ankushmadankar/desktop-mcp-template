namespace DesktopMcp.Bridge;

/// <summary>
/// Asks the user to allow one change. Called on the UI thread. A WPF app shows a Yes/No dialog with No as the default; tests use a fake.
/// </summary>
public interface IUserConfirmation
{
	/// <param name="summary">One line, for example "2. Review the pull request: Open → Done".</param>
	/// <param name="details">The full question to show.</param>
	bool Confirm(string summary, string details);
}

/// <summary>
/// The one place where write operations get the user's OK: either the user answers each change, or the user has turned on
/// <see cref="AutoApprove"/> for this session.
/// </summary>
/// <remarks>
/// Use it only on the UI thread (inside <see cref="IUiThread.InvokeAsync{T}"/>). <see cref="AutoApprove"/> is meant to be set only by the
/// user in the app's UI, never by an operation: no bridge operation may change it, or the AI could turn off its own check.
/// Turn it off when the bridge stops. When the app forbids it (<see cref="BridgeOptions.AllowAutoApprove"/>), it cannot be turned on at all.
/// </remarks>
public sealed class ChangeApproval(IUserConfirmation confirmation, bool allowAutoApprove = true)
{
	private readonly IUserConfirmation _confirmation = confirmation ?? throw new ArgumentNullException(nameof(confirmation));
	private bool _autoApprove;

	/// <summary>
	/// Raised when a change was allowed without asking, so the app can show or log it.
	/// </summary>
	public event EventHandler<string>? AutoApproved;

	/// <summary>
	/// Raised when the user said yes after the AI client had stopped waiting. The change is not made, so the app should tell the user.
	/// </summary>
	public event EventHandler<string>? ApprovedTooLate;

	/// <summary>
	/// <see langword="false"/> when the app forbids auto-approve (<see cref="BridgeOptions.AllowAutoApprove"/>). The UI should then hide the switch.
	/// </summary>
	public bool CanAutoApprove { get; } = allowAutoApprove;

	/// <summary>
	/// When <see langword="true"/>, changes are allowed without a dialog. Off by default.
	/// </summary>
	/// <exception cref="InvalidOperationException">Set to <see langword="true"/> while <see cref="CanAutoApprove"/> is <see langword="false"/>.</exception>
	public bool AutoApprove
	{
		get => _autoApprove;
		set
		{
			if (value && !CanAutoApprove)
				throw new InvalidOperationException("Auto-approve is not allowed in this app (BridgeOptions.AllowAutoApprove is false).");

			_autoApprove = value;
		}
	}

	/// <summary>
	/// Returns <see langword="true"/> when the change is allowed.
	/// </summary>
	/// <param name="summary">One line about the change.</param>
	/// <param name="details">The full question to show.</param>
	/// <param name="cancellationToken">The token the operation got. It is cancelled when the AI client stops waiting or the bridge stops.</param>
	/// <exception cref="OperationCanceledException">Nobody waits for the answer any more: do not make the change.</exception>
	public bool Approve(string summary, string details, CancellationToken cancellationToken)
	{
		ArgumentException.ThrowIfNullOrEmpty(summary);
		ArgumentException.ThrowIfNullOrEmpty(details);

		cancellationToken.ThrowIfCancellationRequested();

		if (!AutoApprove)
		{
			if (!_confirmation.Confirm(summary, details))
				return false;

			// The dialog can stay open longer than the AI client waits. The client was then told that nothing came back, so a late yes must not count.
			if (cancellationToken.IsCancellationRequested)
			{
				ApprovedTooLate?.Invoke(this, summary);
				throw new OperationCanceledException(cancellationToken);
			}

			return true;
		}

		AutoApproved?.Invoke(this, summary);
		return true;
	}
}
