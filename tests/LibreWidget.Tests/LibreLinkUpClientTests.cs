using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace LibreWidget.Tests;

public class LibreLinkUpClientTests
{
    private const string LoginOk = """{"status":0,"data":{"user":{"id":"user-1"},"authTicket":{"token":"tok-1"}}}""";

    private const string Graph = """
        {"status":0,"data":{
          "connection":{
            "patientId":"p-1",
            "sensor":{"sn":"ABC","a":1765000000,"pt":4},
            "glucoseMeasurement":{"FactoryTimestamp":"12/10/2026 1:46:00 PM","Timestamp":"12/10/2026 2:46:00 PM",
              "ValueInMgPerDl":122,"TrendArrow":3,"GlucoseUnits":0,"Value":6.8,"isHigh":false,"isLow":false}},
          "graphData":[
            {"FactoryTimestamp":"12/10/2026 1:30:00 PM","ValueInMgPerDl":119,"GlucoseUnits":0,"Value":6.6},
            {"FactoryTimestamp":"12/10/2026 1:15:00 PM","ValueInMgPerDl":115,"GlucoseUnits":0,"Value":6.4},
            {"FactoryTimestamp":"not a date","Value":5.0,"GlucoseUnits":0}
          ]}}
        """;

    /// <summary>Answers requests from a queue and remembers what was asked.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _answers = new();
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        public FakeHandler Answer(string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            _answers.Enqueue((status, body));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(ct));
            (HttpStatusCode status, string body) = _answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static LibreLinkUpClient Client(FakeHandler handler) => new(new HttpClient(handler));

    private static async Task<LibreLinkUpClient> LoggedIn(FakeHandler handler)
    {
        LibreLinkUpClient client = Client(handler);
        await client.LoginAsync("me@example.com", "secret");
        return client;
    }

    private static string Header(HttpRequestMessage request, string name) => string.Join(",", request.Headers.GetValues(name));

    [Fact]
    public async Task Login_posts_the_credentials_with_the_client_headers()
    {
        var handler = new FakeHandler().Answer(LoginOk);

        LibreLinkUpClient client = await LoggedIn(handler);

        Assert.True(client.IsLoggedIn);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api-eu.libreview.io/llu/auth/login", request.RequestUri!.ToString());
        Assert.Equal("llu.android", Header(request, "product"));
        Assert.Equal(LibreLinkUpClient.ClientVersion, Header(request, "version"));
        Assert.Contains("\"email\":\"me@example.com\"", handler.Bodies[0]);
        Assert.Contains("\"password\":\"secret\"", handler.Bodies[0]);
    }

    [Fact]
    public async Task Every_request_names_a_user_agent_because_the_servers_block_requests_without_one()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer("""{"status":0,"data":[]}""");

        LibreLinkUpClient client = await LoggedIn(handler);
        await client.GetConnectionsAsync();

