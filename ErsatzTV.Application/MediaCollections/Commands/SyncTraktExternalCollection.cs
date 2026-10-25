using ErsatzTV.Core;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.MediaCollections;

public record SyncTraktExternalCollection(
    string TraktUrl,
    string User = null,
    string List = null,
    int SyncFrequencyHours = 24,
    bool AutoSync = true) : IRequest<Either<BaseError, ExternalCollection>>
{
    public static SyncTraktExternalCollection FromUrl(string url, int syncFrequencyHours = 24, bool autoSync = true) =>
        new(url, null, null, syncFrequencyHours, autoSync);

    public static SyncTraktExternalCollection FromUserAndList(string user, string list, int syncFrequencyHours = 24, bool autoSync = true) =>
        new(null, user, list, syncFrequencyHours, autoSync);
}
