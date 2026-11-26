using System.Reflection;
using System.Text.RegularExpressions;
using ErsatzTV.Core;
using ErsatzTV.Core.Interfaces.GitHub;
using Microsoft.Extensions.Caching.Memory;

namespace ErsatzTV.Application.Health;

public record SystemHealthStatusViewModel(bool IsDatabaseReady, bool IsSearchIndexReady, string ReleaseNotes);

public record GetSystemHealthStatusQuery : IRequest<SystemHealthStatusViewModel>;

public class GetSystemHealthStatusQueryHandler(
    SystemStartup systemStartup,
    IMemoryCache memoryCache,
    IGitHubApiClient gitHubApiClient)
    : IRequestHandler<GetSystemHealthStatusQuery, SystemHealthStatusViewModel>
{
    private const string ReleaseNotesCacheKey = "Index.ReleaseNotesHtml";

    public async Task<SystemHealthStatusViewModel> Handle(
        GetSystemHealthStatusQuery request,
        CancellationToken cancellationToken)
    {
        if (!systemStartup.IsDatabaseReady || !systemStartup.IsSearchIndexReady)
        {
            return new SystemHealthStatusViewModel(
                systemStartup.IsDatabaseReady,
                systemStartup.IsSearchIndexReady,
                null);
        }

        if (memoryCache.TryGetValue(ReleaseNotesCacheKey, out string cachedNotes))
        {
            return new SystemHealthStatusViewModel(true, true, cachedNotes);
        }

        string releaseNotes = null;
        try
        {
            var assembly = Assembly.GetEntryAssembly();
            string version = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (version != null)
            {
                Either<BaseError, string> maybeNotes;

                Match developBuild = Regex.Match(version, @"^v?(\d+\.\d+\.\d+)-([0-9a-f]{8})-");
                if (developBuild.Success)
                {
                    string developTag = $"v{developBuild.Groups[1].Value}-{developBuild.Groups[2].Value}-develop";
                    maybeNotes = await gitHubApiClient.GetDevelopReleaseNotes(developTag, cancellationToken);
                }
                else if (version != "develop")
                {
                    string gitHubVersion = version.Split("-").Head();
                    if (!gitHubVersion.StartsWith('v'))
                    {
                        gitHubVersion = $"v{gitHubVersion}";
                    }

                    maybeNotes = await gitHubApiClient.GetReleaseNotes(gitHubVersion, cancellationToken);
                }
                else
                {
                    maybeNotes = await gitHubApiClient.GetLatestReleaseNotes(cancellationToken);
                }

                foreach (string notes in maybeNotes.RightToSeq())
                {
                    releaseNotes = notes;
                }
            }

            if (releaseNotes != null)
            {
                memoryCache.Set(ReleaseNotesCacheKey, releaseNotes);
            }
        }
        catch (Exception)
        {
            // ignore release notes fetch failures
        }

        return new SystemHealthStatusViewModel(true, true, releaseNotes);
    }
}
