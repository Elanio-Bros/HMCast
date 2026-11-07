using ErsatzTV.Core;

namespace ErsatzTV.Application.MediaCollections;

public record CollectionItemOrder(int MediaItemId, int OrderIndex);

public record ReorderCollectionItems : IRequest<Either<BaseError, Unit>>
{
    public int CollectionId { get; init; }
    public IReadOnlyList<CollectionItemOrder> Items { get; init; }
    public IReadOnlyList<int> MediaItemIds => Items.OrderBy(i => i.OrderIndex).Select(i => i.MediaItemId).ToList();

    public ReorderCollectionItems(int collectionId, IReadOnlyList<int> mediaItemIds)
    {
        CollectionId = collectionId;
        Items = (mediaItemIds ?? Array.Empty<int>())
            .Select((id, index) => new CollectionItemOrder(id, index))
            .ToList();
    }

    public ReorderCollectionItems(int collectionId, IReadOnlyList<CollectionItemOrder> items)
    {
        CollectionId = collectionId;
        Items = items ?? Array.Empty<CollectionItemOrder>();
    }
}
