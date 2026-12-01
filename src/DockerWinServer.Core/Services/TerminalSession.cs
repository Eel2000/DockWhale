using System.Reactive.Subjects;
using System.Text;
using Docker.DotNet;

namespace DockerWinServer.Core.Services;

/// <summary>
/// A shell kept open inside a container. Text typed by the user goes to the shell's input; everything it prints
/// (output and errors) comes out as plain-text chunks. There is no screen emulation, so full-screen programs do not work.
/// </summary>
public sealed class TerminalSession : IDisposable
{
    private readonly MultiplexedStream _stream;
    private readonly CancellationTokenSource _cts = new();
    private readonly Subject<string> _output = new();
    private readonly Task _reader;

    public TerminalSession(MultiplexedStream stream)
    {
        _stream = stream;
        _reader = Task.Run(ReadLoopAsync);
    }

    /// <summary>Plain-text chunks as the shell prints them. Completes when the shell exits.</summary>
    public IObservable<string> Output => _output;

    public bool IsOpen { get; private set; } = true;

    /// <summary>Sends one line to the shell, as if typed and Enter pressed.</summary>
    public async Task SendLineAsync(string line, CancellationToken ct = default)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\r\n");
        await _stream.WriteAsync(bytes, 0, bytes.Length, ct);
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var read = await _stream.ReadOutputAsync(buffer, 0, buffer.Length, _cts.Token);
                if (read.EOF) break;
                var count = decoder.GetChars(buffer, 0, read.Count, chars, 0);
                if (count > 0)
                {
                    var text = AnsiText.Strip(new string(chars, 0, count));
                    if (text.Length > 0) _output.OnNext(text);
                }
            }
        }
        catch (OperationCanceledException) { /* closed by the user */ }
        catch (Exception ex) when (!_cts.IsCancellationRequested)
        {
            _output.OnError(ex);
            return;
        }
        finally
        {
            IsOpen = false;
        }
        _output.OnCompleted();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _stream.Dispose();
        _output.Dispose();
    }
}
