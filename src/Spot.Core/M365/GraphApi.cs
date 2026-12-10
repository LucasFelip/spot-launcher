using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Spot.Core.M365;

/// <summary>
/// Cliente REST do Microsoft Search. Nao usa /me/drive/recent nem /me/drive/sharedWithMe (descontinuados, sem dados apos nov/2026):
/// recentes = Search API ordenada por modificacao.
/// </summary>
public sealed class GraphApi : IGraphApi
{
    public const string Endpoint = "https://graph.microsoft.com/v1.0/search/query";
    private readonly HttpClient _http;

    public GraphApi(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(8);
    }

    public async Task<IReadOnlyList<DriveFile>> SearchFilesAsync(string token, string query, int size, bool newestFirst, CancellationToken ct)
    {
        var request = new Dictionary<string, object?>
        {
            ["entityTypes"] = new[] { "driveItem" },
            ["query"] = new { queryString = query },
            ["from"] = 0,
            ["size"] = size,
        };
        if (newestFirst) request["sortProperties"] = new[] { new { name = "lastModifiedDateTime", isDescending = true } };

        using var msg = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { requests = new[] { request } }), Encoding.UTF8, "application/json"),
        };
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await _http.SendAsync(msg, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"Graph respondeu {(int)resp.StatusCode}");
        return Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public static IReadOnlyList<DriveFile> Parse(string json)
    {
        var list = new List<DriveFile>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("value", out var value)) return list;
        foreach (var resp in value.EnumerateArray())
        {
            if (!resp.TryGetProperty("hitsContainers", out var containers)) continue;
            foreach (var c in containers.EnumerateArray())
            {
                if (!c.TryGetProperty("hits", out var hits)) continue;
                foreach (var h in hits.EnumerateArray())
                {
                    if (!h.TryGetProperty("resource", out var r)) continue;
                    var name = Str(r, "name"); var url = Str(r, "webUrl");
                    if (name is null || url is null) continue;
                    DateTime? at = DateTime.TryParse(Str(r, "lastModifiedDateTime"), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
                    string? by = null;
                    if (r.TryGetProperty("lastModifiedBy", out var lm) && lm.TryGetProperty("user", out var u)) by = Str(u, "displayName");
                    list.Add(new DriveFile(Str(r, "id") ?? url, name, url, at, by));
                }
            }
        }
        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
