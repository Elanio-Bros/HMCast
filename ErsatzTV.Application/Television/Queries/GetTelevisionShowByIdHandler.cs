using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Metadata;
using ErsatzTV.Core.Interfaces.Repositories;
using static ErsatzTV.Application.Television.Mapper;

namespace ErsatzTV.Application.Television;

public class GetTelevisionShowByIdHandler(
    ITelevisionRepository televisionRepository,
    ISearchRepository searchRepository,
    ILanguageCodeService languageCodeService,
    IMediaSourceRepository mediaSourceRepository)
    : IRequestHandler<GetTelevisionShowById, Option<TelevisionShowViewModel>>
{
    public async Task<Option<TelevisionShowViewModel>> Handle(
        GetTelevisionShowById request,
        CancellationToken cancellationToken)
    {
        Option<Show> maybeShow = await televisionRepository.GetShow(request.Id, cancellationToken);

        foreach (Show show in maybeShow)
        {
            Option<JellyfinMediaSource> maybeJellyfin = await mediaSourceRepository.GetAllJellyfin(cancellationToken)
                .Map(list => list.HeadOrNone());

            Option<EmbyMediaSource> maybeEmby = await mediaSourceRepository.GetAllEmby(cancellationToken)
                .Map(list => list.HeadOrNone());

            List<string> mediaCodes = await searchRepository.GetLanguagesForShow(show);
            List<string> languageCodes = languageCodeService.GetAllLanguageCodes(mediaCodes);
            return ProjectToViewModel(show, languageCodes, maybeJellyfin, maybeEmby);
        }

        return Option<TelevisionShowViewModel>.None;
    }
}
