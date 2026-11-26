using System.IO.Abstractions;
using System.Threading.Channels;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.Repositories;
using ErsatzTV.Core.Interfaces.Search;
using Channel = ErsatzTV.Core.Domain.Channel;

namespace ErsatzTV.Application.Channels;

public class DeleteChannelHandler : IRequestHandler<DeleteChannel, Either<BaseError, Unit>>
{
    private readonly IChannelRepository _channelRepository;
    private readonly IFileSystem _fileSystem;
    private readonly ISearchTargets _searchTargets;
    private readonly ChannelWriter<IBackgroundServiceRequest> _workerChannel;

    public DeleteChannelHandler(
        ChannelWriter<IBackgroundServiceRequest> workerChannel,
        IChannelRepository channelRepository,
        IFileSystem fileSystem,
        ISearchTargets searchTargets)
    {
        _workerChannel = workerChannel;
        _channelRepository = channelRepository;
        _fileSystem = fileSystem;
        _searchTargets = searchTargets;
    }

    public async Task<Either<BaseError, Unit>> Handle(DeleteChannel request, CancellationToken cancellationToken)
    {
        Validation<BaseError, Channel> validation = await ChannelMustExist(request);
        return await validation.Apply(c => DoDeletion(c, cancellationToken));
    }

    private async Task<Unit> DoDeletion(Channel channel, CancellationToken cancellationToken)
    {
        await _channelRepository.Delete(channel.Id, cancellationToken);

        _searchTargets.SearchTargetsChanged();

        // delete channel data from channel guide cache
        string cacheFile = Path.Combine(FileSystemLayout.ChannelGuideCacheFolder, $"{channel.Number}.xml");
        if (_fileSystem.File.Exists(cacheFile))
        {
            File.Delete(cacheFile);
        }

        // refresh channel list to remove channel that has no playout
        await _workerChannel.WriteAsync(new RefreshChannelList(), cancellationToken);

        return Unit.Default;
    }

    private async Task<Validation<BaseError, Channel>> ChannelMustExist(DeleteChannel deleteChannel)
    {
        Option<Channel> maybeChannel = await _channelRepository.GetChannel(deleteChannel.ChannelId);
        return maybeChannel.ToValidation<BaseError>($"Channel {deleteChannel.ChannelId} does not exist.");
    }
}
