using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public sealed record ArtworkCacheInfo(
    int Id,
    string Path,
    ArtworkKind Kind,
    string SourcePath,
    string BlurHash43,
    string BlurHash54,
    string BlurHash64);

public interface IArtworkRepository
{
    Task<int> DeleteOrphanedActors(int? max, CancellationToken cancellationToken);
    Task<int> DeleteOrphanedArtwork(int? max, CancellationToken cancellationToken);
    Task<Option<Artwork>> GetArtwork(int id, CancellationToken cancellationToken);
    Task<List<ArtworkCacheInfo>> GetArtworkBatch(int lastId, int take, CancellationToken cancellationToken);
    Task<int> RepointArtworkPath(string stalePath, string newPath, CancellationToken cancellationToken);
}
