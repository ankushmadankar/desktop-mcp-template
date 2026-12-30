# Desktop MCP template

A reusable template that lets an AI client (Claude Code, Claude Desktop or any other MCP client) **read data from a running Windows desktop app, and change it with the user's confirmation**. It is a plain learning template: small, tested, and with no product code in it. It also builds into **NuGet packages**, so an app only adds a package and writes its operations.

The design, its costs and its limits are explained in the [case study](https://ankushmadankar.github.io/desktop-mcp.html). To see it work, go to [Try the sample](#try-the-sample-5-minutes).

**You need:** Windows and the .NET 10 SDK. The packages are not on nuget.org; you build them yourself (see below).

```
 AI client (Claude Code …)
      │  MCP over stdio (JSON-RPC on stdin/stdout)
      ▼
 desktop-mcp --app MyApp          ← ONE generic MCP server (a .NET tool); its tools come from the app
      │  named pipe: one JSON line per request / answer
      │  (current Windows user only, random pipe name, session secret)
      ▼
 BridgeServer inside your app     ← started when the user turns on "AI bridge"
      │  bridge.describe → the list of operations, with descriptions and parameters
      ▼
 IBridgeOperation list            ← the only things the AI can reach
```

**Why two processes?** The AI client starts MCP servers as separate programs and talks to them over stdin/stdout. Your desktop app is already running with its own state (open documents, selection, map …), so the MCP server cannot *be* the app. The bridge is a small door into the running app, and the MCP server is the translator between MCP and that door.

**Why one generic server?** Each operation describes itself: name, description, parameters, read-only or write. The server asks the bridge for that list (`bridge.describe`) and offers each operation as an MCP tool (`items.setStatus` → `items_setStatus`). So the server never changes per app: you write operations, not tools.

## Packages

| Package | Kind | Who uses it | Contents |
|---|---|---|---|
| **`DesktopMcp.Bridge`** | library, net8.0 | **your desktop app** | `BridgeServer`, `BridgeDispatcher`, `IBridgeOperation` / `BridgeOperation`, `BridgeOptions`, `IUiThread` / `InlineUiThread`, `ChangeApproval` / `IUserConfirmation` |
| **`DesktopMcp.Bridge.DependencyInjection`** | library, net8.0 | your app, if it uses `Microsoft.Extensions.DependencyInjection` | `services.AddDesktopMcpBridge(o => …).AddOperation<T>()` |
| `DesktopMcp.Protocol` | library, net8.0 | pulled in by both sides | wire format, operation descriptions, connection file |
| **`DesktopMcp.Server`** | **.NET tool** (net10.0), command `desktop-mcp` | **the user's PC** | the generic MCP server |

net8.0 for the libraries, so .NET 8 hosts and .NET 10 hosts can both use them.

Build the packages (Release, into `artifacts\packages`):
```powershell
dotnet pack DesktopMcpTemplate.slnx -c Release
```
They have version 0.3.0, XML docs, symbol packages (`.snupkg`) and a README each.

## Use it in your app (with the packages)

1. **Add the package** (from a feed that has the packages, for example a folder feed or an internal Azure Artifacts feed):
   ```powershell
   dotnet add package DesktopMcp.Bridge.DependencyInjection
   ```
2. **Pick an app name**, for example `MyPlanner`. The app and the server find each other through `%LOCALAPPDATA%\DesktopMcp\<app name>\bridge.json`. Allowed: letters, digits, `.`, `-`, `_`.
3. **Write operations**, one class per thing the AI may read or change. The description members become the MCP tool:
   ```csharp
   internal sealed class DocumentInfoOperation(IDocumentService documents, IUiThread uiThread) : IBridgeOperation
   {
       private readonly IDocumentService _documents = documents ?? throw new ArgumentNullException(nameof(documents));
       private readonly IUiThread _uiThread = uiThread ?? throw new ArgumentNullException(nameof(uiThread));

       public string Name => "document.getInfo";                                  // tool: document_getInfo
       public string Description => "Gets the name and page count of the open document.";
       public IReadOnlyList<BridgeParameter> Parameters { get; } = [];           // e.g. BridgeParameter.Integer("page", "…")

       public Task<BridgeResponse> ExecuteAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
           _uiThread.InvokeAsync(() => BridgeResponse.Success(new { _documents.Current.Name, _documents.Current.PageCount }), ct);
   }
   ```
   - **Description:** what the tool does and returns, for the AI. A write operation sets `IsReadOnly => false` and says that it CHANGES data.
   - **Parameters:** `BridgeParameter.Text/Integer/Number/Boolean(name, description, required)`. They become the tool's JSON Schema; the server checks required ones and passes all values to you as text.
   - **Answer time:** `AnswerTimeout` raises the server's 60-second wait for this operation, for example when it waits for a dialog.
   - Operations run on a **background thread**. Read UI state through **`IUiThread`**, one small implementation per host:
     - WPF: `dispatcher.InvokeAsync(action, DispatcherPriority.Normal, ct).Task` (see `WpfUiThread` in the sample);
     - WinForms: `control.Invoke(...)`;
     - unit tests: `InlineUiThread`.
   - **Check every argument** (they come from the AI). Return `BridgeErrors.InvalidArgument` or `BridgeErrors.NotFound` instead of throwing. An exception becomes the code `failed`; the details stay in your log.
   - For a quick operation without a class: `new BridgeOperation("name", (args, ct) => …, description: "…", parameters: […])`.
4. **Register the bridge** (dependency injection):
   ```csharp
   services.AddDesktopMcpBridge(o => o.AppName = "MyPlanner")   // BridgeServer + BridgeDispatcher, singletons
       .AddOperation<DocumentInfoOperation>()                    // each operation is a singleton IBridgeOperation
       .AddOperation<SetPageTitleOperation>();
   services.AddSingleton<IUiThread>(new WpfUiThread(Dispatcher)); // your host's UI thread
   ```
   - Inject `BridgeServer` where the user turns the bridge on, and call `Start()` / `StopAsync()` there. It never starts by itself: the user decides.
   - Disposing the container (at app exit) disposes the server, which deletes the connection file without waiting on the UI thread.
   - Mistakes fail early, when the dispatcher is created: duplicate names, a reserved name (`bridge.describe`, or one that gives the tool `bridge_status`), bad characters, an unknown parameter type.
   - Without DI: `new BridgeServer(new BridgeOptions { AppName = "MyPlanner" }, new BridgeDispatcher(operations))`.
5. **Install the server once per PC, and register it** with your app name:
   ```powershell
   dotnet tool install -g DesktopMcp.Server --add-source <folder or feed with the packages>
   claude mcp add my-planner --scope user -- desktop-mcp --app MyPlanner
   ```

The sample app (`samples/`) shows all of this: `SampleDesktopApp.Core` has the operations and `AddSampleApp()`, and `SampleDesktopApp/App.xaml.cs` is the composition root.

## Try the sample (5 minutes)

1. Build and test (from the template folder):
   ```powershell
   dotnet build DesktopMcpTemplate.slnx
   ```
   ```powershell
   dotnet test tests\DesktopMcp.Tests\DesktopMcp.Tests.csproj --no-build
   ```
2. Start `samples\SampleDesktopApp\bin\Debug\net10.0-windows\SampleDesktopApp.exe` and click **AI bridge: off** so it says **on**.
3. Register the server (here straight from the build output; with the package it is `desktop-mcp --app SampleDesktopApp`):
   ```powershell
   claude mcp add sample-app --scope user -- "<template folder>\src\DesktopMcp.Server\bin\Debug\net10.0\DesktopMcp.Server.exe" --app SampleDesktopApp
   ```
4. Start a new Claude Code session and ask: *"Which tasks are still open in the sample app?"*, *"What is selected in the sample app?"* or *"Mark Review the pull request as done."*

The sample's tools: `app_info`, `items_list`, `items_get`, `items_getSelected`, `items_setStatus` (asks you in the app), and the built-in `bridge_status`.

## What the generic server does

- **Tools from the app.** On `tools/list` it asks the bridge (`bridge.describe`) and offers each operation as a tool, with its description, JSON Schema and read-only / idempotent hints.
- **Works while the app is closed.** The last tool list is cached in `%LOCALAPPDATA%\DesktopMcp\<app>\tools-cache.json`, so the tools are still listed; calling one says "The AI bridge in '<app>' is not running …".
- **Tells the client when the app comes and goes.** It watches the connection file and sends `notifications/tools/list_changed` when the bridge turns on or off.
- **`bridge_status`** says whether the bridge is on and which operations it offers.
- **Protocol version.** If the app and the server speak different protocol versions, the AI gets a clear "update the older one" message.

Tested on 2026-12-21 with a fresh console app that used **only the packages** and the tool installed from them:
- the tool list came from the app, with `word` marked as required;
- the call returned the matching notes, and a missing argument gave "The argument 'word' is required.";
- after the app closed, the server sent `tools/list_changed` by itself, the cached list still showed, and calls said the app is not running.

## Security model (keep it)

- **Off by default.** The user turns the bridge on in the app, and it stops with the app.
- **Same user only.** The pipe has `PipeOptions.CurrentUserOnly`, so other Windows users and services cannot connect.
- **Random pipe name and session secret.** Both are new on every start. The secret is in the connection file in the user's own profile, and is checked in constant time. `bridge.describe` needs the secret too.
- **Allow-list.** Only registered operation names run. Everything else gets `unknown_operation`. The server passes only declared parameters.
- **Size limits.** 64 KB (characters) per request into the app, 4 MB per answer into the server.
- **Time limits.** The bridge drops a client that sends nothing for 30 seconds, so a silent client cannot block it. The server waits at most 60 seconds for an answer, or the operation's `AnswerTimeout` (5 minutes for the sample's `items_setStatus`, which waits for a person).
- **No details leak.** Errors cross the pipe as codes; exceptions stay in the app's log.
- **Changes need the user.** Every write goes through `ChangeApproval`: a dialog per change, or the user's own per-session auto-approve (see below).
- **Stale files.** The server checks that the process id in the connection file still runs **and** has the same start time (Windows reuses process ids), so a crashed app gives a clear message and not a time-out. The app writes the file to a temporary name and moves it into place, so a server that reads it at the same moment neither blocks the app nor sees half a file.

