using ErsatzTV.Core;
using ErsatzTV.Core.Trakt;

namespace ErsatzTV.Core.Interfaces.Trakt;

public interface ITraktApiClient
{
    Task<Either<BaseError, TraktCollectionInfo>> GetUserList(string user, string list);
    Task<Either<BaseError, List<TraktItemWithGuids>>> GetUserListItems(string user, string list);
}
