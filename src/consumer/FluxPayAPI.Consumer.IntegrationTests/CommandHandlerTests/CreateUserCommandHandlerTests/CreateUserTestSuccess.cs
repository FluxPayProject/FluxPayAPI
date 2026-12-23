using FluxPayAPI.Consumer.IntegrationTests.Helpers;
using FluxPayAPI.Consumer.BusinessLogic.CommandHandlers;
using FluxPayAPI.Consumer.Domain.Constants;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FluxPayAPI.Consumer.IntegrationTests.CommandHandlerTests.CreateUserCommandHandlerTests;

public class CreateUserTestSuccess(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task TestSuccess()
    {
        var createUserCommand = CreateUserCommandHelper.CreateUserDimaCommand();
        await Fixture.CreateUserCommandHandler.HandleAsync(createUserCommand);

        var user = await Fixture.DatabaseContextFixture.UserEntities.FirstOrDefaultAsync(x => x.Id == createUserCommand.UserId, TestContext.Current.CancellationToken);
        user.Id.Should().Be(createUserCommand.UserId);
        user.Email.Should().Be(createUserCommand.Email);
        user.UserRole.Should().Be(createUserCommand.UserRole);
        user.UserStatus.Should().Be(createUserCommand.UserStatus);
        var wallet = await Fixture.DatabaseContextFixture.WalletEntities.FindAsync([user.WalletId], TestContext.Current.CancellationToken);
        wallet.Balance.Should().Be(0);
    }

    [Fact]
    public async Task TestNewUserSeedBalance()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            [AppSettingsConstants.NewUserSeedBalance] = "100"
        }).Build();
        var context = Fixture.DatabaseContextFixture;
        var handler = new CreateUserCommandHandler(context, configuration);
        var command = CreateUserCommandHelper.CreateUserAliceCommand();

        await handler.HandleAsync(command);

        var user = await context.UserEntities.Include(x => x.Wallet)
            .SingleAsync(x => x.Id == command.UserId, TestContext.Current.CancellationToken);
        user.Wallet.Balance.Should().Be(100);

        user.Wallet.UpdateBalance(75);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        await handler.HandleAsync(command);

        await context.Entry(user.Wallet).ReloadAsync(TestContext.Current.CancellationToken);
        user.Wallet.Balance.Should().Be(75);
    }
}
