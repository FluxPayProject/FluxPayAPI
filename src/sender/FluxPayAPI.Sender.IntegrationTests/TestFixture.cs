using FluxPayAPI.TestSupport;
using FluxPayAPI.Sender.BusinessLogic.CommandHandlers;
using FluxPayAPI.Sender.IntegrationTests.Configuration;
using FluxPayAPI.Sender.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FluxPayAPI.Sender.IntegrationTests;

public class TestFixture(PostgreSqlFixture postgres) : IAsyncDisposable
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

    private ServiceProvider _serviceProvider;
    private Task _databaseInitialization;

    internal Task EnsureDatabaseInitializedAsync() =>
        _databaseInitialization ??= InitializeDatabaseAsync();

    private async Task InitializeDatabaseAsync()
    {
        var databaseConnectionString = await postgres.GetIsolatedConnectionStringAsync();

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

    public ValueTask DisposeAsync() => _serviceProvider?.DisposeAsync() ?? ValueTask.CompletedTask;
}
