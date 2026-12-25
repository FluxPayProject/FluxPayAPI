using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using FluxPayAPI.Consumer.BusinessLogic.Consumers;
using FluxPayAPI.Consumer.Presentation.DependencyInjection;
using ConsumerDb = FluxPayAPI.Consumer.Persistence.DatabaseContext;
using FluentAssertions;
using FluxPayAPI.Sender.BusinessLogic.CommandHandlers;
using FluxPayAPI.Sender.BusinessLogic.GrpcServices;
using FluxPayAPI.Sender.Persistence;
using FluxPayAPI.Sender.Presentation;
using FluxPayAPI.Shared.Application.Logging;
using FluxPayAPI.Shared.Application.Proto;
using FluxPayAPI.TestSupport;
using Grpc.Net.Client;
using MassTransit.EntityFrameworkCoreIntegration;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Trace;
using OpenTelemetry;
using Testcontainers.RabbitMq;
using Xunit;

namespace FluxPayAPI.Sender.IntegrationTests;

public class BrokerRecoveryTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task QueuedEventIsDeliveredAfterBrokerConnectionReturns()
    {
        var dbConnection = Environment.GetEnvironmentVariable("FLUXPAY_OUTBOX_TEST_DATABASE");
        var rabbitHost = Environment.GetEnvironmentVariable("FLUXPAY_TEST_RABBIT_HOST");
        var rabbitPort = Environment.GetEnvironmentVariable("FLUXPAY_TEST_RABBIT_PORT");
        var rabbitUser = Environment.GetEnvironmentVariable("FLUXPAY_TEST_RABBIT_USER");
        var rabbitPassword = Environment.GetEnvironmentVariable("FLUXPAY_TEST_RABBIT_PASSWORD");
        var rabbitVhost = Environment.GetEnvironmentVariable("FLUXPAY_TEST_RABBIT_VHOST") ?? "/";
        RabbitMqContainer rabbit = null;
        ConsumerDb consumerDb = null;
        try
        {
            if (string.IsNullOrWhiteSpace(dbConnection))
                dbConnection = await fixture.GetIsolatedConnectionStringAsync();
            if (string.IsNullOrWhiteSpace(rabbitHost))
            {
                rabbitUser = "probe";
                rabbitPassword = "probe-password";
                rabbit = new RabbitMqBuilder("rabbitmq:4.4.1-management").WithUsername(rabbitUser).WithPassword(rabbitPassword).Build();
                await rabbit.StartAsync(TestContext.Current.CancellationToken);
                rabbitHost = rabbit.Hostname;
                rabbitPort = rabbit.GetMappedPublicPort(5672).ToString();
            }

            await using var proxy = new BrokerProxy(rabbitHost, int.Parse(rabbitPort!));

            var userId = Guid.NewGuid().ToString();
            var cancellation = TestContext.Current.CancellationToken;
            var consumerConnection = new Npgsql.NpgsqlConnectionStringBuilder(dbConnection)
            {
                Database = $"consumer_{Guid.NewGuid():N}"
            }.ConnectionString;
            consumerDb = new ConsumerDb(new DbContextOptionsBuilder<ConsumerDb>()
                .UseNpgsql(consumerConnection).Options);
            var recorder = new TraceRecorder();

            WebApplication CreateSender()
            {
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0,
                    endpoint => endpoint.Protocols = HttpProtocols.Http2));
                var services = builder.Services;
                services.AddGrpc();
                if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
                    services.AddOpenTelemetry().WithTracing(FluxPayTracing.ConfigureInstrumentation);
                else
                    builder.AddFluxPayTracing("sender");
                services.AddOpenTelemetry().WithTracing(traces => traces.AddProcessor(recorder));
                services.AddSingleton<OutboxMetricsService>();
                services.AddDbContext<DatabaseContext>(options => options.UseNpgsql(dbConnection));
                services.AddScoped<CreateUserCommandHandler>();
                services.Configure<MassTransitHostOptions>(options => { options.WaitUntilStarted = true; options.StartTimeout = TimeSpan.FromSeconds(30); });
                services.AddMassTransit(config =>
                {
                    config.AddEntityFrameworkOutbox<DatabaseContext>(outbox =>
                    {
                        outbox.UsePostgres();
                        outbox.UseBusOutbox();
                        outbox.QueryDelay = TimeSpan.FromMilliseconds(100);
                    });
                    config.UsingRabbitMq((context, bus) =>
                    {
                        bus.Host("127.0.0.1", (ushort)proxy.Port, rabbitVhost, h =>
                        {
                            h.Username(rabbitUser!);
                            h.Password(rabbitPassword!);
                        });
                        bus.ConfigureEndpoints(context);
                    });
                });
                var app = builder.Build();
                app.MapGrpcService<UserGrpcService>();
                return app;
            }

            using var consumer = CreateConsumer(consumerConnection, rabbitHost, ushort.Parse(rabbitPort!),
                rabbitVhost, rabbitUser!, rabbitPassword!, userId);
            await consumerDb.Database.MigrateAsync(cancellation);
            await consumer.StartAsync(cancellation);

            ActivityTraceId traceId;
            await using (var host = CreateSender())
            {
                await using (var scope = host.Services.CreateAsyncScope())
                    await scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.MigrateAsync(TestContext.Current.CancellationToken);
                await host.StartAsync(TestContext.Current.CancellationToken);
                proxy.Disconnect();
                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
                    using var channel = GrpcChannel.ForAddress(host.Urls.Single());
                    var client = new User.UserClient(channel);
                    // PostgreSQL rejects NUL in text. The RPC still completes with transport status OK.
                    using (var failed = new Activity("rejected request") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start())
                    {
                        var rejected = await client.CreateUserAsync(new CreateUserRequest
                        {
                            UserId = Guid.NewGuid().ToString(),
                            Email = "invalid\0@example.com"
                        }, cancellationToken: TestContext.Current.CancellationToken);
                        rejected.IsSuccess.Should().BeFalse();
                        var failure = recorder.Spans.Single(span => span.TraceId == failed!.TraceId && span.Kind == ActivityKind.Server);
                        failure.Status.Should().Be(ActivityStatusCode.Error);
                        failure.GetTagItem("fluxpay.outcome").Should().Be("failure");
                        failure.StatusDescription.Should().BeNull();
                    }

                    traceId = await AuthorizationRequest.StoreUserAsync(host.Urls.Single(), userId, cancellation);
                    TestContext.Current.TestOutputHelper?.WriteLine($"CreateUser TraceId={traceId}");
                    (await db.UserCreatedEvents.CountAsync(x => x.UserId == userId, TestContext.Current.CancellationToken)).Should().Be(1);
                    (await db.Set<OutboxMessage>().CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
                    recorder.Consumed.Task.IsCompleted.Should().BeFalse();
                }
                await AssertOutboxMetricsAsync(host, pending: true);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            await using var restarted = CreateSender();
            proxy.Reconnect();
            await restarted.StartAsync(TestContext.Current.CancellationToken);
            var consumed = await recorder.Consumed.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellation);
            consumed.TraceId.Should().Be(traceId);
            consumed.GetTagItem("fluxpay.outcome").Should().Be("success");
            (await consumerDb.UserEntities.CountAsync(x => x.Id == userId, cancellation)).Should().Be(1);
            await AssertOutboxMetricsAsync(restarted, pending: false);
            await consumer.StopAsync(cancellation);
            await restarted.StopAsync(cancellation);
            var spans = recorder.Spans.Where(span => span.TraceId == traceId).ToArray();
            var login = spans.Single(span => span.Kind == ActivityKind.Server && span.DisplayName.Contains("/login"));
            var grpc = spans.Single(span => span.Kind == ActivityKind.Client && span.DisplayName.Contains("CreateUser"));
            grpc.ParentSpanId.Should().Be(login.SpanId);
            var sender = spans.Single(span => span.Kind == ActivityKind.Server && span.DisplayName.Contains("CreateUser"));
            sender.ParentSpanId.Should().Be(grpc.SpanId);
            sender.GetTagItem("fluxpay.outcome").Should().Be("success");
            spans.Should().Contain(span => span.DisplayName == "outbox send");
            spans.Should().Contain(span => span.DisplayName == "outbox process");
            spans.Should().Contain(span => span.DisplayName == "PostgreSQL" && span.ParentSpanId == sender.SpanId);
            spans.Select(span => span.SpanId).Should().OnlyHaveUniqueItems();
            spans.SelectMany(span => span.TagObjects).Should().NotContain(tag =>
                tag.Value != null && (tag.Value.ToString()!.Contains(userId) || tag.Value.ToString()!.Contains("test@example.com")));
        }
        finally
        {
            if (consumerDb != null)
            {
                await using (consumerDb)
                    await consumerDb.Database.EnsureDeletedAsync();
            }
            if (rabbit != null) await rabbit.DisposeAsync();
        }
    }

    private sealed class TraceRecorder : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Spans { get; } = new();

        public TaskCompletionSource<Activity> Consumed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void OnEnd(Activity span)
        {
            Spans.Enqueue(span);
            if (span.Kind == ActivityKind.Consumer && span.GetTagItem("fluxpay.outcome") != null)
                Consumed.TrySetResult(span);
        }
    }

    private static async Task AssertOutboxMetricsAsync(IHost host, bool pending)
    {
        var collector = host.Services.GetRequiredService<OutboxMetricsService>();
        var cancellation = TestContext.Current.CancellationToken;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await Task.Delay(100, cancellation);
            await collector.CollectAsync(cancellation);
            OutboxMetricsService.QueryUp.Value.Should().Be(1);
            var age = OutboxMetricsService.OldestPendingAge.Value;
            if (pending ? age > 0 : age == 0) return;
        }
        throw new TimeoutException($"Outbox pending={pending}, last age={OutboxMetricsService.OldestPendingAge.Value}");
    }

    private static IHost CreateConsumer(string connection, string rabbitHost, ushort port, string vhost,
        string username, string password, string userId)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSignalR();
        builder.Services.AddCommandHandlers();
        builder.Services.AddDbContext<ConsumerDb>(options => options.UseNpgsql(connection));
        builder.Services.Configure<MassTransitHostOptions>(options => options.WaitUntilStarted = true);
        builder.Services.AddMassTransit(config =>
        {
            config.AddConsumer<EventConsumer>();
            config.AddEntityFrameworkOutbox<ConsumerDb>(outbox => outbox.UsePostgres());
            config.UsingRabbitMq((context, bus) =>
            {
                bus.Host(rabbitHost, port, vhost, settings =>
                {
                    settings.Username(username);
                    settings.Password(password);
                });
                bus.ReceiveEndpoint($"event-{userId}", endpoint =>
                {
                    endpoint.AutoDelete = true;
                    endpoint.UseEntityFrameworkOutbox<ConsumerDb>(context);
                    endpoint.ConfigureConsumer<EventConsumer>(context);
                });
            });
        });
        return builder.Build();
    }

    private sealed class BrokerProxy : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly ConcurrentDictionary<TcpClient, byte> connections = new();
        private readonly string targetHost;
        private readonly int targetPort;
        private volatile bool online = true;
        private readonly Task acceptLoop;
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public BrokerProxy(string targetHost, int targetPort)
        {
            this.targetHost = targetHost;
            this.targetPort = targetPort;
            listener.Start();
            acceptLoop = AcceptAsync();
        }

        public void Disconnect()
        {
            online = false;
            foreach (var connection in connections.Keys) connection.Dispose();
        }

        public void Reconnect() => online = true;

        private async Task AcceptAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var client = await listener.AcceptTcpClientAsync(stop.Token);
                    if (!online) { client.Dispose(); continue; }
                    _ = ForwardAsync(client);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }

        private async Task ForwardAsync(TcpClient client)
        {
            using (client)
            using (var upstream = new TcpClient())
            {
                connections.TryAdd(client, 0);
                connections.TryAdd(upstream, 0);
                try
                {
                    if (!online) return;
                    await upstream.ConnectAsync(targetHost, targetPort, stop.Token);
                    var a = client.GetStream().CopyToAsync(upstream.GetStream(), stop.Token);
                    var b = upstream.GetStream().CopyToAsync(client.GetStream(), stop.Token);
                    await Task.WhenAny(a, b);
                }
                catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
                finally
                {
                    connections.TryRemove(client, out _);
                    connections.TryRemove(upstream, out _);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            Disconnect();
            stop.Cancel();
            listener.Stop();
            await acceptLoop;
            stop.Dispose();
        }
    }
}
