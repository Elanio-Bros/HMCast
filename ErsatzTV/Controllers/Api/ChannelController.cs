using System.ComponentModel.DataAnnotations;
using System.Threading.Channels;
using ErsatzTV.Application;
using ErsatzTV.Application.Channels;
using ErsatzTV.Application.Playouts;
using ErsatzTV.Core;
using ErsatzTV.Core.Api.Channels;
using ErsatzTV.Core.Scheduling;
using ErsatzTV.Extensions;
using ErsatzTV.Filters;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace ErsatzTV.Controllers.Api;

[ApiController]
public class ChannelController(
    ChannelWriter<IBackgroundServiceRequest> workerChannel,
    IMediator mediator)
{
    [HttpGet("/api/channels")]
    [Tags("Channels")]
    [EndpointSummary("Get all channels")]
    [EndpointGroupName("general")]
    public async Task<List<ChannelResponseModel>> GetAll() => await mediator.Send(new GetAllChannelsForApi());

    [HttpGet("/api/channels/{id:int}", Name = "GetChannelById")]
    [Tags("Channels")]
    [EndpointSummary("Get channel by id")]
    [EndpointGroupName("general")]
    public Task<IActionResult> GetById(int id, CancellationToken cancellationToken) =>
        mediator.Send(new GetChannelById(id), cancellationToken).ToActionResult();

    [HttpPost("/api/channels", Name = "CreateChannel")]
    [Tags("Channels")]
    [EndpointSummary("Create channel")]
    [EndpointGroupName("general")]
    public Task<IActionResult> Create(
        [Required] [FromBody] CreateChannel request,
        CancellationToken cancellationToken) =>
        mediator.Send(request, cancellationToken).ToActionResult();

    [HttpPut("/api/channels", Name = "UpdateChannel")]
    [Tags("Channels")]
    [EndpointSummary("Update channel")]
    [EndpointGroupName("general")]
    public Task<IActionResult> Update(
        [Required] [FromBody] UpdateChannel request,
        CancellationToken cancellationToken) =>
        mediator.Send(request, cancellationToken).ToActionResult();

    [HttpDelete("/api/channels/{id:int}", Name = "DeleteChannel")]
    [Tags("Channels")]
    [EndpointSummary("Delete channel")]
    [EndpointGroupName("general")]
    public Task<IActionResult> Delete(int id, CancellationToken cancellationToken) =>
        mediator.Send(new DeleteChannel(id), cancellationToken).ToActionResult();

    [HttpGet("/api/channels/{channelId:int}/timeline")]
    [Tags("Channels")]
    [EndpointSummary("Get unified channel timeline")]
    [EndpointGroupName("general")]
    public async Task<PagedChannelTimelineViewModel> GetTimeline(
        int channelId,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 100)
    {
        DateTimeOffset fromTime = from ?? DateTimeOffset.Now;
        DateTimeOffset toTime = to ?? fromTime.AddDays(3);
        return await mediator.Send(new GetChannelTimeline(channelId, fromTime, toTime, pageNumber, pageSize));
    }

    [HttpPost("/api/channels/{channelNumber}/playout/reset")]
    [Tags("Channels")]
    [EndpointSummary("Reset channel playout")]
    [EndpointGroupName("general")]
    public async Task<IActionResult> ResetPlayout(string channelNumber)
    {
        Option<int> maybePlayoutId = await mediator.Send(new GetPlayoutIdByChannelNumber(channelNumber));
        foreach (int playoutId in maybePlayoutId)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Reset));
            return new OkResult();
        }

        return new NotFoundResult();
    }

    [HttpPost("/api/channels/{channelNumber}/playout/refresh")]
    [Tags("Channels")]
    [EndpointSummary("Refresh channel playout")]
    [EndpointGroupName("general")]
    public async Task<IActionResult> RefreshPlayout(string channelNumber)
    {
        Option<int> maybePlayoutId = await mediator.Send(new GetPlayoutIdByChannelNumber(channelNumber));
        foreach (int playoutId in maybePlayoutId)
        {
            await workerChannel.WriteAsync(new BuildPlayout(playoutId, PlayoutBuildMode.Refresh));
            return new OkResult();
        }

        return new NotFoundResult();
    }

    [HttpPost("/api/channels/{channelNumber}/playout/future/toggle")]
    [Tags("Channels")]
    [EndpointSummary("Create or toggle a future playout for channel")]
    [EndpointGroupName("general")]
    public async Task<IActionResult> ToggleFuturePlayout(
        string channelNumber,
        [FromQuery] bool enabled = true)
    {
        Option<Either<BaseError, ToggleFuturePlayoutResponse>> maybeResult =
            await mediator.Send(new ToggleFuturePlayoutCommand(channelNumber, enabled));

        return maybeResult.Match<IActionResult>(
            either => either.Match<IActionResult>(
                response => new OkObjectResult(new { playoutId = response.PlayoutId, isEnabled = response.IsEnabled }),
                error => new BadRequestObjectResult(error.Value)),
            () => new NotFoundResult());
    }
}
