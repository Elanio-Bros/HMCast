using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface ICommercialPresetRepository
{
    Task<List<CommercialPreset>> GetAll(CancellationToken cancellationToken);
    Task<CommercialPreset> Create(CommercialPreset preset, CancellationToken cancellationToken);
    Task<Option<CommercialPreset>> Update(CommercialPreset preset, CancellationToken cancellationToken);
    Task Delete(int id, CancellationToken cancellationToken);
    Task<string> GetCollectionName(int collectionId, CancellationToken cancellationToken);
    Task<string> GetMediaItemTitle(int mediaItemId, CancellationToken cancellationToken);
    Task<Dictionary<int, string>> GetMediaItemTitles(IEnumerable<int> mediaItemIds, CancellationToken cancellationToken);
    Task<List<(int MediaItemId, string Title)>> SearchMediaItems(string query, CancellationToken cancellationToken);
}