        Assert.All(handler.Requests, request => Assert.NotEmpty(Header(request, "user-agent")));
    }

    [Fact]
    public async Task Login_retries_with_the_newer_client_version_the_server_asks_for()
    {
        var handler = new FakeHandler()
            .Answer("""{"status":920,"data":{"minimumVersion":"4.20.0"}}""", HttpStatusCode.Forbidden)
            .Answer(LoginOk)
            .Answer("""{"status":0,"data":[]}""");

        LibreLinkUpClient client = await LoggedIn(handler);
        await client.GetConnectionsAsync();

        Assert.Equal("4.20.0", Header(handler.Requests[1], "version"));
        Assert.Equal("4.20.0", Header(handler.Requests[2], "version"));
    }

    [Fact]
    public async Task A_refused_login_that_is_not_about_the_password_keeps_the_reason_of_the_server()
    {
        var handler = new FakeHandler().Answer("""{"status":429,"error":{"message":"locked out"}}""");

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => Client(handler).LoginAsync("me@example.com", "secret"));

        Assert.Equal(LibreLinkUpError.UnexpectedResponse, e.Error);
        Assert.Contains("locked out", e.Message);
    }

    [Fact]
    public async Task A_data_request_the_server_refuses_is_not_read_as_empty_data()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer("""{"status":911,"error":{"message":"maintenance"}}""");
        LibreLinkUpClient client = await LoggedIn(handler);

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => client.GetSnapshotAsync("p-1"));

        Assert.Equal(LibreLinkUpError.UnexpectedResponse, e.Error);
        Assert.Contains("maintenance", e.Message);
    }

    [Fact]
    public async Task Login_follows_a_redirect_to_another_region()
    {
        var handler = new FakeHandler()
            .Answer("""{"status":0,"data":{"redirect":true,"region":"DE"}}""")
            .Answer(LoginOk)
            .Answer("""{"status":0,"data":[]}""");

        LibreLinkUpClient client = await LoggedIn(handler);
        await client.GetConnectionsAsync();

        Assert.Equal("https://api-de.libreview.io/llu/auth/login", handler.Requests[1].RequestUri!.ToString());
        Assert.Equal("https://api-de.libreview.io/llu/connections", handler.Requests[2].RequestUri!.ToString());
    }

    [Fact]
    public async Task Login_with_wrong_credentials_is_reported_as_such()
    {
        var handler = new FakeHandler().Answer("""{"status":2,"error":{"message":"notAuthenticated"}}""");
        LibreLinkUpClient client = Client(handler);

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => client.LoginAsync("me@example.com", "wrong"));

        Assert.Equal(LibreLinkUpError.InvalidCredentials, e.Error);
        Assert.False(client.IsLoggedIn);
    }

    [Theory]
    [InlineData("tou")]
    [InlineData("pp")]
    [InlineData("verifyEmail")]
    public async Task Login_that_needs_a_step_in_the_app_asks_for_it(string step)
    {
        var handler = new FakeHandler().Answer("""{"status":4,"data":{"step":{"type":"STEP"}}}""".Replace("STEP", step));

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => Client(handler).LoginAsync("me@example.com", "secret"));

        Assert.Equal(LibreLinkUpError.ActionRequired, e.Error);
        Assert.Contains(step, e.Message);
    }

    [Fact]
    public async Task Requests_after_login_carry_the_token_and_the_hashed_account_id()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer("""{"status":0,"data":[]}""");

        LibreLinkUpClient client = await LoggedIn(handler);
        await client.GetConnectionsAsync();

        HttpRequestMessage request = handler.Requests[1];
        Assert.Equal("Bearer tok-1", Header(request, "authorization"));
        string expectedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("user-1")));
        Assert.Equal(expectedHash, Header(request, "account-id"));
    }

    [Fact]
    public async Task Connections_list_the_people_who_share_their_sensor()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer(
            """{"status":0,"data":[{"patientId":"p-1","firstName":"Jana","lastName":"Nováková"},{"firstName":"No","lastName":"Id"}]}""");

        LibreLinkUpClient client = await LoggedIn(handler);

        Connection connection = Assert.Single(await client.GetConnectionsAsync());
        Assert.Equal(new Connection("p-1", "Jana Nováková"), connection);
    }

    [Fact]
    public async Task Snapshot_reads_the_current_value_the_graph_and_the_sensor_start()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer(Graph);
        LibreLinkUpClient client = await LoggedIn(handler);

        GlucoseSnapshot snapshot = await client.GetSnapshotAsync("p-1");

        Assert.Equal("https://api-eu.libreview.io/llu/connections/p-1/graph", handler.Requests[1].RequestUri!.ToString());
        Assert.Equal(
            new GlucoseReading(new DateTimeOffset(2026, 12, 10, 13, 46, 0, TimeSpan.Zero), 6.8, Trend.Stable),
            snapshot.Current);
        // Oldest first, and the point with an unreadable time is dropped.
        Assert.Equal([6.4, 6.6], snapshot.History.Select(r => r.Mmol));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765000000), snapshot.SensorActivatedAt);
    }

    [Fact]
    public async Task Snapshot_converts_values_of_an_account_that_uses_mg_per_dl()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer(
            """
            {"status":0,"data":{"connection":{"glucoseMeasurement":
              {"FactoryTimestamp":"12/10/2026 1:46:00 PM","ValueInMgPerDl":180,"TrendArrow":5,"GlucoseUnits":1,"Value":180}},
              "graphData":[]}}
            """);
        LibreLinkUpClient client = await LoggedIn(handler);

        GlucoseSnapshot snapshot = await client.GetSnapshotAsync("p-1");

        Assert.Equal(10.0, snapshot.Current!.Mmol);
        Assert.Equal(Trend.RisingFast, snapshot.Current.Trend);
        Assert.Null(snapshot.SensorActivatedAt);
    }

    [Fact]
    public async Task Snapshot_without_a_measurement_has_no_current_reading()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer("""{"status":0,"data":{"connection":{},"graphData":[]}}""");
        LibreLinkUpClient client = await LoggedIn(handler);

        GlucoseSnapshot snapshot = await client.GetSnapshotAsync("p-1");

        Assert.Null(snapshot.Current);
        Assert.Empty(snapshot.History);
    }

    [Fact]
    public async Task Reading_data_before_login_is_refused_without_a_request()
    {
        var handler = new FakeHandler();

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => Client(handler).GetConnectionsAsync());

        Assert.Equal(LibreLinkUpError.Unauthorized, e.Error);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task An_expired_session_signs_the_client_out()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer("{}", HttpStatusCode.Unauthorized);
        LibreLinkUpClient client = await LoggedIn(handler);

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => client.GetSnapshotAsync("p-1"));

        Assert.Equal(LibreLinkUpError.Unauthorized, e.Error);
        Assert.False(client.IsLoggedIn);
    }

    [Fact]
    public async Task Too_many_requests_are_reported_as_rate_limiting()
    {
        var handler = new FakeHandler().Answer("{}", HttpStatusCode.TooManyRequests);

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => Client(handler).LoginAsync("me@example.com", "secret"));

        Assert.Equal(LibreLinkUpError.RateLimited, e.Error);
    }

    [Fact]
    public async Task A_server_error_surfaces_as_a_connection_failure()
    {
        var handler = new FakeHandler().Answer(LoginOk).Answer("oops", HttpStatusCode.BadGateway);
        LibreLinkUpClient client = await LoggedIn(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetSnapshotAsync("p-1"));
    }

    [Fact]
    public async Task An_unreadable_answer_is_reported_as_unexpected()
    {
        var handler = new FakeHandler().Answer("<html>maintenance</html>");

        var e = await Assert.ThrowsAsync<LibreLinkUpException>(() => Client(handler).LoginAsync("me@example.com", "secret"));

        Assert.Equal(LibreLinkUpError.UnexpectedResponse, e.Error);
    }
}
