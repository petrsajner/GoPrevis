# Installing GoPrevis on Windows

1. Open **GoPrevis-0.26.0-Windows-x64-Setup.exe** on 64-bit Windows.
2. Use the suggested installation folder, or choose a different folder in the installer. Select **Create a desktop shortcut** if you want one.
3. Select **Install**, then **Launch GoPrevis**. Next time, open **GoPrevis** from the Windows Start menu.

Setup installs GoPrevis for your Windows account. It includes the Godot and .NET runtimes, FFmpeg, the MCP helper, the English PDF guide and example scenes. The default executable is `%LOCALAPPDATA%\Programs\GoPrevis\GoPrevis.exe`.

## Open a scene

Double-click a **.goprevis** project or a **.goprevispack** scene archive in File Explorer. If Windows asks which app to use, choose **GoPrevis**. You can also use **File → Open project…** in GoPrevis.

For a first look, open **examples\city-street-15s.goprevis** in your installation folder. Use **File → Save project as…** to make your own editable copy in Documents.

## Choose an AI Director model

Open **AI Director** and choose a model from **Featured** or **Budget**. Gemini 3.8 Flash is under **Budget**. To see other compatible OpenRouter models, click **Browse models…**, type part of the name, select a row and click **Use model**. The browser shows input and output prices per million tokens. Browsing uses the public catalog. To generate a shot, connect your own key through **Connection…**.

## Connect an MCP client

Setup installs the **goprevis-mcp.exe** command and adds its directory to the Windows user PATH. Register the command once in each AI client that should control GoPrevis. Windows launches the server on behalf of the client. The server can answer manual and capability questions while the editor is closed. A live-scene request can start GoPrevis and connect automatically.

For **Codex**, run this PowerShell command once. It uses the executable from the default installation:

```powershell
codex mcp add goprevis -- "$env:LOCALAPPDATA\Programs\GoPrevis\tools\mcp\goprevis-mcp.exe"
```

For **Claude Desktop**, open **Settings → Developer → Edit Config**, add a `goprevis` entry to the existing `mcpServers` object, save, and restart Claude Desktop. This example shows the structure of a new configuration file. Substitute your account name and installation folder:

```json
{
  "mcpServers": {
    "goprevis": {
      "command": "C:\\Users\\YourName\\AppData\\Local\\Programs\\GoPrevis\\tools\\mcp\\goprevis-mcp.exe",
      "args": []
    }
  }
}
```

Other stdio MCP clients can use the full executable path or `goprevis-mcp.exe` when they inherit the updated PATH. If the client was running during installation, restart it before using the short command. Ask the client to read the GoPrevis guide, then inspect the live scene. Existing client configurations that use `GoPrevis.Mcp.exe` in the same directory also work. [GoPrevis MCP guide](MCP.md) · [Claude Desktop configuration reference](https://modelcontextprotocol.io/docs/develop/connect-local-servers)

## Update or uninstall

Save your work and quit GoPrevis before running the newer setup. Setup updates both installed MCP command names even if an AI client is still using a previous helper. You can keep Codex and Claude Desktop open. Their next connection uses the updated helper.

To remove the application, open **Settings → Apps → Installed apps**, find **GoPrevis**, and select **Uninstall**. Store your own projects and archives in a folder such as Documents. Uninstall removes installed program files and shortcuts. Your projects and user library are kept in their own locations.

## Build the installer from source

Run `.\build.ps1 -Test` to export the application. With Inno Setup 6.3 or newer installed on the build machine, run `.\build-installer.ps1` from the source checkout. The installer and its SHA-256 checksum appear in **build**. If ISCC is installed in a custom folder, pass its full path using `-Compiler`.
