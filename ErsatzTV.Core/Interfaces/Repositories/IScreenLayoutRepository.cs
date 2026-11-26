using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public sealed record ScreenLayoutSummary(int Id, string Name, string AspectRatio);

public sealed record ScreenLayoutMediaAssetSource(
    int Id,
    string Title,
    string Path,
    int? Year = null,
    string ShowTitle = null,
    int? SeasonNumber = null,
    int? EpisodeNumber = null);

public interface IScreenLayoutRepository
{
    Task<List<ScreenLayoutSummary>> GetAllSummaries(CancellationToken cancellationToken);
    Task<Option<ScreenLayout>> GetByIdWithDetails(int id, CancellationToken cancellationToken);
    Task<List<ScreenLayout>> GetAllWithDetails(CancellationToken cancellationToken);
    Task Delete(int id, CancellationToken cancellationToken);
    Task<Option<ScreenLayout>> Save(
        int id,
        string name,
        string aspectRatio,
        List<ScreenLayoutElement> elements,
        List<(ScreenLayoutRule Rule, int SourceElementId)> rules,
        CancellationToken cancellationToken);
    Task UpdateElementContentPaths(Dictionary<int, string> contentPaths, CancellationToken cancellationToken);
    Task<List<ScreenLayoutMediaAssetSource>> GetImageAssets(CancellationToken cancellationToken);
    Task<List<ScreenLayoutMediaAssetSource>> GetOtherVideoAssets(CancellationToken cancellationToken);
    Task<List<ScreenLayoutMediaAssetSource>> GetMovieAssets(CancellationToken cancellationToken);
    Task<List<ScreenLayoutMediaAssetSource>> GetEpisodeAssets(CancellationToken cancellationToken);
}
