using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.MediaCollections;

public class AddItemsToPlaylistHandler(
    IMediaCollectionRepository mediaCollectionRepository,
    IMovieRepository movieRepository,
    ITelevisionRepository televisionRepository) : IRequestHandler<AddItemsToPlaylist, Either<BaseError, Unit>>
{
    public async Task<Either<BaseError, Unit>> Handle(AddItemsToPlaylist request, CancellationToken cancellationToken)
    {
        Validation<BaseError, Unit> validation = await Validate(request);
        if (validation.IsFail)
        {
            return validation.FailToSeq().Head();
        }

        var allItems = new Dictionary<CollectionType, List<int>>
        {
            { CollectionType.Movie, request.MovieIds },
            { CollectionType.TelevisionShow, request.ShowIds },
            { CollectionType.TelevisionSeason, request.SeasonIds },
            { CollectionType.Episode, request.EpisodeIds },
            { CollectionType.Artist, request.ArtistIds },
            { CollectionType.MusicVideo, request.MusicVideoIds },
            { CollectionType.OtherVideo, request.OtherVideoIds },
            { CollectionType.Song, request.SongIds },
            { CollectionType.Image, request.ImageIds }
        };

        return await mediaCollectionRepository.AddItemsToPlaylist(request.PlaylistId, allItems, cancellationToken);
    }

    private async Task<Validation<BaseError, Unit>> Validate(AddItemsToPlaylist request) =>
        (await ValidateMovies(request),
            await ValidateShows(request),
            await ValidateSeasons(request),
            await ValidateEpisodes(request))
        .Apply((_, _, _, _) => Unit.Default);

    private Task<Validation<BaseError, Unit>> ValidateMovies(AddItemsToPlaylist request) =>
        movieRepository.AllMoviesExist(request.MovieIds)
            .Map(Optional)
            .Filter(v => v == true)
            .MapT(_ => Unit.Default)
            .Map(v => v.ToValidation<BaseError>("Movie does not exist"));

    private Task<Validation<BaseError, Unit>> ValidateShows(AddItemsToPlaylist request) =>
        televisionRepository.AllShowsExist(request.ShowIds)
            .Map(Optional)
            .Filter(v => v == true)
            .MapT(_ => Unit.Default)
            .Map(v => v.ToValidation<BaseError>("Show does not exist"));

    private Task<Validation<BaseError, Unit>> ValidateSeasons(AddItemsToPlaylist request) =>
        televisionRepository.AllSeasonsExist(request.SeasonIds)
            .Map(Optional)
            .Filter(v => v == true)
            .MapT(_ => Unit.Default)
            .Map(v => v.ToValidation<BaseError>("Season does not exist"));

    private Task<Validation<BaseError, Unit>> ValidateEpisodes(AddItemsToPlaylist request) =>
        televisionRepository.AllEpisodesExist(request.EpisodeIds)
            .Map(Optional)
            .Filter(v => v == true)
            .MapT(_ => Unit.Default)
            .Map(v => v.ToValidation<BaseError>("Episode does not exist"));
}
