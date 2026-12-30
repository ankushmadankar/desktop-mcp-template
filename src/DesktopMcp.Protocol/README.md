# DesktopMcp.Protocol

Shared wire format for the DesktopMcp bridge and the `desktop-mcp` MCP server: request/answer records, error codes, operation descriptions (`BridgeDescription`, `BridgeParameter`), the connection file and a size-limited line reader.

You normally do not reference this package directly: `DesktopMcp.Bridge` brings it in.
