namespace ErsatzTV.Core.Interfaces.Repositories;

public interface IPlayoutRepository
{
    Task<List<int>> GetAllPlayoutIdsOrderedByChannelNumber(CancellationToken cancellationToken);
}
