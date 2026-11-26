using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface IFFmpegProfileRepository
{
    Task<FFmpegProfile> Copy(int ffmpegProfileId, string name);
    Task<List<FFmpegProfile>> GetAll(CancellationToken cancellationToken);
    Task<Option<FFmpegProfile>> GetById(int id, CancellationToken cancellationToken);
    Task<bool> Exists(int id, CancellationToken cancellationToken);
    Task<bool> ExistsByName(string name, int? excludeId, CancellationToken cancellationToken);
    Task<int> Create(FFmpegProfile ffmpegProfile, CancellationToken cancellationToken);
    Task Update(FFmpegProfile ffmpegProfile, CancellationToken cancellationToken);
    Task Delete(int id, CancellationToken cancellationToken);
}
