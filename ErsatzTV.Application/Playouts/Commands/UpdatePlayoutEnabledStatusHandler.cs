using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Streaming;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.FFmpeg;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Streaming;
using ErsatzTV.Core.Notifications;
using ErsatzTV.Core.Scheduling;
using LanguageExt;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Playouts;

public class UpdatePlayoutEnabledStatusHandler(
    IPlayoutRepository playoutRepository,
    IChannelRepository channelRepository,
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IFFmpegSegmenterService ffmpegSegmenterService = null,
    IMediator mediator = null,
    IChannelStreamingReevaluator channelStreamingReevaluator = null)
    : IRequestHandler<UpdatePlayoutEnabledStatus, Either<BaseError, Unit>>,
      IRequestHandler<TogglePlayoutEnabled, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(
        UpdatePlayoutEnabledStatus request,
        CancellationToken cancellationToken)
    {
        Option<Playout> maybePlayout =
            await playoutRepository.GetByIdForUpdateEnabledStatus(request.PlayoutId, cancellationToken);

        if (maybePlayout.IsNone)
        {
            return BaseError.New($"Playout with ID {request.PlayoutId} not found.");
        }

        Playout playout = (Playout)maybePlayout;

        string channelNumber = playout.Channel?.Number;
        if (string.IsNullOrWhiteSpace(channelNumber))
        {
            Option<Channel> maybeChannel = await channelRepository.GetChannel(playout.ChannelId);
            foreach (Channel ch in maybeChannel)
            {
                channelNumber = ch.Number;
            }
        }

        if (request.IsEnabled)
        {
            List<Playout> otherActivePlayouts = await playoutRepository.GetActivePlayoutsByChannelId(
                playout.ChannelId,
                playout.Id,
                cancellationToken);

            playout.IsEnabled = true;
            Option<PlayoutCollisionResult> collision = PlayoutCollision.Find(playout, otherActivePlayouts);
            if (collision.IsSome)
            {
                playout.IsEnabled = false;
                PlayoutCollisionResult conflict = (PlayoutCollisionResult)collision;
                return BaseError.New($"Conflito de agendamento: o playout colide com '{PlayoutCollision.GetPlayoutName(conflict.ConflictingPlayout)}' no canal.");
            }
        }

        playout.IsEnabled = request.IsEnabled;
        await playoutRepository.UpdateIsEnabled(playout.Id, request.IsEnabled, cancellationToken);

        List<string> mirrorNumbers = [];
        if (!string.IsNullOrWhiteSpace(channelNumber))
        {
            // Reavaliar canais espelho caso existam
            mirrorNumbers = await channelRepository.GetMirrorChannelNumbers(playout.ChannelId, cancellationToken);

            IChannelStreamingReevaluator reevaluator = channelStreamingReevaluator ??
                (ffmpegSegmenterService != null
                    ? new ChannelStreamingReevaluator(
                        channelRepository,
                        playoutRepository,
                        ffmpegSegmenterService,
                        NullLogger<ChannelStreamingReevaluator>.Instance)
                    : null);

            if (reevaluator != null)
            {
                await reevaluator.ReevaluateChannelIfNeeded(channelNumber, cancellationToken);
                foreach (string mirrorNumber in mirrorNumbers)
                {
                    await reevaluator.ReevaluateChannelIfNeeded(mirrorNumber, cancellationToken);
                }
            }
        }

        // 2. Notificar a UI (Playouts e Timeline do canal) sem F5
        if (mediator != null)
        {
            await mediator.Publish(new PlayoutUpdatedNotification(playout.Id, false), cancellationToken);
        }

        if (playout.IsEnabled)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playout.Id, PlayoutBuildMode.Refresh), cancellationToken);
        }

        // Reconstruir os outros playouts do mesmo canal (janelas efetivas mudam, T11.7)
        List<int> siblingIds = await playoutRepository.GetEnabledSiblingPlayoutIds(
            playout.ChannelId,
            playout.Id,
            cancellationToken);

        foreach (int siblingId in siblingIds)
        {
            await workerChannel.WriteAsync(new BuildPlayout(siblingId, PlayoutBuildMode.Refresh), cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(channelNumber))
        {
            await workerChannel.WriteAsync(new SyncNextPlayout(channelNumber), cancellationToken);
            foreach (string mirrorNumber in mirrorNumbers)
            {
                await workerChannel.WriteAsync(new SyncNextPlayout(mirrorNumber), cancellationToken);
            }
        }

        await workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return Unit.Default;
    }

    public Task<Either<BaseError, Unit>> Handle(
        TogglePlayoutEnabled request,
        CancellationToken cancellationToken) =>
        Handle(new UpdatePlayoutEnabledStatus(request.PlayoutId, request.IsEnabled), cancellationToken);
}
