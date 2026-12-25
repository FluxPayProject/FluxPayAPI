using System.Collections.Concurrent;
using FluxPayAPI.Consumer.Presentation;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FluxPayAPI.Consumer.IntegrationTests;

public sealed class MessageLoggingTests
{
    public record Probe(bool AlwaysFail);

    public sealed class ProbeConsumer : IConsumer<Probe>
    {
        public Task Consume(ConsumeContext<Probe> context)
        {
            if (context.Message.AlwaysFail || context.GetRetryAttempt() == 0)
                throw new InvalidOperationException("synthetic failure");

            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(false, "ConsumeAttemptFailed:1,Consumed:2")]
    [InlineData(true, "ConsumeAttemptFailed:1,ConsumeAttemptFailed:2,ConsumeAttemptFailed:3,ConsumeAttemptFailed:4,ReceiveFailed:")]
    public async Task ReportsEachAttemptAndFinalOutcome(bool alwaysFail, string expected)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var logger = new RecordingLogger();
        using var host = Host.CreateDefaultBuilder().ConfigureServices(services =>
        {
            services.AddSingleton<ILogger<MessageMetricsObserver>>(logger);
            services.AddReceiveObserver<MessageMetricsObserver>();
            services.AddMassTransit(config =>
            {
                config.AddConsumer<ProbeConsumer>();
                config.UsingInMemory((ctx, bus) => bus.ReceiveEndpoint("notification-queue", endpoint =>
                {
                    endpoint.UseMessageRetry(retry =>
                    {
                        retry.Interval(3, TimeSpan.FromMilliseconds(25));
                        retry.ConnectRetryObserver(new MessageMetricsObserver.RetryObserver(logger));
                    });
                    endpoint.ConfigureConsumer<ProbeConsumer>(ctx);
                }));
            });
        }).Build();

        await host.StartAsync(cancellation);
        var bus = host.Services.GetRequiredService<IBus>();
        var endpoint = await bus.GetSendEndpoint(new Uri("queue:notification-queue"));
        var id = NewId.NextGuid();
        await endpoint.Send(new Probe(alwaysFail), context => context.MessageId = id, cancellation);
        await logger.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
        await host.StopAsync(cancellation);

        logger.Entries.Should().AllSatisfy(entry => entry.MessageId.Should().Be(id));
        string.Join(",", logger.Entries.Select(entry => entry.Event)).Should().Be(expected);
    }

    private sealed class RecordingLogger : ILogger<MessageMetricsObserver>
    {
        public ConcurrentQueue<(string Event, Guid? MessageId)> Entries { get; } = new();
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception exception,
            Func<TState, Exception, string> formatter)
        {
            var fields = ((IEnumerable<KeyValuePair<string, object>>)state).ToDictionary();
            Entries.Enqueue(($"{eventId.Name}:{fields.GetValueOrDefault("Attempt")}", (Guid?)fields["MessageId"]));
            if (eventId.Name is "Consumed" or "ReceiveFailed")
                Completed.TrySetResult();
        }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
    }
}
