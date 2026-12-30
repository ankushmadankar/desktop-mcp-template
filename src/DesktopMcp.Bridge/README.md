# DesktopMcp.Bridge

Lets an AI client read data from your running Windows desktop app, and change it with the user's confirmation, through the generic `desktop-mcp` MCP server.

```csharp
internal sealed class ListItemsOperation(ItemStore store, IUiThread uiThread) : IBridgeOperation
{
    public string Name => "items.list";                       // MCP tool name: items_list
    public string Description => "Lists the items: id, title and status.";
    public IReadOnlyList<BridgeParameter> Parameters { get; } =
        [BridgeParameter.Text("status", "Only items with this status.", required: false)];

    public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
        uiThread.InvokeAsync(() => BridgeResponse.Success(store.List(args.GetValueOrDefault("status"))), ct);
}

var bridge = new BridgeServer(new BridgeOptions { AppName = "MyApp" }, new BridgeDispatcher([new ListItemsOperation(store, uiThread)]));
bridge.Start();          // from a toggle the user turns on
await bridge.StopAsync();
```

- Current Windows user only (`PipeOptions.CurrentUserOnly`), random pipe name, session secret, size and time limits.
- Only registered operations run; errors cross as codes, never as stack traces.
- Write operations (`IsReadOnly => false`) must get the user's OK through `ChangeApproval.Approve(summary, details, cancellationToken)`: a dialog from your `IUserConfirmation`, or the user's own per-session `AutoApprove` (set it only from your UI, never from an operation). `BridgeOptions.AllowAutoApprove = false` forbids auto-approve completely.
- Run UI work through `IUiThread` (WPF dispatcher, WinForms `Invoke`; `InlineUiThread` for tests).
- With Microsoft.Extensions.DependencyInjection, use `DesktopMcp.Bridge.DependencyInjection`.
