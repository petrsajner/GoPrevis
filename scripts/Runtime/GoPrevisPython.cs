using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

internal sealed record PythonEnvironmentStatus(
    string Status, string Message, string ApplicationDirectory, string ExpectedExecutable,
    string? SetupExecutable, string? Python = null, string? Numpy = null, string? Pillow = null, string? Sdk = null)
{
    public bool Ready => Status == "ready";
    public string? Executable => Ready ? ExpectedExecutable : null;
}

internal static class GoPrevisPython
{
    internal static async Task<PythonEnvironmentStatus> CheckAsync(string applicationDirectory, CancellationToken cancel)
    {
        string app = Path.GetFullPath(applicationDirectory);
        string runtime = Path.Combine(app, "tools", "python");
        string environment = Path.Combine(runtime, "venv");
        string python = Path.Combine(environment, "Scripts", "python.exe");
        string check = Path.Combine(runtime, "check_runtime.py");
        string setupPath = Path.Combine(app, "tools", "runtime-setup", "GoPrevis-Python-Setup.exe");
        string? setup = OperatingSystem.IsWindows() && File.Exists(setupPath) ? setupPath : null;
        PythonEnvironmentStatus Result(string status, string message) => new(status, message, app, python, setup);

        cancel.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
            return Result("unsupported", "The bundled Python environment is available on Windows x64.");
        if (!Directory.Exists(runtime))
            return Result("missing", "The GoPrevis Python environment is not installed.");
        if (!File.Exists(python) || !File.Exists(check))
            return Result("needs_repair", "The private environment is incomplete. Repair it to restore the interpreter and packages.");

        var start = new ProcessStartInfo(python) {
            WorkingDirectory = runtime, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add(check);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        lifetime.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the interpreter.");
            try
            {
                // A stdio MCP host keeps an outstanding read on stdin. Give Python an
                // independent EOF stream, including its Windows venv launcher process.
                process.StandardInput.Close();
                Task<string> output = process.StandardOutput.ReadToEndAsync(lifetime.Token);
                Task<string> error = process.StandardError.ReadToEndAsync(lifetime.Token);
                await Task.WhenAll(output, error, process.WaitForExitAsync(lifetime.Token)).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(output.Result))
                    return Result("needs_repair", $"The Python package check ended without a result (exit code {process.ExitCode}).");
                using var doc = JsonDocument.Parse(output.Result);
                var report = doc.RootElement;
                if (report.ValueKind != JsonValueKind.Object)
                    return Result("needs_repair", "The Python package check returned an invalid result.");
                string? Value(string key) => report.TryGetProperty(key,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (process.ExitCode != 0 || !report.TryGetProperty("ready", out var ready) || ready.ValueKind != JsonValueKind.True)
                    return Result("needs_repair", Value("error") ?? "The Python package check failed.");
                string? py = Value("python"), numpy = Value("numpy"), pillow = Value("pillow"), sdk = Value("sdk");
                if (string.IsNullOrWhiteSpace(py) || string.IsNullOrWhiteSpace(numpy) || string.IsNullOrWhiteSpace(pillow) || string.IsNullOrWhiteSpace(sdk) ||
                    !SameLocation(Value("executable"), python) || !SameLocation(Value("prefix"), environment) ||
                    !SameLocation(Value("basePrefix"), Path.Combine(runtime, "base")))
                    return Result("needs_repair", "The interpreter did not confirm the expected private virtual environment and packages.");
                return new("ready", "The private Python environment is ready.", app, python, setup, py, numpy, pillow, sdk);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                throw;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        { return Result("needs_repair", "The Python package check timed out."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception or JsonException)
        { return Result("needs_repair", "Could not verify the GoPrevis environment. " + ex.Message); }
    }

    static bool SameLocation(string? actual, string expected) =>
        !string.IsNullOrEmpty(actual) && Path.IsPathFullyQualified(actual) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(actual)), expected, StringComparison.OrdinalIgnoreCase);
}