**What this does not protect against:** any program that runs as *your* Windows user can read the connection file and call the bridge, just like it could read your other files. The bridge keeps out other users and other machines, not malware in your own account. That is why changes need a Yes in the app's own dialog, and why the bridge is off until you turn it on.

### Write operations: the `items_setStatus` example

All sample tools read, except one: `items_setStatus` (operation `items.setStatus`) shows the pattern for changing data. Follow it for every write operation:
- **Clear description, marked as a write.** The description says that it CHANGES data, and `IsReadOnly => false`, so the server marks the tool as not read-only and as possibly destructive, and the AI client asks before calling it.
- **Strict arguments.** The id must be a number, and the status only `Open` or `Done`. Anything else gets `invalid_argument`.
- **The user decides in the app.** The operation calls `ChangeApproval.Approve(summary, details, cancellationToken)` on the UI thread. That shows the app's `IUserConfirmation` (a Yes/No dialog, **No** as the default). On No it returns `denied`, and the AI sees "The user said no in the desktop app. Nothing was changed."
- **A late Yes does not count.** When the AI client stops waiting, the bridge cancels the request. `Approve` then throws instead of allowing the change, and `ChangeApproval.ApprovedTooLate` lets the app tell the user. Always pass on the operation's own `cancellationToken`.
- **Nothing changes before Yes.** A status that is already set returns at once, with no dialog.
- In a real app, also make the change undoable and log it.

