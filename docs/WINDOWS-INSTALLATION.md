# Installing GoPrevis on Windows

1. Open **GoPrevis-0.36.0-Windows-x64-Setup.exe** on 64-bit Windows.
2. Use the suggested installation folder, or choose a different folder in the installer. Review the **Python environment** page. On a new workstation, keep the environment selected to install Python, NumPy and Pillow. Select **Create a desktop shortcut** if you want one.
3. Select **Install**, then **Launch GoPrevis**. Next time, open **GoPrevis** from the Windows Start menu.

Setup installs GoPrevis for your Windows account. It includes the Godot and .NET runtimes, FFmpeg, the MCP helper, the English PDF guide and example scenes. The default executable is `%LOCALAPPDATA%\Programs\GoPrevis\GoPrevis.exe`.

## Python environment

GoPrevis includes its own base Python and the wheels for NumPy and Pillow in an offline maintenance installer. During installation it creates a standard Python virtual environment (`venv`) at the chosen destination. Setup checks that the environment can perform a NumPy calculation and process a PNG with Pillow.

If you skipped this component or it needs repair, open **Tools → Python environment…** in GoPrevis. Check the status and use the install or repair button. The same maintenance installer is available under `tools\runtime-setup` in the program folder. Use the environment dialog again after moving a portable copy to a different folder.

To run a script for modeling or texture preparation, copy the interpreter path from this dialog. For example, in PowerShell with the default installation:

```powershell
& "$env:LOCALAPPDATA\Programs\GoPrevis\tools\python\venv\Scripts\python.exe" -E -s "C:\Projects\Scene\make_assets.py"
```

The flags ignore inherited Python environment variables and user-wide packages while allowing imports beside your script. No separate Python install, environment activation or package download is needed on the workstation. Keep your scripts, models, textures and outputs in your project directories. GoPrevis can recreate its managed environment during repair. An external agent can request the interpreter path with the local MCP tool `get_python_environment`. Blender is a separate installation for native `.blend` export.

For unattended workstation setup, pass `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /PYTHONRUNTIME=yes` to the Windows installer. Use `/PYTHONRUNTIME=no` to defer the environment. The offline component installer is included in either case.

## Open a scene

Double-click a **.goprevis** project or a **.goprevispack** scene archive in File Explorer. If Windows asks which app to use, choose **GoPrevis**. You can also use **File → Open project…** in GoPrevis.

For a first look, open **examples\city-street-15s.goprevis** in your installation folder. Use **File → Save project as…** to make your own editable copy in Documents.

## Choose an AI Director model

Open **AI Director** and choose a model from **Featured** or **Budget**. Gemini 3.8 Flash is under **Budget**. To see other compatible OpenRouter models, click **Browse models…**, type part of the name, select a row and click **Use model**. The browser shows input and output prices per million tokens. Browsing uses the public catalog. To generate a shot, connect your own key through **Connection…**.

## Use a local model

Start **Marvin** on the same computer, then choose **Local · Marvin** in AI Director. No key is needed and nothing is charged. The line under the model shows whether Marvin is ready, still loading or not running.

- **Thinking** sets how long the model thinks before each step. **Quick** suits small edits, **Thorough** whole scenes. A new scene takes minutes, a small edit usually under one.
- Load a model that sees images and has room for a long conversation; a whole scene needs about 100,000 tokens of context.
- The model answers one request at a time. When Marvin is working on something else, the shot waits for its turn.
- When Marvin is closed or switches its model during a request, the request pauses. Start Marvin again and click **Resume**.
- Marvin is found by itself. If it uses another address, enter it in **Connection…**.

## Connect an MCP client

When GoPrevis is running with **Tools → Allow local AI agents (MCP)** enabled (default), it hosts a loopback-only **Streamable HTTP MCP** endpoint at **`http://127.0.0.1:43900/mcp`** (fallback ports `43900–43909` for additional open windows). No background helper runs when GoPrevis is closed.

For **Codex**, register the Streamable HTTP endpoint once:

```powershell
codex mcp add goprevis --url http://127.0.0.1:43900/mcp
```

For **Claude Code**, register the HTTP transport once:

```powershell
claude mcp add --transport http goprevis http://127.0.0.1:43900/mcp
```

For **Antigravity** and other Streamable HTTP MCP clients, copy the live endpoint or client snippet via **Tools → Copy MCP HTTP URL** or **Tools → Copy MCP client configuration**:

```json
{
  "mcpServers": {
    "goprevis": {
      "type": "http",
      "url": "http://127.0.0.1:43900/mcp"
    }
  }
}
```

A passive legacy stdio helper (**goprevis-mcp.exe** / **GoPrevis.Mcp.exe**) remains installed under `tools\mcp\` for stdio-only clients or offline help lookups while GoPrevis is closed. [GoPrevis MCP guide](MCP.md)

## Update or uninstall

Save your work and quit GoPrevis before running the newer setup. Setup updates both installed MCP command names even if an AI client is still using a previous helper. You can keep Codex and Claude Desktop open. Their next connection uses the updated helper.

To remove the application, open **Settings → Apps → Installed apps**, find **GoPrevis**, and select **Uninstall**. Store your own projects and archives in a folder such as Documents. Uninstall removes installed program files and shortcuts. Your projects and user library are kept in their own locations.

## Build the installer from source

Run `.\build.ps1` to export the application. On the build machine, run `.\build-installer.ps1` with Inno Setup and Python available. The packaging step fetches the locked CPython distribution and wheels, checks their hashes and builds the offline component installer. Subsequent builds can use the local download cache. The Windows installer and its SHA-256 checksum appear in **build**. If ISCC is installed in a custom folder, pass its full path using `-Compiler`.
