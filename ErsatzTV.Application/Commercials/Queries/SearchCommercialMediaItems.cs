using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Application.MediaItems;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Commercials;

public record SearchCommercialMediaItems(string Query) : IRequest<List<NamedMediaItemViewModel>>;

public class SearchCommercialMediaItemsHandler(ICommercialPresetRepository commercialPresetRepository)
    : IRequestHandler<SearchCommercialMediaItems, List<NamedMediaItemViewModel>>
{
    public async Task<List<NamedMediaItemViewModel>> Handle(
        SearchCommercialMediaItems request,
        CancellationToken cancellationToken)
    {
        string query = request.Query?.Trim() ?? string.Empty;
        List<(int MediaItemId, string Title)> items =
            await commercialPresetRepository.SearchMediaItems(query, cancellationToken);
        return items.Select(x => new NamedMediaItemViewModel(x.MediaItemId, x.Title)).ToList();
    }
}
