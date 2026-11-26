using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Locking;

namespace ErsatzTV.Application.Plex;

public record SignOutOfPlexWithLockCommand : IRequest<bool>;

public class SignOutOfPlexWithLockCommandHandler(IEntityLocker entityLocker, IMediator mediator)
    : IRequestHandler<SignOutOfPlexWithLockCommand, bool>
{
    public async Task<bool> Handle(SignOutOfPlexWithLockCommand request, CancellationToken cancellationToken)
    {
        if (!entityLocker.LockPlex())
        {
            return false;
        }

        await mediator.Send(new SignOutOfPlex(), cancellationToken);
        return true;
    }
}

public record StartPlexAuthWithLockCommand(bool ForceNewCredentials) : IRequest<Either<BaseError, string>>;

public class StartPlexAuthWithLockCommandHandler(IEntityLocker entityLocker, IMediator mediator)
    : IRequestHandler<StartPlexAuthWithLockCommand, Either<BaseError, string>>
{
    public async Task<Either<BaseError, string>> Handle(
        StartPlexAuthWithLockCommand request,
        CancellationToken cancellationToken)
    {
        if (!entityLocker.LockPlex())
        {
            return BaseError.New("Plex is already locked");
        }

        Either<BaseError, string> result = await mediator.Send(
            new StartPlexPinFlow(request.ForceNewCredentials),
            cancellationToken);

        if (result.IsLeft)
        {
            entityLocker.UnlockPlex();
        }

        return result;
    }
}
