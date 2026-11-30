# Installing GoPrevis on Windows

1. Open **GoPrevis-0.23.0-Windows-x64-Setup.exe** on 64-bit Windows.
2. Use the suggested installation folder, or choose a different folder in the installer. Select **Create a desktop shortcut** if you want one.
3. Select **Install**, then **Launch GoPrevis**. Next time, open **GoPrevis** from the Windows Start menu.

Setup installs GoPrevis for your Windows account. It includes the Godot and .NET runtimes, FFmpeg, the MCP helper, the English PDF guide and example scenes. The default executable is `%LOCALAPPDATA%\Programs\GoPrevis\GoPrevis.exe`.

## Open a scene

Double-click a **.goprevis** project or a **.goprevispack** scene archive in File Explorer. If Windows asks which app to use, choose **GoPrevis**. You can also use **File → Open project…** in GoPrevis.

For a first look, open **examples\city-street-15s.goprevis** in your installation folder. Use **File → Save project as…** to make your own editable copy in Documents.

## Connect an MCP client

Open the scene you want to control. Choose **Edit → Enable MCP for this window**, then **Edit → Copy MCP client configuration**. Paste the configuration into your client's MCP settings. Setup places the helper at `tools\mcp\GoPrevis.Mcp.exe` inside the installation directory.

## Update or uninstall

Run the newer setup to update an existing installation. Quit GoPrevis before updating so Windows can replace its executable and runtime files.

To remove the application, open **Settings → Apps → Installed apps**, find **GoPrevis**, and select **Uninstall**. Store your own projects and archives in a folder such as Documents. Uninstall removes installed program files and shortcuts. Your projects and user library are kept in their own locations.

## Build the installer from source

Run `.\build.ps1 -Test` to export the application. With Inno Setup 6.3 or newer installed on the build machine, run `.\build-installer.ps1` from the source checkout. The installer and its SHA-256 checksum appear in **build**. If ISCC is installed in a custom folder, pass its full path using `-Compiler`.
