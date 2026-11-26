using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Repositories;

public interface IProgramScheduleRepository
{
    Task<List<ProgramSchedule>> GetAll(CancellationToken cancellationToken);

    Task<(int Count, List<ProgramSchedule> Items)> GetPaged(
        string query,
        int pageNum,
        int pageSize,
        CancellationToken cancellationToken);

    Task<Option<ProgramSchedule>> GetById(int id, CancellationToken cancellationToken);

    Task<Option<ProgramSchedule>> GetByIdWithItems(int id, CancellationToken cancellationToken);

    Task<Option<ProgramSchedule>> GetByIdWithItemsAndPlayouts(int id, CancellationToken cancellationToken);

    Task<List<ProgramScheduleItem>> GetItemsWithDetails(int programScheduleId, CancellationToken cancellationToken);

    Task<Option<ProgramScheduleItem>> GetItemWithCollectionsById(int itemId, CancellationToken cancellationToken);

    Task<bool> ExistsByName(string name, int? excludeId, CancellationToken cancellationToken);

    Task<List<string>> GetAllNames(CancellationToken cancellationToken);

    Task<int> Create(ProgramSchedule programSchedule, CancellationToken cancellationToken);

    Task Update(ProgramSchedule programSchedule, CancellationToken cancellationToken);

    Task Delete(int id, CancellationToken cancellationToken);

    Task<List<int>> GetPlayoutIdsByScheduleId(int programScheduleId, CancellationToken cancellationToken);

    Task AddItem(int programScheduleId, ProgramScheduleItem item, CancellationToken cancellationToken);

    Task ReplaceItems(
        int programScheduleId,
        List<ProgramScheduleItem> items,
        CancellationToken cancellationToken);
}
