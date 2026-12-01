using System.Net;

namespace DockerWinServer.Tests;

/// <summary>Answers Docker Hub requests from a table of URL fragments, so tests never touch the network.</summary>
public sealed class FakeHubHandler(Dictionary<string, (HttpStatusCode Status, string Body)> answers) : HttpMessageHandler
{
    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.OriginalString;
        Requests.Add(url);
        foreach (var (fragment, answer) in answers)
            if (url.Contains(fragment, StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body) });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
    }
}
