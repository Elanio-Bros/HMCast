using System;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;

namespace ErsatzTV.Application.Commercials;

public record CreateCommercialPreset(
    string Name,
    CommercialKind Kind,
    int? CollectionId,
    int? MediaItemId,
    TimeSpan? TargetDuration,
    int? PadSeconds,
    bool StrictDuration,
    PlaybackOrder PlaybackOrder) : IRequest<Either<BaseError, CommercialPresetViewModel>>;

public class CreateCommercialPresetHandler(ICommercialPresetRepository commercialPresetRepository)
    : IRequestHandler<CreateCommercialPreset, Either<BaseError, CommercialPresetViewModel>>
{
    public async Task<Either<BaseError, CommercialPresetViewModel>> Handle(
        CreateCommercialPreset request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BaseError.New("O nome do comercial/vinheta é obrigatório.");
        }

        if (!request.CollectionId.HasValue && !request.MediaItemId.HasValue)
        {
            return BaseError.New("Selecione uma coleção ou uma mídia específica.");
        }

        var preset = new CommercialPreset
        {
            Name = request.Name.Trim(),
            Kind = request.Kind,
            CollectionId = request.CollectionId,
            MediaItemId = request.MediaItemId,
            TargetDuration = request.TargetDuration,
            PadSeconds = request.PadSeconds,
            StrictDuration = request.StrictDuration,
            PlaybackOrder = request.PlaybackOrder
        };

        await commercialPresetRepository.Create(preset, cancellationToken);

        string collectionName = null;
        if (preset.CollectionId.HasValue)
        {
            collectionName = await commercialPresetRepository.GetCollectionName(
                preset.CollectionId.Value,
                cancellationToken);
        }

        string mediaItemTitle = null;
        if (preset.MediaItemId.HasValue)
        {
            mediaItemTitle = await commercialPresetRepository.GetMediaItemTitle(
                preset.MediaItemId.Value,
                cancellationToken);
        }

        return new CommercialPresetViewModel(
            preset.Id,
            preset.Name,
            preset.Kind,
            preset.CollectionId,
            collectionName,
            preset.MediaItemId,
            mediaItemTitle,
            preset.TargetDuration,
            preset.PadSeconds,
            preset.StrictDuration,
            preset.PlaybackOrder);
    }
}
