using System.Collections.Concurrent;

namespace DockerWinServer.Tests;

/// <summary>
/// Stands in for the UI thread: work posted to it only runs when the test calls <see cref="Pump"/>,
/// so a test can prove that results are handed over to the UI thread rather than applied from the background.
/// </summary>
public sealed class RecordingSyncContext : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();

    public int Pending => _queue.Count;

    public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    /// <summary>Runs everything posted so far, on the calling thread.</summary>
    public void Pump()
    {
        while (_queue.TryDequeue(out var item)) item.Callback(item.State);
    }
}
