using ErsatzTV.Application.Health;
using ErsatzTV.Core.Health;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ErsatzTV.Controllers.Api;

[ApiController]
[EndpointGroupName("general")]
public class HealthController(IMediator mediator) : ControllerBase
{
    [HttpGet("/api/health", Name = "GetHealth")]
    [AllowAnonymous]
    [Tags("Health")]
    [EndpointSummary("Get system health status")]
    public async Task<ActionResult<HealthStatusResponse>> GetHealth(CancellationToken cancellationToken)
    {
        SystemHealthStatusViewModel status = await mediator.Send(new GetSystemHealthStatusQuery(), cancellationToken);
        string overall = status.IsDatabaseReady && status.IsSearchIndexReady ? "healthy" : "starting";
        return Ok(new HealthStatusResponse(status.IsDatabaseReady, status.IsSearchIndexReady, overall));
    }

    [HttpGet("/api/health/checks", Name = "GetHealthChecks")]
    [Tags("Health")]
    [EndpointSummary("Get detailed health checks")]
    public async Task<ActionResult<List<HealthCheckItemResponse>>> GetHealthChecks(
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
    {
        List<HealthCheckResult> results = await mediator.Send(new GetAllHealthCheckResults(refresh), cancellationToken);
        List<HealthCheckItemResponse> response = results
            .Select(r => new HealthCheckItemResponse(
                r.Title,
                r.Status.ToString(),
                r.Message,
                r.BriefMessage))
            .ToList();

        return Ok(response);
    }

    public record HealthStatusResponse(bool IsDatabaseReady, bool IsSearchIndexReady, string Status);

    public record HealthCheckItemResponse(string Title, string Status, string Message, string BriefMessage);
}