### Auto-approve: changes without a dialog (optional, per session)

When the user trusts the AI for a while, asking for every change gets slow. `ChangeApproval.AutoApprove` lets changes through without the dialog. In the sample it is the box **"Allow AI changes without asking (this session only)"**:
- **Only the user can turn it on**, in the app's UI. No bridge operation may set it, or the AI could switch off its own check.
- **Off by default, never saved.** It is only enabled while the bridge is on, and turning the bridge off clears it.
- **A warning first.** Ticking the box asks "Turn this on?" with **No** as the default.
- **Visible.** The status line says the AI can change items without asking, and each such change is shown at the bottom (`ChangeApproval.AutoApproved` event), for example "Changed by the AI without asking (16:05:46): 4. Update the README: Open → Done".
- **The app can forbid it.** `BridgeOptions.AllowAutoApprove = false` (for example by company policy) means every change needs a dialog: `ChangeApproval.CanAutoApprove` is false, setting `AutoApprove` throws, and the sample hides the box. The option can only forbid auto-approve, never turn it on.
  ```csharp
  services.AddDesktopMcpBridge(o => { o.AppName = "MyPlanner"; o.AllowAutoApprove = false; });
  ```
- **The AI is told.** The tool's description says the app asks *unless the user has allowed changes without asking*, and the AI client (for example Claude Code) still asks before it calls a tool that is not read-only, unless you allowed that tool there too.

## MCP basics, in short

- An **MCP server** offers **tools** (functions with a name, a description and an input schema). The AI client lists them and calls them when they help answer the user.
- **stdio transport:** the client starts the server and sends JSON-RPC messages on stdin; answers come on stdout. So **nothing else may be written to stdout**. The server sends all logging to stderr (`Program.cs`).
- This server uses the C# SDK's low-level handlers (`WithListToolsHandler`, `WithCallToolHandler`) because its tools are only known at run time. For fixed tools, the SDK's `[McpServerTool]` attributes are simpler.
- A tool error is a result with `isError: true` and a text the AI can read, not a protocol failure.

## Limits

- Windows only (named pipes with `CurrentUserOnly`, `%LOCALAPPDATA%`).
- One client connection at a time per app. While a dialog is open, other calls get the message that the app is busy. That is enough for one AI client; open a second pipe instance if you need more.
- One app instance per app name: a second instance overwrites the connection file, and the first one cannot be reached after that until its bridge is turned off and on. Add the process id to the app name if you need several.
- Not for .NET Framework hosts yet (for example Office VSTO add-ins): that needs a net48 build of the bridge with a `PipeSecurity` rule instead of `CurrentUserOnly`.
- MCP clients load servers from their own settings. `claude mcp add` registers the server for Claude Code; other clients (for example Claude Desktop) have their own config file. Check your client's documentation.

## Licence and credits

MIT, see [LICENSE](LICENSE).

The idea started from [MCP-Server-ArcGIS-Pro-AddIn](https://github.com/nicogis/MCP-Server-ArcGIS-Pro-AddIn) by nicogis (MIT): an ArcGIS Pro add-in, a named pipe and an MCP server. This template makes it work for any Windows app on .NET 8 or later, and adds the security rules, the tools that describe themselves, and the user's approval for changes. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
