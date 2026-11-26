using ErsatzTV.Application.Libraries;
using ErsatzTV.Core.Interfaces.Repositories;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace ErsatzTV.Controllers.Api;

[ApiController]
[EndpointGroupName("general")]
public class LibrariesController(ITelevisionRepository televisionRepository, IMediator mediator)
{
    [HttpGet("/api/libraries", Name = "GetLibraries")]
    [Tags("Libraries")]
    [EndpointSummary("Get configured libraries")]
    public async Task<ActionResult<List<LibraryViewModel>>> GetLibraries(CancellationToken cancellationToken) =>
        new OkObjectResult(await mediator.Send(new GetConfiguredLibraries(), cancellationToken));

    [HttpGet("/api/libraries/{id:int}/folders")]
    [Tags("Libraries")]
    [EndpointSummary("Get relative folders containing media in library")]
    public async Task<ActionResult<List<string>>> GetLibraryFolders(int id)
    {
        List<string> folders = await mediator.Send(new GetLibraryFolders(id));
        return new OkObjectResult(folders);
    }

    [HttpPost("/api/libraries/{id:int}/scan")]
    [Tags("Libraries")]
    [EndpointSummary("Scan library")]
    public async Task<IActionResult> ScanLibrary(int id) =>
        await mediator.Send(new QueueLibraryScanByLibraryId(id))
            ? new OkResult()
            : new NotFoundResult();

    [HttpPost("/api/libraries/{id:int}/scan-show")]
    [Tags("Libraries")]
    [EndpointSummary("Scan show")]
    public async Task<IActionResult> ScanShow(int id, [FromBody] ScanShowRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ShowTitle))
        {
            return new BadRequestObjectResult(new { error = "ShowTitle is required" });
        }

        string trimmedTitle = request.ShowTitle.Trim();
        Option<int> maybeShowId = await televisionRepository.GetShowIdByTitle(id, trimmedTitle);
        foreach (int showId in maybeShowId)
        {
            bool result = await mediator.Send(new QueueShowScanByLibraryId(id, showId, trimmedTitle, request.DeepScan));

            return result
                ? new OkResult()
                : new BadRequestObjectResult(new { error = "Unable to queue show scan. Library may not exist, may not support single show scanning, or may already be scanning." });
        }

        return new BadRequestObjectResult(
            new { error = $"Unable to locate show with title {request.ShowTitle} in library {id}" });
    }
}

public record ScanShowRequest(string ShowTitle, bool DeepScan = false);
