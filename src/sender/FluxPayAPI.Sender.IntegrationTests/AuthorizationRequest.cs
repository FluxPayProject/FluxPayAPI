using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluxPayAPI.Authorization.BusinessLogic.Services;
using FluxPayAPI.Authorization.Persistence;
using FluxPayAPI.Shared.Application.Constants;
using FluxPayAPI.Shared.DTO.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IdentityModel.OidcConstants;

namespace FluxPayAPI.Sender.IntegrationTests;

internal static class AuthorizationRequest
{
    public static async Task<ActivityTraceId> StoreUserAsync(string senderUrl, string userId, CancellationToken cancellation)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddMemoryCache();
        builder.Services.AddDbContext<DatabaseContext>(options => options.UseInMemoryDatabase(userId));
        await using var app = builder.Build();
        using var client = new HttpClient();
        var store = new TicketStore(senderUrl, app.Services.GetRequiredService<IServiceScopeFactory>(),
            new TicketSerializer(), client, new AzureAdConfiguration(), app.Services.GetRequiredService<IMemoryCache>(),
            app.Services.GetRequiredService<ILoggerFactory>());
        app.MapPost("/login", async () =>
        {
            await store.StoreAsync(NewTicket(userId));
            return Activity.Current!.TraceId.ToString();
        });
        await app.StartAsync(cancellation);
        using var response = await client.PostAsync(app.Urls.Single() + "/login", null, cancellation);
        response.EnsureSuccessStatusCode();
        var trace = await response.Content.ReadAsStringAsync(cancellation);
        await app.StopAsync(cancellation);
        return ActivityTraceId.CreateFromString(trace);
    }

    // Synthetic claims exercise the real ticket store without contacting the identity provider.
    private static AuthenticationTicket NewTicket(string userId)
    {
        static string Token(string key, string value) =>
            new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(claims: [new Claim(key, value)]));

        var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
        properties.StoreTokens([
            new AuthenticationToken { Name = TokenTypes.IdentityToken, Value = Token(ClaimsConstants.Sid, Guid.NewGuid().ToString()) },
            new AuthenticationToken { Name = TokenTypes.AccessToken, Value = Token(ClaimsConstants.UniqueName, "test@example.com") },
            new AuthenticationToken { Name = TokenTypes.RefreshToken, Value = "test" }
        ]);
        var identity = new ClaimsIdentity([new Claim(ClaimsConstants.Sub, userId)], "test");
        return new AuthenticationTicket(new ClaimsPrincipal(identity), properties, "Cookies");
    }
}
