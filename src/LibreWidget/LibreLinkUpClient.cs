using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LibreWidget;

public enum LibreLinkUpError
{
    /// <summary>Wrong e-mail or password.</summary>
    InvalidCredentials,
    /// <summary>The account must accept terms or verify its e-mail in the LibreLinkUp app first.</summary>
    ActionRequired,
    RateLimited,
    /// <summary>Not signed in, or the session expired; sign in again.</summary>
    Unauthorized,
    UnexpectedResponse,
}

public sealed class LibreLinkUpException(LibreLinkUpError error, string message) : Exception(message)
{
    public LibreLinkUpError Error { get; } = error;
}

/// <summary>
/// Client for the unofficial LibreLinkUp API, ported from pylibrelinkup (MIT).
/// Network failures surface as <see cref="HttpRequestException"/> or <see cref="TaskCanceledException"/>.
/// </summary>
public sealed class LibreLinkUpClient
{
    // Abbott rejects clients it considers too old; raise this when sign-in starts failing for everyone.
    public const string ClientVersion = "4.16.0";

    private const string DefaultBaseUrl = "https://api-eu.libreview.io";
    private const string TimestampFormat = "M/d/yyyy h:mm:ss tt";
    private const double MgDlPerMmol = 18.0;
    private const int UnitsMmol = 0;

    private readonly HttpClient _http;
    private const int StatusWrongCredentials = 2;
    private const int StatusVersionTooOld = 920;

    private string _baseUrl = DefaultBaseUrl;
    private string _version = ClientVersion;
    private string? _token;
    private string? _accountIdHash;

