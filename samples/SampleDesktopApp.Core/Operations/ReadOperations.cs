using DesktopMcp.Bridge;
using DesktopMcp.Protocol;

namespace SampleDesktopApp.Operations;

/// <summary>
/// Read operations. Each one reads and serializes the app's state on the UI thread through <see cref="IUiThread"/>.
/// </summary>
internal sealed class AppInfoOperation(TaskStore store, IUiThread uiThread) : IBridgeOperation
{
	private readonly TaskStore _store = store ?? throw new ArgumentNullException(nameof(store));
	private readonly IUiThread _uiThread = uiThread ?? throw new ArgumentNullException(nameof(uiThread));

	public string Name => "app.info";

	public string Description => "Gets basic facts about the running desktop app: its name, version, the open project and how many items it has.";

	public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken) =>
		_uiThread.InvokeAsync(() => BridgeResponse.Success(new
		{
			App = "SampleDesktopApp",
			Version = typeof(AppInfoOperation).Assembly.GetName().Version?.ToString(),
			Project = _store.ProjectName,
			ItemCount = _store.Items.Count,
		}), cancellationToken);
}

internal sealed class ListItemsOperation(TaskStore store, IUiThread uiThread) : IBridgeOperation
{
	private readonly TaskStore _store = store ?? throw new ArgumentNullException(nameof(store));
	private readonly IUiThread _uiThread = uiThread ?? throw new ArgumentNullException(nameof(uiThread));

	public string Name => "items.list";

	public string Description => "Lists the items in the desktop app: id, title and status. Use items_get for the full details of one item.";

	public IReadOnlyList<BridgeParameter> Parameters { get; } =
		[BridgeParameter.Text("status", "Only items with this status (Open or Done). Leave out for all items.", required: false)];

	public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		arguments.TryGetValue("status", out var status);

		return _uiThread.InvokeAsync(() => BridgeResponse.Success(_store.Items
			.Where(i => string.IsNullOrEmpty(status) || string.Equals(i.Status, status, StringComparison.OrdinalIgnoreCase))
			.Select(i => new { i.Id, i.Title, i.Status })
			.ToList()), cancellationToken);
	}
}

internal sealed class GetItemOperation(TaskStore store, IUiThread uiThread) : IBridgeOperation
{
	private readonly TaskStore _store = store ?? throw new ArgumentNullException(nameof(store));
	private readonly IUiThread _uiThread = uiThread ?? throw new ArgumentNullException(nameof(uiThread));

	public string Name => "items.get";

	public string Description => "Gets all details of one item by its id.";

	public IReadOnlyList<BridgeParameter> Parameters { get; } = [BridgeParameter.Integer("id", "The item id, as returned by items_list.")];

	public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken)
	{
		// Arguments arrive as text: check every one before use.
		if (!OperationArguments.TryGetId(arguments, out var id))
			return Task.FromResult(BridgeResponse.Failure(BridgeErrors.InvalidArgument));

		return _uiThread.InvokeAsync(() => _store.Find(id) is { } item
			? BridgeResponse.Success(item)
			: BridgeResponse.Failure(BridgeErrors.NotFound), cancellationToken);
	}
}

internal sealed class GetSelectedItemOperation(SelectionState selection, IUiThread uiThread) : IBridgeOperation
{
	private readonly SelectionState _selection = selection ?? throw new ArgumentNullException(nameof(selection));
	private readonly IUiThread _uiThread = uiThread ?? throw new ArgumentNullException(nameof(uiThread));

	public string Name => "items.getSelected";

	public string Description => "Gets the item the user has selected in the desktop app right now, or null when nothing is selected.";

	public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken) =>
		_uiThread.InvokeAsync(() => BridgeResponse.Success(_selection.Selected), cancellationToken);
}
