using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sock.Infrastructure.Data;
using Sock.Infrastructure.Outbox;
using Testcontainers.PostgreSql;

namespace Sock.Api.Tests;

/// <summary>One PostgreSQL container and one API host for the whole test run.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:17-alpine").Build();
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        var cs = _pg.GetConnectionString();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:Sock", cs);
            b.UseSetting("Database:Migrate", "true");
            b.UseSetting("Outbox:RunWorker", "false"); // tests drive the outbox explicitly
            b.UseSetting("RateLimits:HouseholdsPerHour", "10000");
        });
        _ = Factory.Server; // start the host and run migrations
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _pg.DisposeAsync();
    }

    public Task<int> RunOutbox() => Factory.Services.GetRequiredService<OutboxProcessor>().RunOnce();

    public async Task<T> WithDb<T>(Func<SockDb, Task<T>> f)
    {
        await using var db = await Factory.Services.GetRequiredService<IDbContextFactory<SockDb>>().CreateDbContextAsync();
        return await f(db);
    }

    public async Task<Bureau> NewHousehold(string name = "Test household", string tz = "America/Chicago")
    {
        var client = Factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/households", new { name, timeZone = tz, ownerPseudonym = "Operator A" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var body = (await res.Content.ReadFromJsonAsync<JsonObject>())!;
        return new Bureau(Factory.CreateClient(), body["token"]!.GetValue<string>(), Guid.Parse(body["household"]!["id"]!.GetValue<string>()), this);
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;

public sealed record Reply(HttpStatusCode Status, JsonNode? Body, HttpResponseMessage Raw)
{
    public JsonNode this[string key] => Body![key]!;
    public string Str(string key) => Body![key]!.GetValue<string>();
    public int Int(string key) => Body![key]!.GetValue<int>();
}

/// <summary>A household member's client. Mutations get a fresh Idempotency-Key unless one is given.</summary>
public sealed class Bureau
{
    readonly HttpClient _http;
    public string Token { get; }
    public Guid HouseholdId { get; }
    public ApiFixture Fixture { get; }

    public Bureau(HttpClient http, string token, Guid household, ApiFixture fixture)
    {
        _http = http;
        Token = token;
        HouseholdId = household;
        Fixture = fixture;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public Bureau As(string token) => new(Fixture.Factory.CreateClient(), token, HouseholdId, Fixture);

    public async Task<Reply> Get(string path) => await Wrap(await _http.GetAsync("/api/v1" + path));

    public async Task<Reply> Delete(string path) => await Wrap(await _http.DeleteAsync("/api/v1" + path));

    public async Task<Reply> Send(HttpMethod method, string path, object? body, int? ifMatch = null, string? key = null, bool withKey = true)
    {
        var req = new HttpRequestMessage(method, "/api/v1" + path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body ?? new { }), System.Text.Encoding.UTF8, "application/json"),
        };
        if (withKey) req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (ifMatch is { } v) req.Headers.TryAddWithoutValidation("If-Match", $"\"{v}\"");
        return await Wrap(await _http.SendAsync(req));
    }

    public Task<Reply> Post(string path, object? body, int? ifMatch = null, string? key = null) => Send(HttpMethod.Post, path, body, ifMatch, key);
    public Task<Reply> Put(string path, object? body, int? ifMatch = null, string? key = null) => Send(HttpMethod.Put, path, body, ifMatch, key);

    static async Task<Reply> Wrap(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        return new Reply(res.StatusCode, string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text), res);
    }

    // ---- Convenience for setting up a household ----

    public async Task<Reply> Register(string type, string code, object? extra = null)
    {
        var body = new JsonObject { ["type"] = type, ["displayCode"] = code };
        if (extra is not null)
            foreach (var (k, v) in JsonSerializer.SerializeToNode(extra)!.AsObject()) body[k] = v?.DeepClone();
        var r = await Post("/objects", body);
        Assert.True(r.Status == HttpStatusCode.Created, $"register {code}: {r.Status} {r.Body}");
        return r;
    }

    public async Task<int> LoadVersion(string load) => (await Get($"/loads/{load}")).Int("version");
    public async Task<int> CaseVersion(string id) => (await Get($"/cases/{id}")).Int("version");

    public async Task<Reply> Checkpoint(string load, object body)
    {
        var r = await Post($"/loads/{load}/checkpoints", body, await LoadVersion(load));
        Assert.True(r.Status == HttpStatusCode.Created, $"checkpoint: {r.Status} {r.Body}");
        return r;
    }

    public static object[] Ids(params string[] socks) => socks.Select(s => (object)new { subjectId = s }).ToArray();
}

public static class ReplyAssertions
{
    public static Reply Is(this Reply r, HttpStatusCode expected)
    {
        Assert.True(r.Status == expected, $"expected {(int)expected} {expected}, got {(int)r.Status} {r.Status}: {r.Body}");
        return r;
    }
}
