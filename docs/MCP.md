# Control a live GoPrevis scene with MCP

GoPrevis ships a local MCP server for AI clients that support the **stdio** transport. It lets a client inspect the scene currently in the editor, including unsaved edits, animate objects, and request images from a camera.

## Connect a client

1. Start GoPrevis and open your scene. Choose **Edit → Enable MCP for this window**. The editor shows its process ID (PID). The command-line option `-- --enable-mcp` also enables access for one launch.
2. Choose **Edit → Copy MCP client configuration** and add the entry to your MCP client. Its command is the absolute path of **GoPrevis.Mcp.exe**, installed under `tools\mcp` beside GoPrevis.exe. For the examples below, substitute the actual installation directory and your Windows account name.
3. Reconnect the client and ask it to inspect the scene. **get_scene** identifies the current camera, selection, and scene revision. Try asking “Show me a frame from the active camera before making any edits.”

Example for clients configured with a JSON server list:

```json
{
  "mcpServers": {
    "goprevis": {
      "command": "C:\\Users\\YourName\\AppData\\Local\\Programs\\GoPrevis\\tools\\mcp\\GoPrevis.Mcp.exe",
      "args": []
    }
  }
}
```

For clients with TOML server configuration:

```toml
[mcp_servers.goprevis]
command = 'C:\Users\YourName\AppData\Local\Programs\GoPrevis\tools\mcp\GoPrevis.Mcp.exe'
args = []
```

When two open GoPrevis processes both have MCP enabled, put the chosen PID in the arguments, for example `["--pid", "12345"]`. With one enabled editor the helper connects automatically. The helper keeps that editor's identity for the lifetime of the connection. After closing the editor or turning MCP off and back on, reconnect the client. A new launch can have a different PID.

## Work with a shot

| Tool | Purpose |
| --- | --- |
| `get_scene` | Read current scene information and object IDs. Use the query and paging parameters for large scenes. |
| `get_properties` | Inspect the properties of a specific object or camera before choosing a parameter path. |
| `search_library` | Find an available asset or motion and its library ID. |
| `apply_edits` | Submit a batch of edits using the revision returned by the editor. A successful batch can be undone as one edit. |
| `select_item`, `set_playhead` | Select an item or move the playhead in the open editor. |
| `preview_frame` | Return a rendered camera frame as a PNG for visual review. |
| `undo_edit` | Undo a supported MCP edit using the current expected revision. |

The tool schemas supplied by **tools/list** describe the available operations, required arguments, and limits. If the scene revision changes between inspection and editing, read the scene again and adjust the proposed batch. If rendering or editing is interrupted, inspect the scene before retrying.

## Local access

MCP starts disabled. Enable it only for an editor session you want a local client to control. Closing GoPrevis or turning access off ends the editor connection. The MCP helper runs as your own account, communicates through a local named pipe, and requires no API key. The client you choose may send scene data and preview images to its model provider under that client's settings. In a client shared by multiple people, consider which scene you have open before enabling access.

For automation, clients can use the current [per-request protocol and discovery](https://modelcontextprotocol.io/specification/2026-07-28/server/discover) or the [initialize handshake](https://modelcontextprotocol.io/specification/2025-11-25/basic/lifecycle). GoPrevis advertises tools over the [stdio transport](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio).
