using FluxPayAPI.Sender.Application.Services;
using FluxPayAPI.Sender.BusinessLogic.GrpcServices;
using FluxPayAPI.Sender.Domain.Constants;
using FluxPayAPI.Sender.Persistence;
using FluxPayAPI.Sender.Presentation.DependencyInjection;
using FluxPayAPI.Sender.Presentation.Filters;
using FluxPayAPI.Sender.Presentation.Routing;
using FluxPayAPI.Sender.Presentation;
using FluxPayAPI.Shared.Application.Extensions;
using FluxPayAPI.Shared.Application.Logging;
using FluxPayAPI.Shared.Application.Metrics;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Web;
using Microsoft.IdentityModel.Logging;

var builder = WebApplication.CreateBuilder(args);
builder.AddFluxPayLogging();
builder.AddFluxPayTracing("sender");
builder.AddFluxPayMetrics();

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(8080, listenOptions => listenOptions.Protocols = HttpProtocols.Http1); // for HTTP/1.1
    options.ListenAnyIP(8081, listenOptions => listenOptions.Protocols = HttpProtocols.Http2); // for GRPC HTTP/2
});

var configurationSection = builder.Configuration.GetSection(AppSettingsConstants.AzureAd);
var databaseConnectionString = builder.Configuration[AppSettingsConstants.SenderDatabaseConnectionString];

builder.Services.AddControllers(o =>
{
    o.Filters.Add<HttpResponseExceptionFilter>();
    o.Conventions.Add(new RouteTokenTransformerConvention(new CustomParameterTransformer()));
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddFluxPaySwagger("FluxPay Sender API");
builder.Services.AddDbContext<DatabaseContext>(options =>
{
    options.UseNpgsql(databaseConnectionString);
});
builder.Services.AddCommandHandlers();
builder.Services.AddGrpc();
builder.Services.AddTransient<UserClaimsService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApi(configurationSection);

var rabbitHost = builder.Configuration[AppSettingsConstants.RabbitMqHost];
var rabbitUsername = builder.Configuration[AppSettingsConstants.RabbitMqUsername];
var rabbitPassword = builder.Configuration[AppSettingsConstants.RabbitMqPassword];

if (builder.Configuration.GetValue<bool>("Metrics:Enabled"))
{
    builder.Services.AddHostedService<OutboxMetricsService>();
}

builder.Services.AddSendObserver<DeliveryObserver>();
builder.Services.AddMassTransit(config =>
{
    config.AddEntityFrameworkOutbox<DatabaseContext>(outbox =>
    {
        outbox.UsePostgres();
        outbox.UseBusOutbox();
    });

    config.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.Host(rabbitHost, h =>
        {
            h.Username(rabbitUsername);
            h.Password(rabbitPassword);
        });
    });
});


var app = builder.Build();
using var messageActivities = OperationalLogging.ListenToMessageActivities();

IdentityModelEventSource.ShowPII = false;

app.UseSwagger();
app.UseSwaggerUI();

//app.UseHttpsRedirection();

app.UseRouting();
app.UseFluxPayHttpMetrics();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGrpcService<UserGrpcService>();

app.MigrateDatabase();

await app.RunAsync();
