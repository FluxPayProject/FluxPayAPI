using FluxPayAPI.TestSupport;
using FluxPayAPI.Consumer.BusinessLogic.CommandHandlers;
using FluxPayAPI.Consumer.BusinessLogic.QueryHandlers;
using FluxPayAPI.Consumer.Domain.Constants;
using FluxPayAPI.Consumer.IntegrationTests.Configuration;
using FluxPayAPI.Consumer.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FluxPayAPI.Consumer.IntegrationTests;

public class TestFixture(PostgreSqlFixture postgres) : IAsyncDisposable
{
    internal DatabaseContext DatabaseContextFixture { get; private set; }
    internal AddCreditCardCommandHandler AddCreditCardCommandHandler { get; private set; }
    internal ChangeCreditCardCommandHandler ChangeCreditCardCommandHandler { get; private set; }
    internal CreateContactCommandHandler CreateContactCommandHandler { get; private set; }
    internal CreateTransactionCardToUserCommandHandler CreateTransactionCardToUserCommandHandler { get; private set; }
    internal CreateTransactionUserToUserCommandHandler CreateTransactionUserToUserCommandHandler { get; private set; }
    internal CreateUserCommandHandler CreateUserCommandHandler { get; private set; }
    internal DeleteContactCommandHandler DeleteContactCommandHandler { get; private set; }
    internal DeleteCreditCardCommandHandler DeleteCreditCardCommandHandler { get; private set; }
    internal NotSuspendUserCommandHandler NotSuspendUserCommandHandler { get; private set; }
    internal OpenSupportTicketCommandHandler OpenSupportTicketCommandHandler { get; private set; }
    internal ResolveSupportTicketCommandHandler ResolveSupportTicketCommandHandler { get; private set; }
    internal RollBackTransactionCommandHandler RollBackTransactionCommandHandler { get; private set; }
    internal SuspendUserCommandHandler SuspendUserCommandHandler { get; private set; }
    internal UpdateUserRoleCommandHandler UpdateUserRoleCommandHandler { get; private set; }

    internal GetContactsBySearchQueryHandler GetContactsBySearchQueryHandler { get; private set; }
    internal GetContactsQueryHandler GetContactsQueryHandler { get; private set; }
    internal GetCreditCardsQueryHandler GetCreditCardsQueryHandler { get; private set; }
    internal GetProfileByIdQueryHandler GetProfileByIdQueryHandler { get; private set; }
    internal GetProfileQueryHandler GetProfileQueryHandler { get; private set; }
    internal GetSupportTicketsQueryHandler GetSupportTicketsQueryHandler { get; private set; }
    internal GetTicketsQueryHandler GetTicketsQueryHandler { get; private set; }
    internal GetTransactionsQueryHandler GetTransactionsQueryHandler { get; private set; }
    internal GetTransactionsBySearchQueryHandler GetTransactionsBySearchQueryHandler { get; private set; }
    internal GetTransactionsByUserIdQueryHandler GetTransactionsByUserIdQueryHandler { get; private set; }
    internal GetUsersBySearchQueryHandler GetUsersBySearchQueryHandler { get; private set; }
    internal GetUsersQueryHandler GetUsersQueryHandler { get; private set; }

    private ServiceProvider _serviceProvider;
    private Task _databaseInitialization;

    internal Task EnsureDatabaseInitializedAsync() =>
        _databaseInitialization ??= InitializeDatabaseAsync();

    private async Task InitializeDatabaseAsync()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json")
            .Build();

        var databaseConnectionString = await postgres.GetIsolatedConnectionStringAsync();

        var jsonConfigProvider = configuration.Providers.First(x => x.GetType() == typeof(JsonConfigurationProvider));
        jsonConfigProvider.Set(AppSettingsConstants.ShouldCreateSeeds, "false");
        jsonConfigProvider.Set(AppSettingsConstants.ShouldCreateSeedsForAdmin, "false");

        _serviceProvider = ConsumerStartup.Initialize(databaseConnectionString, configuration);

        DatabaseContextFixture = _serviceProvider.GetRequiredService<DatabaseContext>();

        AddCreditCardCommandHandler = _serviceProvider.GetRequiredService<AddCreditCardCommandHandler>();
        ChangeCreditCardCommandHandler = _serviceProvider.GetRequiredService<ChangeCreditCardCommandHandler>();
        CreateContactCommandHandler = _serviceProvider.GetRequiredService<CreateContactCommandHandler>();
        CreateTransactionCardToUserCommandHandler = _serviceProvider.GetRequiredService<CreateTransactionCardToUserCommandHandler>();
        CreateTransactionUserToUserCommandHandler = _serviceProvider.GetRequiredService<CreateTransactionUserToUserCommandHandler>();
        CreateUserCommandHandler = _serviceProvider.GetRequiredService<CreateUserCommandHandler>();
        DeleteContactCommandHandler = _serviceProvider.GetRequiredService<DeleteContactCommandHandler>();
        DeleteCreditCardCommandHandler = _serviceProvider.GetRequiredService<DeleteCreditCardCommandHandler>();
        NotSuspendUserCommandHandler = _serviceProvider.GetRequiredService<NotSuspendUserCommandHandler>();
        OpenSupportTicketCommandHandler = _serviceProvider.GetRequiredService<OpenSupportTicketCommandHandler>();
        ResolveSupportTicketCommandHandler = _serviceProvider.GetRequiredService<ResolveSupportTicketCommandHandler>();
        RollBackTransactionCommandHandler = _serviceProvider.GetRequiredService<RollBackTransactionCommandHandler>();
        SuspendUserCommandHandler = _serviceProvider.GetRequiredService<SuspendUserCommandHandler>();
        UpdateUserRoleCommandHandler = _serviceProvider.GetRequiredService<UpdateUserRoleCommandHandler>();

        GetContactsBySearchQueryHandler = _serviceProvider.GetRequiredService<GetContactsBySearchQueryHandler>();
        GetContactsQueryHandler = _serviceProvider.GetRequiredService<GetContactsQueryHandler>();
        GetCreditCardsQueryHandler = _serviceProvider.GetRequiredService<GetCreditCardsQueryHandler>();
        GetProfileByIdQueryHandler = _serviceProvider.GetRequiredService<GetProfileByIdQueryHandler>();
        GetProfileQueryHandler = _serviceProvider.GetRequiredService<GetProfileQueryHandler>();
        GetSupportTicketsQueryHandler = _serviceProvider.GetRequiredService<GetSupportTicketsQueryHandler>();
        GetTicketsQueryHandler = _serviceProvider.GetRequiredService<GetTicketsQueryHandler>();
        GetTransactionsQueryHandler = _serviceProvider.GetRequiredService<GetTransactionsQueryHandler>();
        GetTransactionsByUserIdQueryHandler = _serviceProvider.GetRequiredService<GetTransactionsByUserIdQueryHandler>();
        GetTransactionsBySearchQueryHandler = _serviceProvider.GetRequiredService<GetTransactionsBySearchQueryHandler>();
        GetUsersBySearchQueryHandler = _serviceProvider.GetRequiredService<GetUsersBySearchQueryHandler>();
        GetUsersQueryHandler = _serviceProvider.GetRequiredService<GetUsersQueryHandler>();

        await DatabaseContextFixture.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => _serviceProvider?.DisposeAsync() ?? ValueTask.CompletedTask;
}
