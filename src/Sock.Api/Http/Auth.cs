using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sock.Infrastructure.Data;

namespace Sock.Api.Http;

public sealed record Actor(Guid HouseholdId, Guid MemberId, string Role, string Pseudonym)
{
    public static Actor From(ClaimsPrincipal user) => new(
        Guid.Parse(user.FindFirstValue(Claims.Household)!), Guid.Parse(user.FindFirstValue(Claims.Member)!),
        user.FindFirstValue(ClaimTypes.Role)!, user.FindFirstValue(ClaimTypes.Name)!);
}

public static class Claims
{
    public const string Household = "sock:household", Member = "sock:member";
}

public static class Policies
{
    public const string Viewer = "viewer", Investigator = "investigator", Owner = "owner";
}

/// <summary>Opaque bearer tokens. Only a SHA-256 hash is stored; the token is shown once.</summary>
public static class Tokens
{
    public static string New() => "sip_" + Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    static string Base64UrlEncode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Resolves the household member on the server from the bearer token on every request.</summary>
public sealed class TokenAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IDbContextFactory<SockDb> factory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bearer";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        var token = header["Bearer ".Length..].Trim();
        if (token.Length is < 10 or > 200) return AuthenticateResult.Fail("Malformed token");

        var hash = Tokens.Hash(token);
        await using var db = await factory.CreateDbContextAsync(Context.RequestAborted);
        var member = await db.Members.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(m => m.TokenHash == hash && m.RevokedAt == null, Context.RequestAborted);
        if (member is null) return AuthenticateResult.Fail("Unknown or revoked token");

        var identity = new ClaimsIdentity(
        [
            new Claim(Claims.Household, member.HouseholdId.ToString()),
            new Claim(Claims.Member, member.Id.ToString()),
            new Claim(ClaimTypes.Role, member.Role),
            new Claim(ClaimTypes.Name, member.Pseudonym),
        ], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
