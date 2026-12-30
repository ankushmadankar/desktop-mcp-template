# DesktopMcp.Bridge.DependencyInjection

```csharp
services.AddDesktopMcpBridge(o => o.AppName = "MyApp")
    .AddOperation<ListItemsOperation>()
    .AddOperation<SetItemStatusOperation>();
services.AddSingleton<IUiThread>(new WpfUiThread(Dispatcher)); // your host's UI thread
```

Registers `BridgeServer` and `BridgeDispatcher` as singletons and each operation as `IBridgeOperation`. Inject `BridgeServer` where the user turns the bridge on; it never starts by itself.
