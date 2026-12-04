using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;
using CMS.OnlineForms;
using CMS.Websites;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Admin.DigitalMarketing.UIPages;

using XperienceCommunity.ContentSyncToolkit.SyncStatus;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>
/// Which website channels and workspaces the signed-in administration user may see, so the sync
/// status page never lists content (even just names and paths) from a channel or workspace the user
/// can't open in Xperience itself.
/// </summary>
internal interface IContentSyncScopeAccess
{
    public Task<bool> CanViewWebsiteChannelAsync(Guid websiteChannelGuid, CancellationToken cancellationToken);

    public Task<bool> CanViewWorkspaceAsync(int workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Which of a website channel's pages the user can see in Xperience's page tree, for filtering
    /// a status result. Throws if the permissions can't be read, so a failure hides pages rather
    /// than showing them.
    /// </summary>
    public Task<ContentSyncPageVisibility> GetPageVisibilityAsync(
        ContentSyncScope websiteChannel, string languageName, IReadOnlyList<ContentSyncStatusItem> items, CancellationToken cancellationToken);

    /// <summary>What the user can see in the Recycle bin application.</summary>
    public Task<ContentSyncRecycleBinAccess> GetRecycleBinAccessAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Whether the website channel has a page on this instance that was ever published and that the user
    /// can see in the page tree, with the same rules as <see cref="GetPageVisibilityAsync"/>. Chooses
    /// where the Pages tab opens: a page never published isn't listed, so it doesn't count.
    /// </summary>
    public Task<bool> HasVisiblePagesAsync(ContentSyncScope websiteChannel, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the workspace has a content item on this instance that was ever published. Access is per
    /// workspace, and the Content hub tab only lists workspaces the user can view, so no item-level
    /// check applies.
    /// </summary>
    public Task<bool> HasContentItemsAsync(ContentSyncScope workspace, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the user may sync the workspace's content items: Xperience's Synchronize permission for
    /// Content hub in that workspace, as Content hub's own Sync action requires.
    /// </summary>
    public Task<bool> CanSynchronizeWorkspaceAsync(int workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Which of the website channel's pages (by <c>WebPageItemID</c>) the user may sync: the Synchronize
    /// page permission (with Read, which it needs), or Manage permissions on the channel, as the page
    /// tree's own Sync requires. Administrators may sync all of them.
    /// </summary>
    public Task<IReadOnlySet<int>> GetSynchronizablePagesAsync(
        ContentSyncScope websiteChannel, IReadOnlyCollection<int> pageIds, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the user may send the pages' forms with them (Include forms): Xperience's Synchronize
    /// permission for Forms. From <c>31.11.0</c>, forms belong to workspaces, and the permission is
    /// needed in every workspace that has forms. See docs/specs/include-forms.md.
    /// </summary>
    public Task<bool> CanSynchronizeFormsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Delete on target, for content items: Content hub's Delete permission in the workspace here, as
    /// Xperience requires to delete an item in it. See docs/specs/delete-on-target.md.
    /// </summary>
    public Task<bool> CanDeleteInWorkspaceAsync(int workspaceId, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>
    /// Delete on target, for pages: the pages aren't here, so the permission new pages get in the channel:
    /// Access channel and the Delete page permission on the channel's root (or Manage permissions).
    /// </summary>
    public Task<bool> CanDeletePagesAsync(ContentSyncScope websiteChannel, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>
    /// Which forms the user may see and sync, as in Xperience's Forms application: its View and Synchronize
    /// permissions, per workspace from <c>31.11.0</c>. Administrators may do both everywhere.
    /// </summary>
    public Task<ContentSyncFormAccess> GetFormAccessAsync(CancellationToken cancellationToken);
}

/// <summary>Which forms a user may see and sync, by workspace ID (0 before <c>31.11.0</c>, where forms have no workspace).</summary>
/// <param name="ViewableWorkspaces">Where the user may see forms; <see langword="null"/> for everywhere.</param>
/// <param name="SynchronizableWorkspaces">Where the user may sync forms; <see langword="null"/> for everywhere.</param>
internal sealed record ContentSyncFormAccess(IReadOnlySet<int>? ViewableWorkspaces, IReadOnlySet<int>? SynchronizableWorkspaces)
{
    public static readonly ContentSyncFormAccess All = new(null, null);

    public static readonly ContentSyncFormAccess None = new(new HashSet<int>(), new HashSet<int>());

    public bool CanView(int workspaceId) => ViewableWorkspaces?.Contains(workspaceId) ?? true;

    public bool CanSynchronize(int workspaceId) => SynchronizableWorkspaces?.Contains(workspaceId) ?? true;
}

internal sealed class ContentSyncScopeAccess(
    IAuthenticatedUserAccessor authenticatedUserAccessor,
    IWorkspacePermissionEvaluator workspacePermissionEvaluator,
    ContentSyncRolePermissions rolePermissions,
    IInfoProvider<WebsiteChannelInfo> websiteChannelInfoProvider,
    IWebPageAclManagerFactory webPageAclManagerFactory,
    IContentSyncItemIdResolver itemIdResolver,
    IEventLogService eventLogService) : IContentSyncScopeAccess
{
    // Each website channel is its own Pages application. Xperience's evaluator for an arbitrary
    // application isn't public, so this reads the same data Role management writes: administrators
    // see every channel; anyone else needs View on the channel's application through one of their
    // roles. The application name, "<WebPagesApplication.IDENTIFIER>_<WebsiteChannelGUID>", is a
    // convention rather than a public API (confirmed in CMS_ApplicationPermission), like the
    // webpages-{id} URL segment.
    public async Task<bool> CanViewWebsiteChannelAsync(Guid websiteChannelGuid, CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return false;
        }

        if (IsAdministrator(user))
        {
            return true;
        }

        var roleIds = await GetRoleIdsAsync(user, cancellationToken);

        // Role management shows View on a channel's application as "Access channel".
        return await HasChannelPermissionAsync(websiteChannelGuid, SystemPermissions.VIEW, roleIds, cancellationToken);
    }

    // Xperience's own workspace check for the Content hub, as used by the Content hub application.
    public async Task<bool> CanViewWorkspaceAsync(int workspaceId, CancellationToken cancellationToken) =>
        (await workspacePermissionEvaluator.Evaluate(SystemPermissions.VIEW, typeof(ContentHubApplication), workspaceId)).Succeeded;

    // Page permissions, as Kentico's page permission management describes them: the page tree shows
    // a page to users whose roles have Display on it, through the page's access-control list (set on
    // the channel root and inherited down the tree until a page breaks inheritance). Administrators
    // and roles with Manage permissions on the channel bypass page permissions.
    //
    // Kentico's public IWebPageAclManager.GetPermissions reads one page's list in about three queries
    // and doesn't cache, which is too slow for every page of a large channel. So the page-to-list
    // mapping is read in one batched query (its Info class is internal, so by object type name, as
    // for display names), and the public API is called once per distinct list. If the mapping query
    // fails, the public API is called for every page instead: slower, never wrong.
    public async Task<ContentSyncPageVisibility> GetPageVisibilityAsync(
        ContentSyncScope websiteChannel, string languageName, IReadOnlyList<ContentSyncStatusItem> items, CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync()
            ?? throw new InvalidOperationException("No signed-in administration user to evaluate page permissions for.");

        if (IsAdministrator(user))
        {
            return ContentSyncPageVisibility.All;
        }

        var roleIds = await GetRoleIdsAsync(user, cancellationToken);
        var channel = await websiteChannelInfoProvider.GetAsync(websiteChannel.Id, cancellationToken)
            ?? throw new InvalidOperationException($"Website channel {websiteChannel.Id} doesn't exist.");

        if (await HasChannelPermissionAsync(channel.WebsiteChannelGUID, WebsiteChannelUIPermissions.MANAGE_PERMISSIONS, roleIds, cancellationToken))
        {
            return ContentSyncPageVisibility.All;
        }

        var aclManager = webPageAclManagerFactory.Create(websiteChannel.Id);
        var CanDisplay = DisplayCheck(roleIds);

        // Page ID 0 is the channel root.
        bool rootVisible = CanDisplay(await aclManager.GetPermissions(0, cancellationToken));

        var localPages = items
            .Where(item => item.Local?.TreePath is not null)
            .Select(item => (item.Guid, TreePath: item.Local!.TreePath!))
            .ToList();
        if (localPages.Count == 0)
        {
            return ContentSyncPageVisibility.For(rootVisible, []);
        }

        var pageIds = new Dictionary<Guid, int>();
        foreach (var batch in localPages.Select(page => page.Guid).Chunk(BatchSize))
        {
            foreach (var (guid, page) in await itemIdResolver.GetWebPageItemsAsync(websiteChannel.Name, languageName, batch, cancellationToken))
            {
                pageIds[guid] = page.Id;
            }
        }

        var visibleById = await GetDisplayableAsync([.. pageIds.Values], aclManager, CanDisplay, cancellationToken);

        // A page whose ID didn't resolve falls back to its ancestors' permissions.
        return ContentSyncPageVisibility.For(rootVisible, localPages
            .Where(page => pageIds.ContainsKey(page.Guid))
            .Select(page => (page.Guid, page.TreePath, visibleById[pageIds[page.Guid]])));
    }

    private const string WebPageObjectType = "cms.webpageitem";
    private const string WebPageIdColumn = "WebPageItemID";
    private const string WebPageChannelIdColumn = "WebPageItemWebsiteChannelID";
    private const string WebPageContentItemIdColumn = "WebPageItemContentItemID";
    private const string ContentItemObjectType = "cms.contentitem";
    private const string ContentItemIdColumn = "ContentItemID";
    private const string ContentItemWorkspaceIdColumn = "ContentItemWorkspaceID";
    private const string ContentItemIsReusableColumn = "ContentItemIsReusable";
    private const string CommonDataObjectType = "cms.contentitemcommondata";
    private const string CommonDataContentItemIdColumn = "ContentItemCommonDataContentItemID";
    private const string CommonDataLastPublishedWhenColumn = "ContentItemCommonDataLastPublishedWhen";

    // Content items with a version that was published at some point, in any language: the list leaves
    // out items never published, so a scope with only those would open empty. A subquery, so a large
    // scope adds no long list.
    private static ObjectQuery EverPublishedContentItemIds() =>
        new ObjectQuery(CommonDataObjectType)
            .Column(CommonDataContentItemIdColumn)
            .WhereNotNull(CommonDataLastPublishedWhenColumn);

    // Users who see every page need one row. Anyone else is checked as for the listing, batch by batch,
    // stopping at the first page they can see: a channel whose pages are all hidden from them would
    // otherwise open on an empty list.
    public async Task<bool> HasVisiblePagesAsync(ContentSyncScope websiteChannel, CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return false;
        }

        var pages = new ObjectQuery(WebPageObjectType)
            .Column(WebPageIdColumn)
            .WhereEquals(WebPageChannelIdColumn, websiteChannel.Id)
            .WhereIn(WebPageContentItemIdColumn, EverPublishedContentItemIds());

        if (IsAdministrator(user))
        {
            return await AnyAsync(pages, cancellationToken);
        }

        var roleIds = await GetRoleIdsAsync(user, cancellationToken);
        var channel = await websiteChannelInfoProvider.GetAsync(websiteChannel.Id, cancellationToken);
        if (channel is null)
        {
            return false;
        }

        if (await HasChannelPermissionAsync(channel.WebsiteChannelGUID, WebsiteChannelUIPermissions.MANAGE_PERMISSIONS, roleIds, cancellationToken))
        {
            return await AnyAsync(pages, cancellationToken);
        }

        var pageIds = (await pages.GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(row => Convert.ToInt32(row.GetValue(WebPageIdColumn)))
            .ToList();
        var aclManager = webPageAclManagerFactory.Create(websiteChannel.Id);
        var canDisplay = DisplayCheck(roleIds);

        for (int start = 0; start < pageIds.Count; start += BatchSize)
        {
            var batch = pageIds.GetRange(start, Math.Min(BatchSize, pageIds.Count - start));
            var visibleById = await GetDisplayableAsync(batch, aclManager, canDisplay, cancellationToken);
            if (visibleById.Values.Any(visible => visible))
            {
                return true;
            }
        }

        return false;
    }

    public Task<bool> HasContentItemsAsync(ContentSyncScope workspace, CancellationToken cancellationToken) =>
        AnyAsync(
            new ObjectQuery(ContentItemObjectType)
                .Column(ContentItemIdColumn)
                .WhereEquals(ContentItemWorkspaceIdColumn, workspace.Id)
                .WhereTrue(ContentItemIsReusableColumn)
                .WhereIn(ContentItemIdColumn, EverPublishedContentItemIds()),
            cancellationToken);

    // Content hub's Synchronize permission has no constant in Xperience's API; it's stored by this name,
    // the same as the page permission.
    private const string SynchronizePermission = WebPageAclPermissions.SYNCHRONIZE;

    public async Task<bool> CanSynchronizeWorkspaceAsync(int workspaceId, CancellationToken cancellationToken) =>
        (await workspacePermissionEvaluator.Evaluate(SynchronizePermission, typeof(ContentHubApplication), workspaceId)).Succeeded;

    public async Task<IReadOnlySet<int>> GetSynchronizablePagesAsync(
        ContentSyncScope websiteChannel, IReadOnlyCollection<int> pageIds, CancellationToken cancellationToken)
    {
        var none = new HashSet<int>();
        var user = await GetCurrentUserAsync();
        if (user is null || pageIds.Count == 0)
        {
            return none;
        }

        if (IsAdministrator(user))
        {
            return pageIds.ToHashSet();
        }

        var roleIds = await GetRoleIdsAsync(user, cancellationToken);
        var channel = await websiteChannelInfoProvider.GetAsync(websiteChannel.Id, cancellationToken);
        if (channel is null)
        {
            return none;
        }

        if (await HasChannelPermissionAsync(channel.WebsiteChannelGUID, WebsiteChannelUIPermissions.MANAGE_PERMISSIONS, roleIds, cancellationToken))
        {
            return pageIds.ToHashSet();
        }

        var aclManager = webPageAclManagerFactory.Create(websiteChannel.Id);
        var allowed = await GetDisplayableAsync([.. pageIds], aclManager, PermissionCheck(roleIds, SynchronizePermission), cancellationToken);

        return allowed.Where(pair => pair.Value).Select(pair => pair.Key).ToHashSet();
    }

    // Forms belong to workspaces from 31.11.0; the toolkit is built against an earlier version.
    private const string FormWorkspaceIdColumn = Inventory.LocalFormInventoryService.FormWorkspaceIdColumn;
    private static readonly bool formsHaveWorkspaces = Inventory.LocalFormInventoryService.FormsHaveWorkspaces;

    // As Xperience's Forms application: View to see a form, Synchronize to sync it, for the application
    // before 31.11.0 and per workspace from it.
    public async Task<ContentSyncFormAccess> GetFormAccessAsync(CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return ContentSyncFormAccess.None;
        }

        if (IsAdministrator(user))
        {
            return ContentSyncFormAccess.All;
        }

        if (!formsHaveWorkspaces)
        {
            var roleIds = await GetRoleIdsAsync(user, cancellationToken);
            bool view = await HasApplicationPermissionAsync(FormsApplication.IDENTIFIER, SystemPermissions.VIEW, roleIds, cancellationToken);
            bool sync = view && await HasApplicationPermissionAsync(FormsApplication.IDENTIFIER, SynchronizePermission, roleIds, cancellationToken);
            return new ContentSyncFormAccess(view ? null : new HashSet<int>(), sync ? null : new HashSet<int>());
        }

        var viewable = new HashSet<int>();
        var synchronizable = new HashSet<int>();
        var workspaceIds = (await new ObjectQuery(CMS.Workspaces.WorkspaceInfo.OBJECT_TYPE)
                .Column(nameof(CMS.Workspaces.WorkspaceInfo.WorkspaceID))
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(workspace => Convert.ToInt32(workspace.GetValue(nameof(CMS.Workspaces.WorkspaceInfo.WorkspaceID))));
        foreach (int workspaceId in workspaceIds)
        {
            if ((await workspacePermissionEvaluator.Evaluate(SystemPermissions.VIEW, typeof(FormsApplication), workspaceId)).Succeeded)
            {
                viewable.Add(workspaceId);
                if ((await workspacePermissionEvaluator.Evaluate(SynchronizePermission, typeof(FormsApplication), workspaceId)).Succeeded)
                {
                    synchronizable.Add(workspaceId);
                }
            }
        }

        return new ContentSyncFormAccess(viewable, synchronizable);
    }

    public async Task<bool> CanSynchronizeFormsAsync(CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return false;
        }

        if (IsAdministrator(user))
        {
            return true;
        }

        if (!formsHaveWorkspaces)
        {
            return await HasApplicationPermissionAsync(FormsApplication.IDENTIFIER, SynchronizePermission, await GetRoleIdsAsync(user, cancellationToken), cancellationToken);
        }

        // The engine sends all the pages' forms, so the user needs the permission wherever a form can be,
        // not only in one workspace as Xperience's own dialog asks.
        var workspaceIds = (await new ObjectQuery(BizFormInfo.OBJECT_TYPE)
                .Column(FormWorkspaceIdColumn)
                .Distinct()
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(form => Convert.ToInt32(form.GetValue(FormWorkspaceIdColumn) ?? 0))
            .Where(id => id > 0)
            .Distinct();

        foreach (int workspaceId in workspaceIds)
        {
            if (!(await workspacePermissionEvaluator.Evaluate(SynchronizePermission, typeof(FormsApplication), workspaceId)).Succeeded)
            {
                return false;
            }
        }

        return true;
    }

    public async Task<bool> CanDeleteInWorkspaceAsync(int workspaceId, CancellationToken cancellationToken) =>
        (await workspacePermissionEvaluator.Evaluate(SystemPermissions.DELETE, typeof(ContentHubApplication), workspaceId)).Succeeded;

    public async Task<bool> CanDeletePagesAsync(ContentSyncScope websiteChannel, CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return false;
        }

        if (IsAdministrator(user))
        {
            return true;
        }

        var roleIds = await GetRoleIdsAsync(user, cancellationToken);
        var channel = await websiteChannelInfoProvider.GetAsync(websiteChannel.Id, cancellationToken);
        if (channel is null || !await HasChannelPermissionAsync(channel.WebsiteChannelGUID, SystemPermissions.VIEW, roleIds, cancellationToken))
        {
            return false;
        }

        if (await HasChannelPermissionAsync(channel.WebsiteChannelGUID, WebsiteChannelUIPermissions.MANAGE_PERMISSIONS, roleIds, cancellationToken))
        {
            return true;
        }

        // Page ID 0 is the channel root.
        var root = await webPageAclManagerFactory.Create(websiteChannel.Id).GetPermissions(0, cancellationToken);
        return PermissionCheck(roleIds, WebPageAclPermissions.DELETE)(root);
    }

    private static async Task<bool> AnyAsync(ObjectQuery query, CancellationToken cancellationToken) =>
        (await query.TopN(1).GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Any();

    // The page tree's Display permission, through any of the user's roles.
    private static Func<WebPageAclConfigurationDescriptor, bool> DisplayCheck(IEnumerable<int> roleIds) =>
        PermissionCheck(roleIds, WebPageAclPermissions.DISPLAY);

    private static Func<WebPageAclConfigurationDescriptor, bool> PermissionCheck(IEnumerable<int> roleIds, string permission) =>
        ContentSyncRolePermissions.PagePermissionCheck(roleIds, permission);

    // The Recycle bin application was added in 30.12.0, so its identifier and permission aren't
    // available as constants on the toolkit's minimum version.
    private const string RecycleBinApplicationIdentifier = "Kentico.Xperience.Application.RecycleBin";
    private const string ManageRecycleBinPermission = "ManageRecycleBin";

    public async Task<ContentSyncRecycleBinAccess> GetRecycleBinAccessAsync(CancellationToken cancellationToken)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return ContentSyncRecycleBinAccess.None;
        }

        if (IsAdministrator(user))
        {
            return new ContentSyncRecycleBinAccess(true, true, user.UserID);
        }

        var roleIds = await GetRoleIdsAsync(user, cancellationToken);

        return new ContentSyncRecycleBinAccess(
            await HasApplicationPermissionAsync(RecycleBinApplicationIdentifier, SystemPermissions.VIEW, roleIds, cancellationToken),
            await HasApplicationPermissionAsync(RecycleBinApplicationIdentifier, ManageRecycleBinPermission, roleIds, cancellationToken),
            user.UserID);
    }

    private const string AclMappingObjectType = "cms.webpageaclmapping";
    private const string AclMappingPageColumn = "WebPageAclMappingWebPageItemID";
    private const string AclMappingAclColumn = "WebPageAclMappingWebPageAclID";

    // Keeps each WHERE IN list well below SQL Server's limits.
    private const int BatchSize = 1000;

    private async Task<IReadOnlyDictionary<int, bool>> GetDisplayableAsync(
        IReadOnlyList<int> pageIds,
        IWebPageAclManager aclManager,
        Func<WebPageAclConfigurationDescriptor, bool> canDisplay,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, bool>();

        Dictionary<int, int> aclByPage;
        try
        {
            aclByPage = await GetAclIdsAsync(pageIds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            eventLogService.LogException(nameof(ContentSyncScopeAccess), "PAGEACLMAPPING", ex);
            foreach (int pageId in pageIds)
            {
                result[pageId] = canDisplay(await aclManager.GetPermissions(pageId, cancellationToken));
            }

            return result;
        }

        // One public lookup per distinct list, through any page that uses it.
        var visibleByAcl = new Dictionary<int, bool>();
        foreach (var group in aclByPage.GroupBy(pair => pair.Value))
        {
            visibleByAcl[group.Key] = canDisplay(await aclManager.GetPermissions(group.First().Key, cancellationToken));
        }

        foreach (int pageId in pageIds)
        {
            result[pageId] = aclByPage.TryGetValue(pageId, out int aclId)
                ? visibleByAcl[aclId]
                : canDisplay(await aclManager.GetPermissions(pageId, cancellationToken));
        }

        return result;
    }

    private static async Task<Dictionary<int, int>> GetAclIdsAsync(IReadOnlyList<int> pageIds, CancellationToken cancellationToken)
    {
        var aclByPage = new Dictionary<int, int>();

        foreach (int[] batch in pageIds.Chunk(BatchSize))
        {
            var rows = await new ObjectQuery(AclMappingObjectType)
                .Columns(AclMappingPageColumn, AclMappingAclColumn)
                .WhereIn(AclMappingPageColumn, batch)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

            foreach (var row in rows)
            {
                aclByPage[Convert.ToInt32(row.GetValue(AclMappingPageColumn))] = Convert.ToInt32(row.GetValue(AclMappingAclColumn));
            }
        }

        return aclByPage;
    }

    private Task<IReadOnlyList<int>>? currentUserRoleIds;

    private Task<IReadOnlyList<int>> GetRoleIdsAsync(UserInfo user, CancellationToken cancellationToken) =>
        currentUserRoleIds ??= rolePermissions.GetRoleIdsAsync(user.UserID, cancellationToken);

    private Task<bool> HasChannelPermissionAsync(
        Guid websiteChannelGuid, string permissionName, IReadOnlyList<int> roleIds, CancellationToken cancellationToken) =>
        rolePermissions.HasChannelPermissionAsync(websiteChannelGuid, permissionName, roleIds, cancellationToken);

    private Task<bool> HasApplicationPermissionAsync(
        string applicationIdentifier, string permissionName, IReadOnlyList<int> roleIds, CancellationToken cancellationToken) =>
        rolePermissions.HasApplicationPermissionAsync(applicationIdentifier, permissionName, roleIds, cancellationToken);

    internal static string WebsiteChannelApplicationIdentifier(Guid websiteChannelGuid) =>
        ContentSyncRolePermissions.WebsiteChannelApplicationIdentifier(websiteChannelGuid);

    // This service lives for one request, so the user is read once per request rather than once per
    // channel or check.
    private Task<UserInfo?>? currentUser;

    private Task<UserInfo?> GetCurrentUserAsync() =>
        currentUser ??= ReadCurrentUserAsync();

    // The administration's signed-in user is a UserInfo that Xperience has already loaded for the request.
    private async Task<UserInfo?> ReadCurrentUserAsync()
    {
        var adminUser = await authenticatedUserAccessor.Get();
        return adminUser is null || string.IsNullOrEmpty(adminUser.UserName) ? null : adminUser;
    }

    // Administrator status reads the user's roles, so it's worked out once per request.
    private bool? isAdministrator;

    private bool IsAdministrator(UserInfo user) => isAdministrator ??= user.IsAdministrator();
}
