using FluxPayAPI.Shared.Application.Logging;
using Microsoft.Extensions.Logging;
using FluxPayAPI.Sender.Domain.Entities;
using FluxPayAPI.Sender.Persistence;
using FluxPayAPI.Shared.Application.Abstractions;
using FluxPayAPI.Shared.DTO.Abstractions;
using FluxPayAPI.Shared.DTO.Responses;
using FluxPayAPI.Shared.DTO.Responses.Errors;
using MassTransit;

namespace FluxPayAPI.Sender.BusinessLogic.CommandHandlers;

public class CreateUserCommandHandler : ICommandHandler<CreateUserCommand, UserCreatedEvent>
{
    private readonly ILogger<CreateUserCommandHandler> _logger;
    private readonly DatabaseContext _context;
    private readonly IPublishEndpoint _client;

    public CreateUserCommandHandler(DatabaseContext context, IPublishEndpoint client, ILogger<CreateUserCommandHandler> logger)
    {
        _logger = logger;
        _context = context;
        _client = client;
    }

    public async Task<IResult<UserCreatedEvent, Error>> HandleAsync(CreateUserCommand command)
    {
        var userCreatedEvent = new UserCreatedEvent(
            command.UserId,
            command.Email,
            command.UserRole, 
            command.UserStatus);
            
        _context.UserCreatedEvents.Add(userCreatedEvent);
        var messageId = NewId.NextGuid();
        await _client.Publish(userCreatedEvent.CreateEventMessage(), context => context.MessageId = messageId);
        await _context.SaveChangesAsync();
        _logger.LogInformation(LogEvent.OutboxCommitted.ToEventId(),
            "UserCreated outbox transaction for {MessageId} returned {Outcome}", messageId, "success");
        
        return new Result<UserCreatedEvent>(userCreatedEvent);
    }
}