using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Search;

public class QuerySearchTargetsHandler(ISearchRepository searchRepository)
    : IRequestHandler<QuerySearchTargets, List<SearchTargetViewModel>>
{
    public async Task<List<SearchTargetViewModel>> Handle(
        QuerySearchTargets request,
        CancellationToken cancellationToken)
    {
        var result = new List<SearchTargetViewModel>();

        List<Channel> channelsList = await searchRepository.GetAllChannels(cancellationToken);
        result.AddRange(channelsList.Map(c => new SearchTargetViewModel(c.Id, c.Name, SearchTargetKind.Channel)));

        List<FFmpegProfile> profilesList = await searchRepository.GetAllFFmpegProfiles(cancellationToken);
        result.AddRange(profilesList.Map(f => new SearchTargetViewModel(f.Id, f.Name, SearchTargetKind.FFmpegProfile)));

        List<Collection> collectionsList = await searchRepository.GetAllCollections(cancellationToken);
        result.AddRange(collectionsList.Map(c => new SearchTargetViewModel(c.Id, c.Name, SearchTargetKind.Collection)));

        List<SmartCollection> smartCollectionsList = await searchRepository.GetAllSmartCollections(cancellationToken);
        result.AddRange(smartCollectionsList.Map(sc => new SmartCollectionSearchTargetViewModel(sc.Id, sc.Name, sc.Query)));

        List<(int Id, string Name)> schedules = await searchRepository.GetProgramScheduleIdsAndNames(cancellationToken);

        result.AddRange(
            schedules.SelectMany(s => new[]
            {
                new SearchTargetViewModel(s.Id, s.Name, SearchTargetKind.Schedule),
                new SearchTargetViewModel(s.Id, s.Name, SearchTargetKind.ScheduleItems)
            }));

        return result;
    }
}
