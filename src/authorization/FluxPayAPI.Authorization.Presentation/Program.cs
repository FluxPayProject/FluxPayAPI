using FluxPayAPI.Authorization.BusinessLogic.CommandHandlers;
using FluxPayAPI.Authorization.Domain.Constants;
using FluxPayAPI.Authorization.Persistence;
using FluxPayAPI.Authorization.Presentation.DependencyInjection;
using FluxPayAPI.Shared.Application.Logging;
using FluxPayAPI.Shared.Application.Metrics;
using FluxPayAPI.Shared.DTO.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
builder.AddFluxPayLogging();
builder.AddFluxPayTracing("authorization");
builder.AddFluxPayMetrics();

var azAdSection = builder.Configuration.GetSection(AppSettingsConstants.AzureAdSelection);
var azAdConfig = azAdSection.Get<AzureAdConfiguration>();
var adClientSecret = Environment.GetEnvironmentVariable(AppSettingsConstants.EntraIdAuthSecret);
var reverseProxySection = builder.Configuration.GetSection(AppSettingsConstants.ReverseProxySelection);
var databaseConnectionString = builder.Configuration[AppSettingsConstants.AuthDatabaseConnectionString];

var allowOrigins = builder.Configuration.GetSection(AppSettingsConstants.AllowedOrigins).Get<string[]>();

azAdConfig.ClientSecret = adClientSecret;

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.ConfigureSwagger();
builder.Services.AddSpaStaticFiles(config => { config.RootPath = "wwwroot"; });
builder.Services.AddMvc();
builder.Services.ConfigureYarp(reverseProxySection);
builder.Services.ConfigureCors(allowOrigins);
builder.Services.ConfigureSameSiteNoneCookiePolicy();
builder.Services.AddDbContext<DatabaseContext>(options => { options.UseNpgsql(databaseConnectionString); });

if (string.IsNullOrEmpty(adClientSecret))
{
    throw new InvalidOperationException($"Missing required setting: {AppSettingsConstants.EntraIdAuthSecret}.");
}

builder.Services.AddAppAuthentication(
    azAdConfig.Authority,
    azAdConfig.ClientId.ToString(),
    azAdConfig.ClientSecret,
    azAdConfig.CallbackPath,
    azAdConfig.Scopes,
    builder.Environment.IsDevelopment());

builder.Services.AddSingleton<IMemoryCache>(_ => new MemoryCache(new MemoryCacheOptions()));

builder.Services.AddScoped(_ => azAdConfig);
builder.Services.AddScoped<RefreshTokenCommandHandler>();
builder.Services.AddScoped<GetTokenCommandHandler>();

// ######################################################## GRPC CONFIGS ########################################################

builder.Services.AddGrpc();

// ######################################################## GRPC CONFIGS ########################################################

builder.Services.AddHttpClient();

builder.Services.AddTicketStore();
builder.Services.AddHostedServices();


// In AKS, HAProxy routes this endpoint to the primary elected by Sentinel.

var valkeyEndpoint = builder.Configuration[AppSettingsConstants.ValkeyUrl];

if (string.IsNullOrEmpty(valkeyEndpoint))
{
    throw new InvalidOperationException($"Missing required setting: {AppSettingsConstants.ValkeyUrl}.");
}

var valkeyPassword = builder.Configuration[AppSettingsConstants.ValkeyPassword];

if (string.IsNullOrEmpty(valkeyPassword))
{
    throw new InvalidOperationException($"Missing required setting: {AppSettingsConstants.ValkeyPassword}.");
}

using var valkey = await ConnectionMultiplexer.ConnectAsync(new ConfigurationOptions
{
    EndPoints = { valkeyEndpoint },
    Password = valkeyPassword,
    AbortOnConnectFail = false
});

builder.Services.AddDataProtection()
    .PersistKeysToStackExchangeRedis(valkey, "DataProtection-Keys");

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c => { c.SwaggerEndpoint("/swagger/v1/swagger.json", "FluxPay Authorization API V1"); });

//app.UseHttpsRedirection();

app.UseHsts();

app.UseStaticFiles();

app.UseSpaStaticFiles();

app.UseCookiePolicy();

app.UseRouting();
app.UseFluxPayRequestLogging();
app.UseFluxPayHttpMetrics("/sender/{**catch-all}");

app.UseCors(CorsServices.CorsPolicyName);

app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

app.MapReverseProxy();

app.MigrateDatabase();

app.Map(SpaRouting.Transactions, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));
app.Map(SpaRouting.Cards, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));
app.Map(SpaRouting.Deposit, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));
app.Map(SpaRouting.Contacts, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));
app.Map(SpaRouting.Support, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));
app.Map(SpaRouting.Tickets, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));
app.Map(SpaRouting.Users, config => config.UseSpa(spa => spa.Options.SourcePath = "/wwwroot"));

await app.RunAsync();
