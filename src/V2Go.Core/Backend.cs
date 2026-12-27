using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace V2Go.Core;

/// <summary>The database on Supabase behind the short codes and the number of users. See database/setup.sql, which has every function called here.</summary>
static class Backend
{
    // Made to be public: it only opens the functions that setup.sql allows.
    const string Key = "sb_publishable_dYnHv06Dw7NDS9Ok2K9RDg_elz_YjiT";

    public static HttpClient Client(int? httpProxyPort)
    {
        var handler = new SocketsHttpHandler();
        if (httpProxyPort is { } port) handler.Proxy = new WebProxy("127.0.0.1", port);
        return new(handler.WithExtraRoots()) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 64 * 1024 };
    }

    /// <summary>What the function answers.</summary>
    /// <exception cref="HttpRequestException">The database can't be reached, or answers with something else.</exception>
    public static async Task<JsonElement> CallAsync(HttpClient http, string address, string function, JsonObject values, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{address.TrimEnd('/')}/rest/v1/rpc/{function}")
            {
                Headers = { { "apikey", Key } },
                Content = new StringContent(values.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            using var reply = await http.SendAsync(request, ct);
            reply.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct));
            return json.RootElement.Clone();
        }
        catch (TaskCanceledException e) when (e.InnerException is TimeoutException) { throw new HttpRequestException(e.Message, e); }
        catch (JsonException e) { throw new HttpRequestException(e.Message, e); }
    }

    /// <summary>The answer of a function that says only how it went, or the state in a longer one.</summary>
    public static string? State(JsonElement answer) => answer.ValueKind switch
    {
        JsonValueKind.String => answer.GetString(),
        JsonValueKind.Object when answer.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String => s.GetString(),
        _ => null,
    };
}
