using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Sock.Api.Features;
using Sock.Api.Http;
using Sock.Infrastructure.Data;
using Sock.Infrastructure.Outbox;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

var connectionString = config.GetConnectionString("Sock")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Sock (or the ConnectionStrings__Sock environment variable).");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddDbContextFactory<SockDb>(o => o.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());
// The request-scoped context is bound to the authenticated household, so every private query is filtered by it.
builder.Services.AddScoped(sp =>
{
    var db = sp.GetRequiredService<IDbContextFactory<SockDb>>().CreateDbContext();
    var user = sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User;
    if (user?.FindFirst(Claims.Household)?.Value is { } h) db.CurrentHousehold = Guid.Parse(h);
    return db;
});
builder.Services.AddScoped<Commands>();
builder.Services.AddSingleton<OutboxProcessor>();
if (config.GetValue("Outbox:RunWorker", true)) builder.Services.AddHostedService<OutboxWorker>();

builder.Services.AddAuthentication(TokenAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, TokenAuthHandler>(TokenAuthHandler.SchemeName, null);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Viewer, p => p.RequireAuthenticatedUser())
    .AddPolicy(Policies.Investigator, p => p.RequireRole(Roles.Owner, Roles.Investigator))
    .AddPolicy(Policies.Owner, p => p.RequireRole(Roles.Owner))
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("bootstrap", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:HouseholdsPerHour", 20), Window = TimeSpan.FromHours(1) }));
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:3000"])
    .WithHeaders("Authorization", "Content-Type", "Idempotency-Key", "If-Match")
    .WithExposedHeaders("ETag", "Location", Commands.ReplayHeader)
    .WithMethods("GET", "POST", "PUT", "DELETE")));

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
});

var app = builder.Build();

if (config.GetValue("Database:Migrate", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<SockDb>>().CreateDbContextAsync();
    await db.Database.MigrateAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapOpenApi().AllowAnonymous();
app.MapGet("/", () => Results.Ok(new
{
    service = "Bureau of Textile Recovery · household API",
    api = "/api/v1",
    openapi = "/openapi/v1.json",
})).AllowAnonymous();
app.MapGet("/health", async (IDbContextFactory<SockDb> factory) =>
{
    await using var db = await factory.CreateDbContextAsync();
    return await db.Database.CanConnectAsync()
        ? Results.Ok(new { status = "ok" })
        : Results.Problem(statusCode: 503, title: "Database unavailable", detail: "Unsent drafts are not saved. Nothing was recorded.");
}).AllowAnonymous();

var api = app.MapGroup("/api/v1");
HouseholdEndpoints.Map(api);
Objects.Map(api);
LoadEndpoints.Map(api);
CaseEndpoints.Map(api);
CorrectionEndpoints.Map(api);
DeskEndpoints.Map(api);

app.Run();

public partial class Program;
