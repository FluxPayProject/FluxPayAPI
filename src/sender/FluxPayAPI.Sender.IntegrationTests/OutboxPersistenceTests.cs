using System.Diagnostics;
using FluxPayAPI.Shared.Application.Logging;
using FluxPayAPI.TestSupport;
using FluentAssertions;
using FluxPayAPI.Sender.BusinessLogic.CommandHandlers;
using FluxPayAPI.Sender.Persistence;
using FluxPayAPI.Shared.DTO.Enums;
using FluxPayAPI.Shared.DTO.Messages;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace FluxPayAPI.Sender.IntegrationTests;

public class OutboxPersistenceTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task PersistsEventBeforeTransportStartsAndDeliversItAfterwards()
    {
        var externalConnection = Environment.GetEnvironmentVariable("FLUXPAY_OUTBOX_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(externalConnection))
            externalConnection = await fixture.GetIsolatedConnectionStringAsync();

        using var listener = OperationalLogging.ListenToMessageActivities();
        var delivered = new TaskCompletionSource<(UserCreatedEventMessage Message, ActivityTraceId? TraceId)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = Host.CreateDefaultBuilder().ConfigureServices(services =>
        {
            services.AddSingleton(delivered);
            services.AddDbContext<DatabaseContext>(options => options.UseNpgsql(externalConnection));
            services.AddScoped<CreateUserCommandHandler>();
            services.AddMassTransit(config =>
            {
                config.AddConsumer<ProbeConsumer>();
                config.AddEntityFrameworkOutbox<DatabaseContext>(outbox =>
                {
                    outbox.UsePostgres();
                    outbox.UseBusOutbox();
                    outbox.QueryDelay = TimeSpan.FromMilliseconds(100);
                });
                config.UsingInMemory((context, bus) => bus.ConfigureEndpoints(context));
            });
        }).Build();

        var userId = Guid.NewGuid().ToString();
        ActivityTraceId traceId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
            var handler = scope.ServiceProvider.GetRequiredService<CreateUserCommandHandler>();
            using var request = new Activity("CreateUser").SetIdFormat(ActivityIdFormat.W3C).Start();
            traceId = request.TraceId;
            var result = await handler.HandleAsync(new CreateUserCommand(userId, "test@example.com", UserRole.User, UserStatus.Active));
            result.IsSuccess.Should().BeTrue();
            (await db.UserCreatedEvents.CountAsync(x => x.UserId == userId, TestContext.Current.CancellationToken)).Should().Be(1);
            (await db.Set<OutboxMessage>().CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
            delivered.Task.IsCompleted.Should().BeFalse();
        }

        await host.StartAsync(TestContext.Current.CancellationToken);
        var (message, receivedTraceId) = await delivered.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        message.UserId.Should().Be(userId);
        receivedTraceId.Should().Be(traceId);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    public class ProbeConsumer(TaskCompletionSource<(UserCreatedEventMessage Message, ActivityTraceId? TraceId)> delivered) : IConsumer<UserCreatedEventMessage>
    {
        public Task Consume(ConsumeContext<UserCreatedEventMessage> context)
        {
            delivered.TrySetResult((context.Message, Activity.Current?.TraceId));
            return Task.CompletedTask;
        }
    }
}
