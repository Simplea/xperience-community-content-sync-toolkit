using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.ContentSyncToolkit.Inventory;

namespace XperienceCommunity.ContentSyncToolkit.Http;

/// <summary>
/// Target-side endpoint listing this instance's forms for the source's Forms tab, behind Content Sync's
/// secret like <see cref="ContentInventoryController"/>. See docs/specs/forms-tab.md.
/// </summary>
[ApiController]
[Route(ContentSyncToolkitConstants.ControllerRoute)]
[TypeFilter(typeof(ContentSyncTargetSecretFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FormInventoryController(ILocalFormInventoryService formInventoryService, TimeProvider timeProvider) : ControllerBase
{
    [HttpGet("forms")]
    public async Task<ActionResult<FormInventoryResponse>> GetForms(CancellationToken cancellationToken)
    {
        var forms = await formInventoryService.GetFormsAsync(cancellationToken);
        return new FormInventoryResponse(ContentSyncToolkitConstants.SchemaVersion, timeProvider.GetUtcNow(), forms);
    }
}
