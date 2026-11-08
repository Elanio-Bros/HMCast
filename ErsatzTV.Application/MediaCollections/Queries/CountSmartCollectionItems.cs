namespace ErsatzTV.Application.MediaCollections;

public record CountSmartCollectionItems(string Query) : IRequest<int>;
