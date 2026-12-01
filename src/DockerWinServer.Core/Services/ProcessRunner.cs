using System.Diagnostics;
using System.Reactive.Linq;
using System.Text;

namespace DockerWinServer.Core.Services;

/// <summary>
/// Runs the commands DockWhale needs (docker compose, PowerShell, dockerd...). Every command is silent: no console window
/// is shown (see <see cref="SilentProcess"/>), arguments are passed as a list so paths with spaces are safe, and output is
/// read without ever blocking the caller.
/// </summary>
internal static class ProcessRunner
{
    /// <summary>Runs a command to completion. Non-zero exit codes are returned, not thrown.</summary>
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string fileName, IEnumerable<string> arguments, CancellationToken ct, TimeSpan? timeout = null,
        string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } t) cts.CancelAfter(t);

        using var process = new Process { StartInfo = SilentProcess.CreateStartInfo(fileName, arguments, workingDirectory, environment) };
        process.Start();
        process.StandardInput.Close();

        // Both streams are read at the same time, or a full pipe would stop the command.
        var stdout = process.StandardOutput.ReadToEndAsync(cts.Token);
        var stderr = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await process.WaitForExitAsync(cts.Token);
            return (process.ExitCode, await stdout, await stderr);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }
    }

    /// <summary>Runs a PowerShell script via -EncodedCommand so no quoting or escaping is needed. No window is shown.</summary>
    public static Task<(int ExitCode, string Output, string Error)> PowerShellAsync(string script, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return RunAsync("powershell.exe",
            ["-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded], ct);
    }

    /// <summary>
    /// Cold observable of output lines (stdout and stderr merged, because tools like 'docker compose' report progress on
    /// stderr). Completes on exit code 0, errors on non-zero, and the process tree is stopped if the subscription is disposed early.
    /// </summary>
    public static IObservable<string> Stream(
        string fileName, IEnumerable<string> arguments, string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var args = arguments.ToList();
        return Observable.Create<string>(async (observer, ct) =>
        {
            var tail = new Queue<string>();
            var gate = new object();
            using var process = new Process { StartInfo = SilentProcess.CreateStartInfo(fileName, args, workingDirectory, environment) };

            void OnLine(object? _, DataReceivedEventArgs e)
            {
                if (e.Data is null) return;
                lock (gate)   // two streams write at once; the observer must see one line at a time
                {
                    observer.OnNext(e.Data);
                    tail.Enqueue(e.Data);
                    if (tail.Count > 3) tail.Dequeue();
                }
            }

            try
            {
                process.OutputDataReceived += OnLine;
                process.ErrorDataReceived += OnLine;
                process.Start();
                process.StandardInput.Close();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                await process.WaitForExitAsync(ct);
                process.WaitForExit();   // lets the last lines of both streams arrive before completing

                if (process.ExitCode == 0)
                {
                    observer.OnCompleted();
                }
                else
                {
                    string detail;
                    lock (gate) detail = string.Join(" ", tail);
                    observer.OnError(new ProcessFailedException(process.ExitCode, detail));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Kill(process);   // unsubscribed; nothing to report
            }
            catch (Exception ex)
            {
                Kill(process);
                observer.OnError(ex);
            }
        });
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { /* already gone */ }
        catch (System.ComponentModel.Win32Exception) { /* cannot be stopped from here */ }
    }
}
