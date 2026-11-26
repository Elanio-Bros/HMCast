using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface IResolutionRepository
{
    Task<List<Resolution>> GetAll(CancellationToken cancellationToken);
    Task<Option<Resolution>> GetByName(string name, CancellationToken cancellationToken);
    Task<bool> Exists(int id, CancellationToken cancellationToken);
    Task<bool> Exists(int width, int height, CancellationToken cancellationToken);
    Task<Option<BaseError>> Create(Resolution resolution, CancellationToken cancellationToken);
    Task<Option<BaseError>> DeleteCustom(int resolutionId, CancellationToken cancellationToken);
}
