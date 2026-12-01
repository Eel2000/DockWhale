using System.Net;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.Core.Services;

/// <summary>
/// Reads Docker Hub's public web API (no sign-in needed): search for images and list a repository's tags with the
/// platforms they contain. Pulling itself still goes through the engine.
/// </summary>
public sealed class DockerHubClient : IDisposable
{
    private const string Api = "https://hub.docker.com/v2";

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public DockerHubClient(HttpMessageHandler? handler = null)
    {
        _ownsHttp = true;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DockWhale");
    }

    public const int PageSize = 25;

    public async Task<HubPage<HubRepository>> SearchAsync(string query, int page = 1, CancellationToken ct = default)
    {
        var url = $"{Api}/search/repositories/?query={Uri.EscapeDataString(query.Trim())}&page_size={PageSize}&page={page}";
        return HubResponseParser.ParseSearch(await GetAsync(url, ct));
    }

    public async Task<HubPage<HubTag>> GetTagsAsync(HubRepository repository, int page = 1, CancellationToken ct = default)
    {
        var url = $"{Api}/repositories/{repository.ApiPath}/tags?page_size=50&ordering=last_updated&page={page}";
        return HubResponseParser.ParseTags(await GetAsync(url, ct));
    }

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException(Strings.Hub_Err_Limit);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException(Strings.Hub_Err_Status.Fmt((int)response.StatusCode));
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException(Strings.Hub_Err_Offline);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException(Strings.Hub_Err_Offline);   // timeout
        }
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
