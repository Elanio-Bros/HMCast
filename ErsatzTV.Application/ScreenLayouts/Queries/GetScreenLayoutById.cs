using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Queries;

public record GetScreenLayoutById(int Id) : IRequest<Option<ScreenLayoutDetailViewModel>>;

public class GetScreenLayoutByIdHandler(IScreenLayoutRepository screenLayoutRepository)
    : IRequestHandler<GetScreenLayoutById, Option<ScreenLayoutDetailViewModel>>
{
    public async Task<Option<ScreenLayoutDetailViewModel>> Handle(
        GetScreenLayoutById request,
        CancellationToken cancellationToken)
    {
        Option<ScreenLayout> maybeLayout =
            await screenLayoutRepository.GetByIdWithDetails(request.Id, cancellationToken);

        return maybeLayout.Map(Mapper.ProjectToViewModel);
    }
}
