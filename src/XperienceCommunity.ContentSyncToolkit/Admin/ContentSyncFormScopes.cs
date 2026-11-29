using CMS.DataEngine;
using CMS.OnlineForms;
using CMS.Workspaces;

using XperienceCommunity.ContentSyncToolkit.Inventory;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>
/// The Forms tab's workspace dropdown: from <c>31.11.0</c>, the workspaces where the signed-in user can
/// see forms in Xperience's Forms application, as its own dropdown lists them. Before, forms have no
/// workspace, so there's one scope, <see cref="NoWorkspace"/>, and Kentico hides the dropdown.
/// See docs/specs/forms-tab.md.
/// </summary>
internal sealed class ContentSyncFormScopes(
    IContentSyncScopeAccess scopeAccess,
    IInfoProvider<WorkspaceInfo> workspaceProvider,
    IInfoProvider<BizFormInfo> formProvider)
{
    /// <summary>The single scope before <c>31.11.0</c>: every form.</summary>
    internal static readonly ContentSyncScope NoWorkspace = new(0, "forms", "Forms");

    public async Task<IReadOnlyList<ContentSyncScope>> GetAsync(CancellationToken cancellationToken)
    {
        var access = await scopeAccess.GetFormAccessAsync(cancellationToken);
        if (!LocalFormInventoryService.FormsHaveWorkspaces)
        {
            return access.CanView(NoWorkspace.Id) ? [NoWorkspace] : [];
        }

        var workspaces = await workspaceProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return [.. workspaces
            .Where(workspace => access.CanView(workspace.WorkspaceID))
            .Select(workspace => new ContentSyncScope(workspace.WorkspaceID, workspace.WorkspaceName, workspace.WorkspaceDisplayName))
            .OrderBy(scope => scope.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether the workspace has forms on this instance, to choose where the tab opens.</summary>
    public async Task<bool> HasFormsAsync(ContentSyncScope scope, CancellationToken cancellationToken)
    {
        if (!LocalFormInventoryService.FormsHaveWorkspaces)
        {
            return true;
        }

        var forms = await formProvider.Get()
            .Column(nameof(BizFormInfo.FormID))
            .WhereEquals(LocalFormInventoryService.FormWorkspaceIdColumn, scope.Id)
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
        return forms.Any();
    }
}
