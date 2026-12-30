using System.Globalization;
using DesktopMcp.Bridge;
using DesktopMcp.Protocol;

namespace SampleDesktopApp.Operations;

/// <summary>
/// The one write operation: check the arguments, then let the user decide in the app before anything changes.
/// </summary>
internal sealed class SetItemStatusOperation(TaskStore store, IUiThread uiThread, ChangeApproval approval) : IBridgeOperation
{
	private readonly TaskStore _store = store ?? throw new ArgumentNullException(nameof(store));
	private readonly IUiThread _uiThread = uiThread ?? throw new ArgumentNullException(nameof(uiThread));
	private readonly ChangeApproval _approval = approval ?? throw new ArgumentNullException(nameof(approval));

	public string Name => "items.setStatus";

	public string Description =>
		"Changes the status of one item to Open or Done. This CHANGES data in the desktop app: the app asks the user to confirm " +
		"(unless the user has allowed changes without asking for this session), and nothing changes if the user says no.";

	public bool IsReadOnly => false;

	public bool IsIdempotent => true;

	public IReadOnlyList<BridgeParameter> Parameters { get; } =
	[
		BridgeParameter.Integer("id", "The item id, as returned by items_list."),
		BridgeParameter.Text("status", "The new status: Open or Done."),
	];

	/// <summary>
	/// The app waits for the user to answer a dialog, so the MCP server allows more time than for a read.
	/// </summary>
	public TimeSpan? AnswerTimeout => TimeSpan.FromMinutes(5);

	public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
	{
		if (!OperationArguments.TryGetId(arguments, out var id) ||
			!arguments.TryGetValue("status", out var statusText) ||
			TaskStatuses.Normalize(statusText) is not { } status)
		{
			return Task.FromResult(BridgeResponse.Failure(BridgeErrors.InvalidArgument));
		}

		return _uiThread.InvokeAsync(() => SetStatus(id, status, cancellationToken), cancellationToken);
	}

	/// <summary>
	/// Runs on the UI thread: gets the user's OK (a dialog, or the session's auto-approve) and changes the item only then.
	/// </summary>
	private BridgeResponse SetStatus(int id, string status, CancellationToken cancellationToken)
	{
		var item = _store.Find(id);
		if (item is null)
			return BridgeResponse.Failure(BridgeErrors.NotFound);

		if (item.Status == status)
			return BridgeResponse.Success(item);

		var summary = string.Format(CultureInfo.InvariantCulture, "{0}. {1}: {2} → {3}", item.Id, item.Title, item.Status, status);
		var details = string.Format(
			CultureInfo.InvariantCulture,
			"An AI client wants to change the status of\n\n  {0}. {1}\n\nfrom {2} to {3}.\n\nAllow this change?",
			item.Id, item.Title, item.Status, status);
		if (!_approval.Approve(summary, details, cancellationToken))
			return BridgeResponse.Failure(BridgeErrors.Denied);

		// Changing the property (not replacing the item) keeps the user's selection in the grid.
		item.Status = status;
		return BridgeResponse.Success(item);
	}
}

internal static class OperationArguments
{
	public static bool TryGetId(IReadOnlyDictionary<string, string> arguments, out int id)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		id = 0;
		return arguments.TryGetValue("id", out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
	}
}