    public LibreLinkUpClient(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    public bool IsLoggedIn => _token is not null;

    public async Task LoginAsync(string email, string password, CancellationToken ct = default)
    {
        _token = null;
        _accountIdHash = null;

        // The first answers may only name the regional server of the account, or a newer client version to claim.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            using JsonDocument doc = await SendAsync(HttpMethod.Post, "/llu/auth/login", new { email, password }, ct);
            JsonElement? data = Child(doc.RootElement, "data");
            int? status = (int?)Number(Child(doc.RootElement, "status"));

            if (status == StatusVersionTooOld && Text(Child(data, "minimumVersion")) is { Length: > 0 } minimum && minimum != _version)
            {
                _version = minimum;
                continue;
            }

            if (Child(data, "redirect") is { ValueKind: JsonValueKind.True } && Text(Child(data, "region")) is { Length: > 0 } region)
            {
                _baseUrl = $"https://api-{region.ToLowerInvariant()}.libreview.io";
                continue;
            }

            if (Text(Child(Child(data, "step"), "type")) is { } step)
            {
                throw new LibreLinkUpException(LibreLinkUpError.ActionRequired,
                    $"The account needs attention in the LibreLinkUp app first ({step}).");
            }

            string? token = Text(Child(Child(data, "authTicket"), "token"));
            string? userId = Text(Child(Child(data, "user"), "id"));
            if (status == StatusWrongCredentials)
            {
                throw new LibreLinkUpException(LibreLinkUpError.InvalidCredentials, "Wrong e-mail or password.");
            }
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(userId))
            {
                string detail = Text(Child(Child(doc.RootElement, "error"), "message")) ?? $"status {status}";
                throw new LibreLinkUpException(LibreLinkUpError.UnexpectedResponse, "LibreLinkUp refused the sign-in: " + detail);
            }

            _token = token;
            _accountIdHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(userId)));
            return;
        }

        throw new LibreLinkUpException(LibreLinkUpError.UnexpectedResponse, "LibreLinkUp kept redirecting to another region.");
    }

    public async Task<IReadOnlyList<Connection>> GetConnectionsAsync(CancellationToken ct = default)
    {
        using JsonDocument doc = await SendAuthorizedAsync("/llu/connections", ct);
        var connections = new List<Connection>();
        if (Child(doc.RootElement, "data") is { ValueKind: JsonValueKind.Array } data)
        {
            foreach (JsonElement item in data.EnumerateArray())
            {
                if (Text(Child(item, "patientId")) is { Length: > 0 } id)
                {
                    string name = $"{Text(Child(item, "firstName"))} {Text(Child(item, "lastName"))}".Trim();
                    connections.Add(new Connection(id, name));
                }
            }
        }
        return connections;
    }

    /// <summary>The live reading and roughly the last 12 hours of graph points, oldest first.</summary>
    public async Task<GlucoseSnapshot> GetSnapshotAsync(string patientId, CancellationToken ct = default)
    {
        using JsonDocument doc = await SendAuthorizedAsync($"/llu/connections/{Uri.EscapeDataString(patientId)}/graph", ct);
        JsonElement? data = Child(doc.RootElement, "data");
        JsonElement? connection = Child(data, "connection");

        GlucoseReading? current = Child(connection, "glucoseMeasurement") is { } measurement ? ParseReading(measurement) : null;

        var history = new List<GlucoseReading>();
        if (Child(data, "graphData") is { ValueKind: JsonValueKind.Array } graph)
        {
            foreach (JsonElement point in graph.EnumerateArray())
            {
                if (ParseReading(point) is { } reading)
                {
                    history.Add(reading);
                }
            }
        }
        history.Sort((a, b) => a.Time.CompareTo(b.Time));

        DateTimeOffset? activatedAt =
            Child(Child(connection, "sensor"), "a") is { ValueKind: JsonValueKind.Number } a && a.TryGetInt64(out long seconds) && seconds > 0
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;

        return new GlucoseSnapshot(current, history, activatedAt);
    }

    internal static GlucoseReading? ParseReading(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !DateTime.TryParseExact(Text(Child(element, "FactoryTimestamp")), TimestampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime utc))
        {
            return null;
        }

        // "Value" is in the unit the account uses; fall back to the mg/dL field for mg/dL accounts.
        double? mmol = Number(Child(element, "GlucoseUnits")) == UnitsMmol
            ? Number(Child(element, "Value"))
            : Number(Child(element, "ValueInMgPerDl")) is { } mgDl ? Math.Round(mgDl / MgDlPerMmol, 1) : null;
        if (mmol is null or <= 0)
        {
            return null;
        }

        int arrow = (int)(Number(Child(element, "TrendArrow")) ?? 0);
        Trend trend = Enum.IsDefined(typeof(Trend), arrow) ? (Trend)arrow : Trend.Unknown;
        return new GlucoseReading(new DateTimeOffset(utc, TimeSpan.Zero), mmol.Value, trend);
    }

    private async Task<JsonDocument> SendAuthorizedAsync(string path, CancellationToken ct)
    {
        if (_token is null)
        {
            throw new LibreLinkUpException(LibreLinkUpError.Unauthorized, "Not signed in.");
        }
        JsonDocument doc = await SendAsync(HttpMethod.Get, path, body: null, ct);
        if ((int?)Number(Child(doc.RootElement, "status")) is not 0)
        {
            string detail = Text(Child(Child(doc.RootElement, "error"), "message")) ?? doc.RootElement.GetRawText();
            doc.Dispose();
            throw new LibreLinkUpException(LibreLinkUpError.UnexpectedResponse, "LibreLinkUp refused the request: " + detail);
        }
        return doc;
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, _baseUrl + path);
        request.Headers.TryAddWithoutValidation("product", "llu.android");
        request.Headers.TryAddWithoutValidation("version", _version);
        request.Headers.TryAddWithoutValidation("cache-control", "no-cache");
        request.Headers.TryAddWithoutValidation("accept", "application/json");
        // The servers sit behind a filter that turns away requests without a User-Agent.
        request.Headers.TryAddWithoutValidation("user-agent", "Mozilla/5.0");
        if (_token is not null)
        {
            request.Headers.TryAddWithoutValidation("authorization", "Bearer " + _token);
        }
        if (_accountIdHash is not null)
        {
            request.Headers.TryAddWithoutValidation("account-id", _accountIdHash);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using HttpResponseMessage response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new LibreLinkUpException(LibreLinkUpError.RateLimited, "Too many requests; try again later.");
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            _token = null;
            throw new LibreLinkUpException(LibreLinkUpError.Unauthorized, "The session expired; sign in again.");
        }

        string text = await response.Content.ReadAsStringAsync(ct);
        JsonDocument? doc = null;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException e) when (response.IsSuccessStatusCode)
        {
            throw new LibreLinkUpException(LibreLinkUpError.UnexpectedResponse, "LibreLinkUp sent an unreadable answer: " + e.Message);
        }
        catch (JsonException)
        {
            // Not an answer of the API itself; reported as a failed request below.
        }

        // The API also explains some refusals (such as a client version that is too old) in an error response.
        if (!response.IsSuccessStatusCode && Child(doc?.RootElement, "status") is null)
        {
            doc?.Dispose();
            throw new HttpRequestException($"LibreLinkUp answered with HTTP {(int)response.StatusCode}.", null, response.StatusCode);
        }
        return doc!;
    }

    private static JsonElement? Child(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out JsonElement value) ? value : null;

    private static string? Text(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } e ? e.GetString() : null;

    private static double? Number(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Number } e ? e.GetDouble() : null;
}
