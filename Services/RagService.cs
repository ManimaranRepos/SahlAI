using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SahlAI.Api.Services;

public interface IRagService
{
    /// <summary>
    /// Returns relevant business knowledge for the user's query (catalog, prices, policies),
    /// or an empty string when RAG is disabled / nothing is found.
    /// </summary>
    Task<string> GetContextAsync(string query, CancellationToken ct = default);
}

/// <summary>
/// Retrieves grounding context from Azure AI Search.
///   POST {Endpoint}/indexes/{IndexName}/docs/search?api-version={ApiVersion}
///   Header: api-key: {ApiKey}
///   Body:   { "search": "...", "top": N }
/// The client's catalog/policies must be indexed beforehand (see README → RAG).
/// </summary>
public class AzureSearchRagService : IRagService
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly RagOptions _opt;
    private readonly ILogger<AzureSearchRagService> _log;

    public AzureSearchRagService(IHttpClientFactory httpFactory, IOptions<RagOptions> opt, ILogger<AzureSearchRagService> log)
    {
        _httpFactory = httpFactory;
        _opt = opt.Value;
        _log = log;
    }

    public async Task<string> GetContextAsync(string query, CancellationToken ct = default)
    {
        if (!_opt.Enabled || string.IsNullOrWhiteSpace(_opt.Endpoint) || string.IsNullOrWhiteSpace(_opt.ApiKey))
            return string.Empty;

        var url = $"{_opt.Endpoint.TrimEnd('/')}/indexes/{_opt.IndexName}/docs/search?api-version={_opt.ApiVersion}";
        var payload = new { search = query, top = _opt.TopK, queryType = "simple" };

        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("api-key", _opt.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var client = _httpFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(15);

        try
        {
            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                _log.LogWarning("Azure AI Search error {Status}: {Body}", resp.StatusCode, body);
                return string.Empty;
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("value", out var values)) return string.Empty;

            var sb = new StringBuilder();
            foreach (var hit in values.EnumerateArray())
            {
                if (hit.TryGetProperty(_opt.ContentField, out var content) && content.ValueKind == JsonValueKind.String)
                    sb.AppendLine("- " + content.GetString());
            }
            return sb.ToString().Trim();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "RAG retrieval failed; continuing without context");
            return string.Empty;
        }
    }
}

/// <summary>No-op RAG used when the feature is disabled, so the rest of the app is unaffected.</summary>
public class NullRagService : IRagService
{
    public Task<string> GetContextAsync(string query, CancellationToken ct = default) => Task.FromResult(string.Empty);
}
