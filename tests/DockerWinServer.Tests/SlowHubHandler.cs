using System.Net;

namespace DockerWinServer.Tests;

/// <summary>A Docker Hub that answers only when the test lets it, so a test can check the app stays responsive meanwhile.</summary>
public sealed class SlowHubHandler(string body) : HttpMessageHandler
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Requests;

    public void Release() => _release.TrySetResult();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Requests);
        await _release.Task.WaitAsync(cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }
}
