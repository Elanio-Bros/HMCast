using System.ComponentModel.DataAnnotations;
using ErsatzTV.Application.Configuration;
using ErsatzTV.Extensions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace ErsatzTV.Controllers.Api;

[ApiController]
[EndpointGroupName("general")]
public class SettingsController(IMediator mediator) : ControllerBase
{
    [HttpGet("/api/settings/playout", Name = "GetPlayoutSettings")]
    [Tags("Settings")]
    [EndpointSummary("Get playout settings")]
    public async Task<ActionResult<PlayoutSettingsViewModel>> GetPlayoutSettings(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetPlayoutSettings(), cancellationToken));

    [HttpPut("/api/settings/playout", Name = "UpdatePlayoutSettings")]
    [Tags("Settings")]
    [EndpointSummary("Update playout settings")]
    public Task<IActionResult> UpdatePlayoutSettings(
        [Required] [FromBody] PlayoutSettingsViewModel settings,
        CancellationToken cancellationToken) =>
        mediator.Send(new UpdatePlayoutSettings(settings), cancellationToken).ToActionResult();

    [HttpGet("/api/settings/xmltv", Name = "GetXmltvSettings")]
    [Tags("Settings")]
    [EndpointSummary("Get XMLTV settings")]
    public async Task<ActionResult<XmltvSettingsViewModel>> GetXmltvSettings(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetXmltvSettings(), cancellationToken));

    [HttpPut("/api/settings/xmltv", Name = "UpdateXmltvSettings")]
    [Tags("Settings")]
    [EndpointSummary("Update XMLTV settings")]
    public Task<IActionResult> UpdateXmltvSettings(
        [Required] [FromBody] XmltvSettingsViewModel settings,
        CancellationToken cancellationToken) =>
        mediator.Send(new UpdateXmltvSettings(settings), cancellationToken).ToActionResult();

    [HttpGet("/api/settings/logging", Name = "GetLoggingSettings")]
    [Tags("Settings")]
    [EndpointSummary("Get logging settings")]
    public async Task<ActionResult<LoggingSettingsViewModel>> GetLoggingSettings(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetLoggingSettings(), cancellationToken));

    [HttpPut("/api/settings/logging", Name = "UpdateLoggingSettings")]
    [Tags("Settings")]
    [EndpointSummary("Update logging settings")]
    public Task<IActionResult> UpdateLoggingSettings(
        [Required] [FromBody] LoggingSettingsViewModel settings,
        CancellationToken cancellationToken) =>
        mediator.Send(new UpdateLoggingSettings(settings), cancellationToken).ToActionResult();
}
