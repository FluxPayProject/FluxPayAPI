using FluxPayAPI.Sender.BusinessLogic.CommandHandlers;
using FluxPayAPI.Sender.IntegrationTests.Configuration;
using FluxPayAPI.Sender.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace FluxPayAPI.Sender.IntegrationTests;

public class TestFixture : IAsyncLifetime
{
    internal DatabaseContext DatabaseContextFixture { get; private set; }

    internal CreateUserCommandHandler CreateUserCommandHandler { get; private set; }
    internal AddContactCommandHandler AddContactCommandHandler { get; private set; }
    internal AttachCreditCardToAccountCommandHandler AttachCreditCardToAccountCommandHandler { get; private set; }
    internal DeleteContactCommandHandler DeleteContactCommandHandler { get; private set; }
    internal DeleteCreditCardCommandHandler DeleteCreditCardCommandHandler { get; private set; }
    internal EditCreditCardCommandHandler EditCreditCardCommandHandler { get; private set; }
    internal NotSuspendUserCommandHandler NotSuspendUserCommandHandler { get; private set; }
    internal OpenSupportTicketCommandHandler OpenSupportTicketCommandHandler { get; private set; }
    internal ResolveSupportTicketCommandHandler ResolveSupportTicketCommandHandler { get; private set; }
    internal RollBackTransactionCommandHandler RollBackTransactionCommandHandler { get; private set; }
    internal SuspendUserCommandHandler SuspendUserCommandHandler { get; private set; }
    internal TopUpAccountBalanceCommandHandler TopUpAccountBalanceCommandHandler { get; private set; }
    internal UpdateUserRoleCommandHandler UpdateUserRoleCommandHandler { get; private set; }
    internal CreateTransactionUserToUserCommandHandler CreateTransactionUserToUserCommandHandler { get; private set; }

    private PostgreSqlContainer _postgres;
    private Task _postgresStartup;
    private ServiceProvider _serviceProvider;
    private Task _databaseInitialization;

    internal Task EnsureDatabaseInitializedAsync() =>
        _databaseInitialization ??= InitializeDatabaseAsync();

    private async Task InitializeDatabaseAsync()
    {
        var postgres = await GetPostgresAsync();

        var databaseConnectionString = postgres.GetConnectionString();

        _serviceProvider = SenderStartup.Initialize(databaseConnectionString);

        DatabaseContextFixture = _serviceProvider.GetRequiredService<DatabaseContext>() ??
                                 throw new InvalidOperationException("DatabaseContext service is not registered in the DI.");

        CreateUserCommandHandler = _serviceProvider.GetRequiredService<CreateUserCommandHandler>();
        AddContactCommandHandler = _serviceProvider.GetRequiredService<AddContactCommandHandler>();
        AttachCreditCardToAccountCommandHandler = _serviceProvider.GetRequiredService<AttachCreditCardToAccountCommandHandler>();
        DeleteContactCommandHandler = _serviceProvider.GetRequiredService<DeleteContactCommandHandler>();
        DeleteCreditCardCommandHandler = _serviceProvider.GetRequiredService<DeleteCreditCardCommandHandler>();
        EditCreditCardCommandHandler = _serviceProvider.GetRequiredService<EditCreditCardCommandHandler>();
        NotSuspendUserCommandHandler = _serviceProvider.GetRequiredService<NotSuspendUserCommandHandler>();
        OpenSupportTicketCommandHandler = _serviceProvider.GetRequiredService<OpenSupportTicketCommandHandler>();
        ResolveSupportTicketCommandHandler = _serviceProvider.GetRequiredService<ResolveSupportTicketCommandHandler>();
        RollBackTransactionCommandHandler = _serviceProvider.GetRequiredService<RollBackTransactionCommandHandler>();
        SuspendUserCommandHandler = _serviceProvider.GetRequiredService<SuspendUserCommandHandler>();
        TopUpAccountBalanceCommandHandler = _serviceProvider.GetRequiredService<TopUpAccountBalanceCommandHandler>();
        UpdateUserRoleCommandHandler = _serviceProvider.GetRequiredService<UpdateUserRoleCommandHandler>();
        CreateTransactionUserToUserCommandHandler = _serviceProvider.GetRequiredService<CreateTransactionUserToUserCommandHandler>();

        await DatabaseContextFixture.Database.MigrateAsync();
    }

    internal async Task<string> GetIsolatedConnectionStringAsync()
    {
        var postgres = await GetPostgresAsync();
        return new NpgsqlConnectionStringBuilder(postgres.GetConnectionString())
        {
            Database = $"test_{Guid.NewGuid():N}"
        }.ConnectionString;
    }

    private async Task<PostgreSqlContainer> GetPostgresAsync()
    {
        if (_postgres == null)
        {
            _postgres = new PostgreSqlBuilder("postgres:18.7-alpine").Build();
            _postgresStartup = _postgres.StartAsync();
        }

        await _postgresStartup;
        return _postgres;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        try
        {
            if (_serviceProvider != null)
                await _serviceProvider.DisposeAsync();
        }
        finally
        {
            if (_postgres != null)
                await _postgres.DisposeAsync();
        }
    }
}
