using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.MediaCollections;

public record ExternalCollectionViewModel(
    int Id,
    string Name,
    string Description,
    ExternalCollectionProvider Provider,
    string ExternalId,
    string Url,
    bool AutoSync,
    int SyncFrequencyHours,
    DateTimeOffset? LastSync,
    string LastSyncResult,
    int ItemCount,
    int? CollectionId);
