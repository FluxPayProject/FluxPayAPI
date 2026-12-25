using FluxPayAPI.Shared.Application.Logging;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using FluxPayAPI.Sender.BusinessLogic.CommandHandlers;
using FluxPayAPI.Shared.Application.Proto;
using FluxPayAPI.Shared.DTO.Enums;
using Grpc.Core;
using Prometheus;

namespace FluxPayAPI.Sender.BusinessLogic.GrpcServices;

public class UserGrpcService : User.UserBase
{
    private static readonly Histogram CreateUserDuration = Metrics.CreateHistogram(
        "fluxpay_grpc_create_user_duration_seconds",
        "Sender CreateUser call duration by application outcome.",
        new HistogramConfiguration
        {
            LabelNames = ["outcome"],
            Buckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.2, 0.5, 1, 2.5, 5, 10]
        });

    private readonly ILogger<UserGrpcService> _logger;
    private readonly CreateUserCommandHandler _createUserCommandHandler;

    public UserGrpcService(CreateUserCommandHandler createUserCommandHandler, ILogger<UserGrpcService> logger)
    {
        _logger = logger;
        _createUserCommandHandler = createUserCommandHandler;
    }

    public override async Task<CreateUserReply> CreateUser(CreateUserRequest request, ServerCallContext context)
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = "failure";
        try
        {
            var command = new CreateUserCommand(
                request.UserId, 
                request.Email,
                (UserRole)request.UserRole, 
                (UserStatus)request.UserStatus);
            
            await _createUserCommandHandler.HandleAsync(command);

            outcome = "success";
            _logger.LogInformation(LogEvent.CreateUserCompleted.ToEventId(), "CreateUser returned {Outcome}", outcome);
            return new CreateUserReply { IsSuccess = true };
        }
        catch (Exception exception)
        {
            _logger.LogError(LogEvent.CreateUserFailed.ToEventId(),
                "CreateUser returned {Outcome} with {ErrorType}", outcome, exception.GetType().Name);
            return new CreateUserReply { IsSuccess = false };
        }
        finally
        {
            Activity.Current?.SetFluxPayOutcome(outcome == "success");
            CreateUserDuration.WithLabels(outcome).Observe(Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
    }
}
