using ErsatzTV.Application.ScreenLayouts.Commands;
using ErsatzTV.Application.ScreenLayouts.Queries;
using ErsatzTV.Extensions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace ErsatzTV.Controllers.Api;

[ApiController]
[EndpointGroupName("general")]
public class ScreenLayoutController(IMediator mediator) : ControllerBase
{
    [HttpGet("/api/screen-layouts", Name = "GetScreenLayouts")]
    [Tags("ScreenLayouts")]
    [EndpointSummary("Get all screen layouts")]
    public async Task<ActionResult<List<ScreenLayoutViewModel>>> GetAll(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetAllScreenLayouts(), cancellationToken));

    [HttpGet("/api/screen-layouts/{id:int}", Name = "GetScreenLayoutById")]
    [Tags("ScreenLayouts")]
    [EndpointSummary("Get screen layout by id")]
    public Task<IActionResult> GetById(int id, CancellationToken cancellationToken) =>
        mediator.Send(new GetScreenLayoutById(id), cancellationToken).ToActionResult();

    [HttpDelete("/api/screen-layouts/{id:int}", Name = "DeleteScreenLayout")]
    [Tags("ScreenLayouts")]
    [EndpointSummary("Delete screen layout")]
    public Task<IActionResult> Delete(int id, CancellationToken cancellationToken) =>
        mediator.Send(new DeleteScreenLayout(id), cancellationToken).ToActionResult();
}
