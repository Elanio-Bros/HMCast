using System.ComponentModel.DataAnnotations;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Extensions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace ErsatzTV.Controllers.Api;

[ApiController]
[EndpointGroupName("general")]
public class PlayoutController(IMediator mediator) : ControllerBase
{
    [HttpGet("/api/playouts", Name = "GetPlayouts")]
    [Tags("Playouts")]
    [EndpointSummary("Get paged playouts")]
    public async Task<ActionResult<PagedPlayoutsResponse>> GetPaged(
        [FromQuery] string query = "",
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        PagedPlayoutsViewModel result = await mediator.Send(
            new GetPagedPlayouts(query ?? string.Empty, pageNumber, pageSize),
            cancellationToken);

        List<PlayoutSummaryResponse> items = result.Page
            .Select(p => new PlayoutSummaryResponse(
                p.PlayoutId,
                p.ChannelId,
                p.ChannelName,
                p.ChannelNumber,
                p.ScheduleKind.ToString(),
                p.PlayoutMode.ToString(),
                p.ScheduleName,
                p.IsEnabled,
                p.CalendarMode.ToString(),
                p.DeliveryMode.ToString(),
                p.RuntimeStatus.ToString(),
                p.BuildStatus.ToString()))
            .ToList();

        return Ok(new PagedPlayoutsResponse(result.TotalCount, items));
    }

    [HttpGet("/api/playouts/{id:int}", Name = "GetPlayoutById")]
    [Tags("Playouts")]
    [EndpointSummary("Get playout by id")]
    public Task<IActionResult> GetById(int id, CancellationToken cancellationToken) =>
        mediator.Send(new GetPlayoutById(id), cancellationToken).ToActionResult();

    [HttpPut("/api/playouts/{id:int}/enabled", Name = "UpdatePlayoutEnabled")]
    [Tags("Playouts")]
    [EndpointSummary("Enable or disable playout")]
    public Task<IActionResult> UpdateEnabled(
        int id,
        [Required] [FromBody] UpdatePlayoutEnabledRequest request,
        CancellationToken cancellationToken) =>
        mediator.Send(new UpdatePlayoutEnabledStatus(id, request.IsEnabled), cancellationToken).ToActionResult();

    [HttpDelete("/api/playouts/{id:int}", Name = "DeletePlayout")]
    [Tags("Playouts")]
    [EndpointSummary("Delete playout")]
    public Task<IActionResult> Delete(int id, CancellationToken cancellationToken) =>
        mediator.Send(new DeletePlayout(id), cancellationToken).ToActionResult();

    public record UpdatePlayoutEnabledRequest(bool IsEnabled);

    public record PagedPlayoutsResponse(int TotalCount, List<PlayoutSummaryResponse> Items);

    public record PlayoutSummaryResponse(
        int PlayoutId,
        int ChannelId,
        string ChannelName,
        string ChannelNumber,
        string ScheduleKind,
        string PlayoutMode,
        string ScheduleName,
        bool IsEnabled,
        string CalendarMode,
        string DeliveryMode,
        string RuntimeStatus,
        string BuildStatus);
}
