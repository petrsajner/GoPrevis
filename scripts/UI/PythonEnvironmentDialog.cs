using Godot;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

internal partial class PythonEnvironmentDialog : AcceptDialog
{
    readonly Label _status = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    readonly Label _versions = new();
    readonly LineEdit _path = new() { Editable = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    readonly Button _copy = new() { Text = "Copy path" };
    readonly Button _check = new() { Text = "Check again" };
    readonly Button _install = new();
    readonly CancellationTokenSource _lifetime = new();
    PythonEnvironmentStatus? _result;
    internal string ApplicationDirectory { get; set; } = Path.GetDirectoryName(OS.GetExecutablePath())!;
    bool _working;

    public override void _Ready()
    {
        Title = "Python environment";
        Exclusive = true;
        Transient = true;
        WrapControls = false;
        MinSize = new Vector2I(425,240);
        GetOkButton().Text = "Close";
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 9);
        AddChild(box);
        box.AddChild(_status);
        box.AddChild(_versions);
        box.AddChild(new Label { Text = "GoPrevis interpreter" });
        var location = new HBoxContainer();
        box.AddChild(location);
        location.AddChild(_path);
        location.AddChild(_copy);
        var actions = new HBoxContainer();
        actions.AddChild(_check);
        actions.AddChild(_install);
        box.AddChild(actions);
        _copy.Pressed += () => { if (_result?.Executable is {} path) DisplayServer.ClipboardSet(path); };
        _check.Pressed += () => _ = CheckAsync();
        _install.Pressed += () => _ = RunSetupAsync();
        TreeExiting += _lifetime.Cancel;
    }

    internal void Open()
    {
        PopupCenteredClamped(new Vector2I(555,265),.92f);
        if (!_working) _ = CheckAsync();
    }

    void ShowBusy(string text)
    {
        _working = true;
        _status.Text = text;
        _copy.Disabled = _check.Disabled = _install.Disabled = true;
        _install.Visible = _result?.SetupExecutable != null;
    }

    async Task CheckAsync()
    {
        if (_working || _lifetime.IsCancellationRequested) return;
        ShowBusy("Checking the private Python interpreter, NumPy and Pillow…");
        try
        {
            var result = await GoPrevisPython.CheckAsync(ApplicationDirectory, _lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            _result = result;
            _status.Text = result.Message;
            if (!result.Ready && result.SetupExecutable == null && result.Status != "unsupported")
                _status.Text += " Open GoPrevis Windows Setup to add or repair the environment.";
            _versions.Visible = result.Ready;
            _versions.Text = result.Ready ? $"Python {result.Python}   ·   NumPy {result.Numpy}   ·   Pillow {result.Pillow}" : "";
            _path.Text = result.Executable ?? "";
            _path.PlaceholderText = "Available after a successful check";
            _path.TooltipText = result.Executable ?? result.ExpectedExecutable;
            _copy.Disabled = !result.Ready;
            _install.Text = result.Status == "missing" ? "Install environment…" : "Repair environment…";
            _install.Visible = result.SetupExecutable != null;
            _install.Disabled = false;
            _check.Disabled = false;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally { _working = false; }
    }

    async Task RunSetupAsync()
    {
        if (_working || _result?.SetupExecutable is not {} setup) return;
        var start = new ProcessStartInfo(setup) { WorkingDirectory = _result.ApplicationDirectory, UseShellExecute = false };
        start.ArgumentList.Add("/DIR=" + _result.ApplicationDirectory);
        ShowBusy("Python environment setup is open. GoPrevis will check the result when it closes.");
        string? failure = null;
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Setup did not start.");
            await process.WaitForExitAsync(_lifetime.Token);
            // Inno Setup reports 2 or 5 on cancellation. Always check what remains installed.
            if (process.ExitCode is not (0 or 2 or 5)) failure = $"Setup exited with code {process.ExitCode}.";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        { failure = "Could not run Python environment setup. " + ex.Message; }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
        finally { _working = false; }
        if (_lifetime.IsCancellationRequested) return;
        await CheckAsync();
        if (failure != null && !_lifetime.IsCancellationRequested) _status.Text = failure + " " + _status.Text;
    }
}
