using CMS.DataEngine;
using CMS.Membership;
using CMS.Websites;
using CMS.Workspaces;

using Kentico.Xperience.Admin.Websites.UIPages;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>
/// A user's permissions, read through their roles from the data Role management writes, for any user:
/// Xperience's evaluators for an arbitrary user or application aren't public. Used for the signed-in
/// editor on the status pages, and on a target for the user Delete on target runs as (see
/// docs/specs/delete-on-target.md).
/// </summary>
internal sealed class ContentSyncRolePermissions(
    IInfoProvider<UserRoleInfo> userRoleInfoProvider,
    IInfoProvider<ApplicationPermissionInfo> applicationPermissionInfoProvider)
{
    public async Task<IReadOnlyList<int>> GetRoleIdsAsync(int userId, CancellationToken cancellationToken) =>
        [.. (await userRoleInfoProvider.Get()
            .WhereEquals(nameof(UserRoleInfo.UserID), userId)
            .Column(nameof(UserRoleInfo.RoleID))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(userRole => userRole.RoleID)];

    /// <summary>An application permission (Role management's Permissions tab) through any of the roles.</summary>
    public async Task<bool> HasApplicationPermissionAsync(
        string applicationIdentifier, string permissionName, IReadOnlyList<int> roleIds, CancellationToken cancellationToken)
    {
        if (roleIds.Count == 0)
        {
            return false;
        }

        var permissions = await applicationPermissionInfoProvider.Get()
            .WhereEquals(nameof(ApplicationPermissionInfo.ApplicationName), applicationIdentifier)
            .WhereEquals(nameof(ApplicationPermissionInfo.PermissionName), permissionName)
            .WhereIn(nameof(ApplicationPermissionInfo.RoleID), roleIds.ToList())
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return permissions.Any();
    }

    /// <summary>A website channel's application permission; View is shown as "Access channel".</summary>
    public Task<bool> HasChannelPermissionAsync(
        Guid websiteChannelGuid, string permissionName, IReadOnlyList<int> roleIds, CancellationToken cancellationToken) =>
        HasApplicationPermissionAsync(WebsiteChannelApplicationIdentifier(websiteChannelGuid), permissionName, roleIds, cancellationToken);

    /// <summary>
    /// A workspace-scoped application's permission in one workspace, as Role management sets it per
    /// workspace (stored as workspace data permissions).
    /// </summary>
    public static async Task<bool> HasWorkspacePermissionAsync(
        string applicationIdentifier, string permissionName, int workspaceId, IReadOnlyList<int> roleIds, CancellationToken cancellationToken)
    {
        if (roleIds.Count == 0)
        {
            return false;
        }

        var permissions = await new ObjectQuery(WorkspaceDataPermissionInfo.OBJECT_TYPE)
            .Column(nameof(WorkspaceDataPermissionInfo.WorkspaceDataPermissionID))
            .WhereEquals(nameof(WorkspaceDataPermissionInfo.WorkspaceDataPermissionApplicationName), applicationIdentifier)
            .WhereEquals(nameof(WorkspaceDataPermissionInfo.WorkspaceDataPermissionPermissionName), permissionName)
            .WhereEquals(nameof(WorkspaceDataPermissionInfo.WorkspaceDataPermissionWorkspaceID), workspaceId)
            .WhereIn(nameof(WorkspaceDataPermissionInfo.WorkspaceDataPermissionRoleID), roleIds.ToList())
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return permissions.Any();
    }

    /// <summary>
    /// A page permission through any of the roles. Every permission but Display also needs Read (Kentico's
    /// page permission management: without it they have no effect).
    /// </summary>
    public static Func<WebPageAclConfigurationDescriptor, bool> PagePermissionCheck(IEnumerable<int> roleIds, string permission)
    {
        var roleSet = roleIds.ToHashSet();
        bool needsRead = !string.Equals(permission, WebPageAclPermissions.DISPLAY, StringComparison.OrdinalIgnoreCase);

        return descriptor => descriptor.PermissionsConfiguration.Roles.Any(role =>
            roleSet.Contains(role.RoleID)
            && role.Permissions.Contains(permission, StringComparer.OrdinalIgnoreCase)
            && (!needsRead || role.Permissions.Contains(WebPageAclPermissions.READ, StringComparer.OrdinalIgnoreCase)));
    }

    // Each website channel is its own Pages application, named "<WebPagesApplication.IDENTIFIER>_<WebsiteChannelGUID>":
    // a convention rather than a public API (confirmed in CMS_ApplicationPermission), like the webpages-{id}
    // URL segment.
    public static string WebsiteChannelApplicationIdentifier(Guid websiteChannelGuid) =>
        $"{WebPagesApplication.IDENTIFIER}_{websiteChannelGuid:D}";
}
