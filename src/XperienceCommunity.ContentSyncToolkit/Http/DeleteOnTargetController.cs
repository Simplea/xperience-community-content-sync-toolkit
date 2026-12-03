using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.ContentSyncToolkit.Delete;

namespace XperienceCommunity.ContentSyncToolkit.Http;

/// <summary>
/// Target-side endpoints for a source's Delete on target, behind the same secret as the inventory
/// (<see cref="ContentSyncTargetSecretFilter"/>). With <see cref="ContentSyncToolkitOptions.DeleteFromSource"/>
/// off, or without a recycle bin, they answer a bodiless 404, as a target without them does. See
/// docs/specs/delete-on-target.md.
/// </summary>
[ApiController]
[Route(ContentSyncToolkitConstants.ControllerRoute + "/delete-on-target")]
[TypeFilter(typeof(ContentSyncTargetSecretFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DeleteOnTargetController : ControllerBase
{
    // The service is internal, and MVC only activates public controllers with public constructors.
    private ITargetDeleteService DeleteService => HttpContext.RequestServices.GetRequiredService<ITargetDeleteService>();

    [HttpGet("capability")]
    public ActionResult<DeleteOnTargetCapabilityResponse> GetCapability() =>
        DeleteService.IsAvailable
            ? new DeleteOnTargetCapabilityResponse(ContentSyncToolkitConstants.SchemaVersion, true)
            : NotAvailable();

    [HttpPost("plan")]
    public async Task<ActionResult<DeleteOnTargetPlanResponse>> Plan([FromBody] DeleteOnTargetRequest request, CancellationToken cancellationToken) =>
        DeleteService.IsAvailable
            ? new DeleteOnTargetPlanResponse(ContentSyncToolkitConstants.SchemaVersion, await DeleteService.PlanAsync(request, cancellationToken))
            : NotAvailable();

    [HttpPost("delete")]
    public async Task<ActionResult<DeleteOnTargetResponse>> Delete([FromBody] DeleteOnTargetRequest request, CancellationToken cancellationToken) =>
        DeleteService.IsAvailable
            ? new DeleteOnTargetResponse(
                ContentSyncToolkitConstants.SchemaVersion,
                await DeleteService.DeleteAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "a source", cancellationToken))
            : NotAvailable();

    // A bodiless 404, as for an address that doesn't exist: [ApiController] would add a ProblemDetails body
    // to a NotFoundResult (see ContentSyncTargetSecretFilter).
    private EmptyResult NotAvailable()
    {
        HttpContext.Response.StatusCode = Microsoft.AspNetCore.Http.StatusCodes.Status404NotFound;
        return new EmptyResult();
    }
}
