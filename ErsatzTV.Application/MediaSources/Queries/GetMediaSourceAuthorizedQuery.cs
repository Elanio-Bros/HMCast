using ErsatzTV.Core.Interfaces.Emby;
using ErsatzTV.Core.Interfaces.Jellyfin;
using ErsatzTV.Core.Interfaces.Plex;

namespace ErsatzTV.Application.MediaSources;

public enum MediaSourceAuthKind
{
    Emby = 0,
    Jellyfin = 1,
    Plex = 2
}

public record GetMediaSourceAuthorizedQuery(MediaSourceAuthKind Kind) : IRequest<bool>;

public class GetMediaSourceAuthorizedQueryHandler(
    IEmbySecretStore embySecretStore,
    IJellyfinSecretStore jellyfinSecretStore,
    IPlexSecretStore plexSecretStore)
    : IRequestHandler<GetMediaSourceAuthorizedQuery, bool>
{
    public async Task<bool> Handle(
        GetMediaSourceAuthorizedQuery request,
        CancellationToken cancellationToken)
    {
        return request.Kind switch
        {
            MediaSourceAuthKind.Emby => await embySecretStore.ReadSecrets()
                .Map(secrets => !string.IsNullOrWhiteSpace(secrets.Address) && !string.IsNullOrWhiteSpace(secrets.ApiKey)),
            MediaSourceAuthKind.Jellyfin => await jellyfinSecretStore.ReadSecrets()
                .Map(secrets => !string.IsNullOrWhiteSpace(secrets.Address) && !string.IsNullOrWhiteSpace(secrets.ApiKey)),
            MediaSourceAuthKind.Plex => await plexSecretStore.GetUserAuthTokens()
                .Map(list => Optional(list).Flatten().Any()),
            _ => false
        };
    }
}
