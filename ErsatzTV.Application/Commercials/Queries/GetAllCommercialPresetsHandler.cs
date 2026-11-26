using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Commercials;

public class GetAllCommercialPresetsHandler(ICommercialPresetRepository commercialPresetRepository)
    : IRequestHandler<GetAllCommercialPresets, List<CommercialPresetViewModel>>
{
    public async Task<List<CommercialPresetViewModel>> Handle(
        GetAllCommercialPresets request,
        CancellationToken cancellationToken)
    {
        List<CommercialPreset> presets = await commercialPresetRepository.GetAll(cancellationToken);

        var mediaItemIds = presets
            .Where(p => p.MediaItemId.HasValue)
            .Select(p => p.MediaItemId.Value)
            .Distinct();

        Dictionary<int, string> titleMap = await commercialPresetRepository.GetMediaItemTitles(
            mediaItemIds,
            cancellationToken);

        return presets.Select(p => new CommercialPresetViewModel(
            p.Id,
            p.Name,
            p.Kind,
            p.CollectionId,
            p.Collection?.Name,
            p.MediaItemId,
            p.MediaItemId.HasValue && titleMap.TryGetValue(p.MediaItemId.Value, out var title)
                ? title
                : p.MediaItemId?.ToString(CultureInfo.InvariantCulture),
            p.TargetDuration,
            p.PadSeconds,
            p.StrictDuration,
            p.PlaybackOrder)).ToList();
    }
}
