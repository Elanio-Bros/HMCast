namespace ErsatzTV.Application.MediaCollections;

public record PagedExternalCollectionsViewModel(int TotalCount, List<ExternalCollectionViewModel> Page);
