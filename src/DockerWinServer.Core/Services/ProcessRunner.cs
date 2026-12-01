using System.Reactive.Linq;
using System.Text;
using ProcessX;

namespace DockerWinServer.Core.Services;

/// <summary>
/// Thin adapter over Cysharp's ProcessX. Arguments are always passed as a list and quoted by the library,
/// so file paths with spaces are safe. Commands are run quiet (ProcessX would otherwise echo to the console).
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

        var command = Build(fileName, arguments, workingDirectory, environment)
            .NoThrow()
            .WithCancellation(cts.Token);

        var result = await command;
        return (result.ExitCode, result.StdOut, result.StdErr);
    }

    /// <summary>Runs a PowerShell script via -EncodedCommand so no quoting or escaping is needed.</summary>
    public static Task<(int ExitCode, string Output, string Error)> PowerShellAsync(string script, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return RunAsync("powershell.exe",
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded], ct);
    }

    /// <summary>
    /// Cold observable of output lines. Completes on exit code 0, errors on non-zero, and the process is
    /// stopped if the subscription is disposed early.
    /// </summary>
    public static IObservable<string> Stream(
        string fileName, IEnumerable<string> arguments, string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var args = arguments.ToList();
        return Observable.Create<string>(async (observer, ct) =>
        {
            var tail = new Queue<string>();
            try
            {
                // ProcessX's line stream carries stdout only, and tools like 'docker compose' report progress on
                // stderr. Running through the shell with 2>&1 merges both into the stream.
                var command = BuildMerged(fileName, args, workingDirectory, environment).WithCancellation(ct);
                await foreach (var line in command)
                {
                    observer.OnNext(line);
                    tail.Enqueue(line);
                    if (tail.Count > 3) tail.Dequeue();
                }
                observer.OnCompleted();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Unsubscribed; nothing to report.
            }
            catch (ProcessErrorException ex)
            {
                // stderr is merged into the stream, so the useful detail is the last lines we already emitted.
                observer.OnError(new ProcessFailedException(ex.ExitCode, string.Join(" ", tail)));
            }
            catch (Exception ex)
            {
                observer.OnError(ex);
            }
        });
    }

    private static Command BuildMerged(
        string fileName, IEnumerable<string> arguments, string? workingDirectory,
        IReadOnlyDictionary<string, string>? environment)
    {
        var args = (IEnumerable<string>)arguments.ToList();
        return Configure(Zx.sh($"{fileName} {args} 2>&1").Quiet(true), workingDirectory, environment);
    }

    private static Command Build(
        string fileName, IEnumerable<string> arguments, string? workingDirectory,
        IReadOnlyDictionary<string, string>? environment)
    {
        // The explicit IEnumerable<string> cast makes the handler expand this into separate, individually quoted arguments.
        var args = (IEnumerable<string>)arguments.ToList();
        return Configure(Zx.run($"{fileName} {args}").Quiet(true), workingDirectory, environment);
    }

    private static Command Configure(Command command, string? workingDirectory, IReadOnlyDictionary<string, string>? environment)
    {
        if (!string.IsNullOrEmpty(workingDirectory)) command = command.Cwd(workingDirectory);
        if (environment is not null)
            foreach (var (key, value) in environment) command = command.SetEnv(key, value);
        return command;
    }
}
