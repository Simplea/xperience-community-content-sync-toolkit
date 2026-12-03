using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;
using CMS.Websites;

using Kentico.Xperience.Admin.Base.UIPages;

using Microsoft.Extensions.Options;

using XperienceCommunity.ContentSyncToolkit.Admin;
using XperienceCommunity.ContentSyncToolkit.Http;

namespace XperienceCommunity.ContentSyncToolkit.Delete;

/// <summary>Delete on target, on the target: what deleting rows would do, and deleting them. See docs/specs/delete-on-target.md.</summary>
internal interface ITargetDeleteService
{
    /// <summary>Whether this instance accepts it: <see cref="ContentSyncToolkitOptions.DeleteFromSource"/>, and a recycle bin.</summary>
    public bool IsAvailable { get; }

    public Task<IReadOnlyList<DeleteOnTargetPlanRow>> PlanAsync(DeleteOnTargetRequest request, CancellationToken cancellationToken);

    public Task<IReadOnlyList<DeleteOnTargetResultRow>> DeleteAsync(DeleteOnTargetRequest request, string sourceHost, CancellationToken cancellationToken);
}

/// <summary>
/// Plans and deletes on this instance (the target) for a source's Delete on target. Kentico's managers check
/// no permissions, so every row is checked here for the user with the source user's user name, as Kentico's
/// own applications would check them, before anything is deleted; the plan the source showed is worked out
/// again, never trusted. Everything goes to the recycle bin, as that user.
/// </summary>
internal sealed class TargetDeleteService(
    IOptions<ContentSyncToolkitOptions> options,
    IInfoProvider<UserInfo> userInfoProvider,
    IInfoProvider<ContentLanguageInfo> languageInfoProvider,
    IInfoProvider<WebsiteChannelInfo> websiteChannelInfoProvider,
    ContentSyncRolePermissions rolePermissions,
    IWebPageAclManagerFactory webPageAclManagerFactory,
    IWebPageManagerFactory webPageManagerFactory,
    IContentItemManagerFactory contentItemManagerFactory,
    IWebPageItemUsageRetriever webPageUsageRetriever,
    IContentItemUsageRetriever contentItemUsageRetriever,
    IEventLogService eventLogService) : ITargetDeleteService
{
    internal const string EventSource = "ContentSyncToolkit";

    public bool IsAvailable => options.Value.DeleteFromSource && KenticoDeleteApi.HasRecycleBin;

    public async Task<IReadOnlyList<DeleteOnTargetPlanRow>> PlanAsync(DeleteOnTargetRequest request, CancellationToken cancellationToken) =>
        [.. (await PlanRowsAsync(request, cancellationToken)).Select(planned => planned.Row)];

    public async Task<IReadOnlyList<DeleteOnTargetResultRow>> DeleteAsync(
        DeleteOnTargetRequest request, string sourceHost, CancellationToken cancellationToken)
    {
        var planned = await PlanRowsAsync(request, cancellationToken);
        var results = new List<DeleteOnTargetResultRow>();

        // A page whose deletion takes a ticked child: only the parent goes to Kentico.
        var goingWithParents = planned
            .Where(row => row.Row.CanDelete)
            .SelectMany(row => row.Row.PagesThatGo.Select(page => page.Guid))
            .ToHashSet();

        // Parents first, so a child's own row never runs after its parent took it.
        foreach (var row in planned.OrderBy(row => row.Row.TreePath?.Length ?? 0))
        {
            var (guid, language) = (row.Row.Guid, row.Row.LanguageName);
            if (!row.Row.CanDelete)
            {
                results.Add(new DeleteOnTargetResultRow(guid, language, false, row.Row.Reason));
                continue;
            }

            if (row.IsPage && goingWithParents.Contains(guid))
            {
                results.Add(new DeleteOnTargetResultRow(guid, language, true, "Moved with its parent page."));
                continue;
            }

            try
            {
                string? note = null;
                if (row.IsPage)
                {
                    int? redirect = null;
                    if (row.RedirectToPageGuid is Guid redirectGuid)
                    {
                        redirect = await GetPageIdAsync(redirectGuid, row.ChannelId, cancellationToken);
                        note = redirect is null ? "No redirect: the page it redirects to isn't here." : null;
                    }

                    var manager = webPageManagerFactory.Create(row.ChannelId, row.UserId);
                    await KenticoDeleteApi.DeletePageAsync(manager, row.Id, language, redirect, cancellationToken);
                }
                else
                {
                    var manager = contentItemManagerFactory.Create(row.UserId);
                    await KenticoDeleteApi.DeleteContentItemAsync(manager, row.Id, language, cancellationToken);
                }

                results.Add(new DeleteOnTargetResultRow(guid, language, true, note));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                eventLogService.LogException(EventSource, "DELETEDFROMSOURCE", ex);
                results.Add(new DeleteOnTargetResultRow(guid, language, false, $"Couldn't move it to the recycle bin here: {ex.Message}"));
            }
        }

        LogResults(request, sourceHost, planned, results);
        return results;
    }

    private void LogResults(DeleteOnTargetRequest request, string sourceHost, IReadOnlyList<PlannedRow> planned, IReadOnlyList<DeleteOnTargetResultRow> results)
    {
        var names = planned.ToDictionary(row => (row.Row.Guid, row.Row.LanguageName.ToLowerInvariant()), row => row.Row.TreePath ?? row.Row.Name ?? row.Row.Guid.ToString());
        var text = new System.Text.StringBuilder()
            .AppendLine($"Delete on target, asked by {request.UserName} from {sourceHost}. Deleted {results.Count(result => result.Deleted)} of {results.Count}, into the recycle bin.");
        foreach (var result in results)
        {
            string name = names.GetValueOrDefault((result.Guid, result.LanguageName.ToLowerInvariant())) ?? result.Guid.ToString();
            text.AppendLine($"- {name} ({result.LanguageName}): {(result.Deleted ? "deleted" : "not deleted")}{(result.Reason is null ? string.Empty : ". " + result.Reason)}");
        }

        eventLogService.LogInformation(EventSource, "DELETEDFROMSOURCE", text.ToString());
    }

    /// <summary>A row's plan, with what deleting it needs.</summary>
    private sealed record PlannedRow(DeleteOnTargetPlanRow Row, bool IsPage, int Id, int ChannelId, int UserId, Guid? RedirectToPageGuid);

    private async Task<IReadOnlyList<PlannedRow>> PlanRowsAsync(DeleteOnTargetRequest request, CancellationToken cancellationToken)
    {
        var rows = request.Rows.DistinctBy(row => (row.Guid, row.LanguageName.ToLowerInvariant())).ToList();
        if (rows.Count > DeleteOnTargetLimits.MaxRows)
        {
            return Refuse(rows, $"Move at most {DeleteOnTargetLimits.MaxRows} at a time.");
        }

        var user = (await userInfoProvider.Get()
            .WhereEquals(nameof(UserInfo.UserName), request.UserName)
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (user is not { UserEnabled: true } enabledUser)
        {
            return Refuse(rows, $"There's no user {request.UserName} on the target.");
        }

        var access = new UserAccess(enabledUser, enabledUser.IsAdministrator() ? [] : await rolePermissions.GetRoleIdsAsync(enabledUser.UserID, cancellationToken));
        var languages = (await languageInfoProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .ToDictionary(language => language.ContentLanguageName, StringComparer.OrdinalIgnoreCase);

        var planned = new List<PlannedRow>();
        planned.AddRange(await PlanPagesAsync([.. rows.Where(row => row.IsPage)], access, languages, cancellationToken));
        planned.AddRange(await PlanContentItemsAsync([.. rows.Where(row => !row.IsPage)], access, languages, cancellationToken));

        int pages = planned.Where(row => row.IsPage && row.Row.CanDelete).Sum(row => 1 + row.Row.PagesThatGo.Count);
        return pages > DeleteOnTargetLimits.MaxPages
            ? Refuse(rows, $"That's {pages} pages with their child pages; move at most {DeleteOnTargetLimits.MaxPages} at a time.")
            : planned;
    }

    private static List<PlannedRow> Refuse(IEnumerable<DeleteOnTargetRow> rows, string reason) =>
        [.. rows.Select(row => new PlannedRow(Refused(row, reason), row.IsPage, 0, 0, 0, null))];

    private static DeleteOnTargetPlanRow Refused(DeleteOnTargetRow row, string reason, string? name = null, string? treePath = null) =>
        new(row.Guid, row.LanguageName, false, reason, name, treePath, null, false, 0, null, []);

    /// <summary>The target user, and their roles when they aren't an administrator.</summary>
    private sealed record UserAccess(UserInfo User, IReadOnlyList<int> RoleIds)
    {
        public bool IsAdministrator => User.IsAdministrator();
    }

    private const string WebPageObjectType = "cms.webpageitem";
    private const string ContentItemObjectType = "cms.contentitem";
    private const string MetadataObjectType = "cms.contentitemlanguagemetadata";
    private const string UrlPathObjectType = "cms.webpageurlpath";

    private sealed record Page(int Id, Guid Guid, string TreePath, int ChannelId, int ContentItemId);

    private async Task<IReadOnlyList<PlannedRow>> PlanPagesAsync(
        IReadOnlyList<DeleteOnTargetRow> rows, UserAccess access, IReadOnlyDictionary<string, ContentLanguageInfo> languages, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var pages = (await GetPagesAsync(new ObjectQuery(WebPageObjectType).WhereIn("WebPageItemGUID", rows.Select(row => row.Guid).ToList()), cancellationToken))
            .ToDictionary(page => page.Guid);
        var metadata = await GetMetadataAsync([.. pages.Values.Select(page => page.ContentItemId)], cancellationToken);
        var planned = new List<PlannedRow>();

        foreach (var row in rows)
        {
            if (!pages.TryGetValue(row.Guid, out var page))
            {
                planned.Add(new PlannedRow(Refused(row, "It isn't on the target any more."), true, 0, 0, access.User.UserID, null));
                continue;
            }

            var variants = metadata.GetValueOrDefault(page.ContentItemId) ?? [];
            if (!languages.TryGetValue(row.LanguageName, out var language) || variants.FirstOrDefault(variant => variant.LanguageId == language.ContentLanguageID) is not { } variant)
            {
                planned.Add(new PlannedRow(Refused(row, "It isn't on the target in this language any more.", treePath: page.TreePath), true, page.Id, page.ChannelId, access.User.UserID, null));
                continue;
            }

            // Kentico deletes the child pages with a page's last language.
            bool lastLanguage = variants.Count == 1;
            var children = lastLanguage
                ? await GetPagesAsync(
                    new ObjectQuery(WebPageObjectType)
                        .WhereEquals("WebPageItemWebsiteChannelID", page.ChannelId)
                        .WhereStartsWith("WebPageItemTreePath", page.TreePath + "/"),
                    cancellationToken)
                : [];

            string? reason = await PagePermissionReasonAsync(access, page, children, cancellationToken);

            var fallback = language.ContentLanguageFallbackContentLanguageID is int fallbackId and > 0
                ? languages.Values.FirstOrDefault(candidate => candidate.ContentLanguageID == fallbackId)
                : null;
            bool fallbackServes = fallback is not null && variants.Any(candidate => candidate.LanguageId == fallback.ContentLanguageID);

            planned.Add(new PlannedRow(
                new DeleteOnTargetPlanRow(
                    row.Guid,
                    row.LanguageName,
                    reason is null,
                    reason,
                    variant.DisplayName,
                    page.TreePath,
                    await GetUrlPathAsync(page.Id, language.ContentLanguageID, cancellationToken),
                    lastLanguage,
                    (await webPageUsageRetriever.Retrieve(page.Id, row.LanguageName, cancellationToken)).Count(),
                    fallbackServes ? fallback!.ContentLanguageName : null,
                    [.. children.OrderBy(child => child.TreePath).Select(child => new DeleteOnTargetPage(child.Guid, child.TreePath))],
                    await LockedByAsync(variant, access.User.UserID, cancellationToken)),
                true,
                page.Id,
                page.ChannelId,
                access.User.UserID,
                row.RedirectToPageGuid));
        }

        return planned;
    }

    // As Kentico's page permission management describes deleting a page: Access channel, and Read and Delete
    // on the page and every child page that goes with it. Manage permissions on the channel bypasses them.
    private async Task<string?> PagePermissionReasonAsync(UserAccess access, Page page, IReadOnlyList<Page> children, CancellationToken cancellationToken)
    {
        if (access.IsAdministrator)
        {
            return null;
        }

        string denied = $"{access.User.UserName} doesn't have the Delete permission for {(children.Count == 0 ? "this page" : "this page and its child pages")} on the target.";
        var channel = await websiteChannelInfoProvider.GetAsync(page.ChannelId, cancellationToken);
        if (channel is null || !await rolePermissions.HasChannelPermissionAsync(channel.WebsiteChannelGUID, SystemPermissions.VIEW, access.RoleIds, cancellationToken))
        {
            return denied;
        }

        if (await rolePermissions.HasChannelPermissionAsync(channel.WebsiteChannelGUID, WebsiteChannelUIPermissions.MANAGE_PERMISSIONS, access.RoleIds, cancellationToken))
        {
            return null;
        }

        var aclManager = webPageAclManagerFactory.Create(page.ChannelId);
        var canDelete = ContentSyncRolePermissions.PagePermissionCheck(access.RoleIds, WebPageAclPermissions.DELETE);
        var candidates = children.Prepend(page).ToList();
        for (int index = 0; index < candidates.Count; index++)
        {
            if (!canDelete(await aclManager.GetPermissions(candidates[index].Id, cancellationToken)))
            {
                return denied;
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<PlannedRow>> PlanContentItemsAsync(
        IReadOnlyList<DeleteOnTargetRow> rows, UserAccess access, IReadOnlyDictionary<string, ContentLanguageInfo> languages, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var items = (await new ObjectQuery(ContentItemObjectType)
                .Columns("ContentItemID", "ContentItemGUID", "ContentItemWorkspaceID")
                .WhereIn("ContentItemGUID", rows.Select(row => row.Guid).ToList())
                .WhereTrue("ContentItemIsReusable")
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .ToDictionary(
                item => (Guid)item.GetValue("ContentItemGUID"),
                item => (Id: Convert.ToInt32(item.GetValue("ContentItemID")), WorkspaceId: Convert.ToInt32(item.GetValue("ContentItemWorkspaceID") ?? 0)));
        var metadata = await GetMetadataAsync([.. items.Values.Select(item => item.Id)], cancellationToken);
        var planned = new List<PlannedRow>();

        foreach (var row in rows)
        {
            if (!items.TryGetValue(row.Guid, out var item))
            {
                planned.Add(new PlannedRow(Refused(row, "It isn't on the target any more."), false, 0, 0, access.User.UserID, null));
                continue;
            }

            var variants = metadata.GetValueOrDefault(item.Id) ?? [];
            if (!languages.TryGetValue(row.LanguageName, out var language) || variants.FirstOrDefault(variant => variant.LanguageId == language.ContentLanguageID) is not { } variant)
            {
                planned.Add(new PlannedRow(Refused(row, "It isn't on the target in this language any more."), false, item.Id, 0, access.User.UserID, null));
                continue;
            }

            string? reason = null;
            if (!access.IsAdministrator
                && !await ContentSyncRolePermissions.HasWorkspacePermissionAsync(ContentHubApplication.IDENTIFIER, SystemPermissions.DELETE, item.WorkspaceId, access.RoleIds, cancellationToken))
            {
                reason = $"{access.User.UserName} doesn't have the Delete permission for Content hub in this workspace on the target.";
            }

            planned.Add(new PlannedRow(
                new DeleteOnTargetPlanRow(
                    row.Guid,
                    row.LanguageName,
                    reason is null,
                    reason,
                    variant.DisplayName,
                    null,
                    null,
                    variants.Count == 1,
                    (await contentItemUsageRetriever.Retrieve(item.Id, row.LanguageName, cancellationToken)).Count(),
                    null,
                    [],
                    await LockedByAsync(variant, access.User.UserID, cancellationToken)),
                false,
                item.Id,
                0,
                access.User.UserID,
                null));
        }

        return planned;
    }

    private static async Task<IReadOnlyList<Page>> GetPagesAsync(ObjectQuery query, CancellationToken cancellationToken) =>
        [.. (await query
                .Columns("WebPageItemID", "WebPageItemGUID", "WebPageItemTreePath", "WebPageItemWebsiteChannelID", "WebPageItemContentItemID")
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(row => new Page(
                Convert.ToInt32(row.GetValue("WebPageItemID")),
                (Guid)row.GetValue("WebPageItemGUID"),
                (string)row.GetValue("WebPageItemTreePath"),
                Convert.ToInt32(row.GetValue("WebPageItemWebsiteChannelID")),
                Convert.ToInt32(row.GetValue("WebPageItemContentItemID"))))];

    private static async Task<int?> GetPageIdAsync(Guid guid, int channelId, CancellationToken cancellationToken) =>
        (await GetPagesAsync(
            new ObjectQuery(WebPageObjectType).WhereEquals("WebPageItemGUID", guid).WhereEquals("WebPageItemWebsiteChannelID", channelId),
            cancellationToken)).FirstOrDefault()?.Id;

    /// <summary>A language version: its language, name, and who has it locked (0 if no one, or before content locking).</summary>
    private sealed record Variant(int LanguageId, string DisplayName, int LockedByUserId);

    // Content locking's column exists from the version that added it; before, nothing can be locked.
    private const string LockedByColumn = "ContentItemLanguageMetadataLockedByUserID";
    private static bool? hasLockColumn;

    private static async Task<IReadOnlyDictionary<int, IReadOnlyList<Variant>>> GetMetadataAsync(IReadOnlyList<int> contentItemIds, CancellationToken cancellationToken)
    {
        if (contentItemIds.Count == 0)
        {
            return new Dictionary<int, IReadOnlyList<Variant>>();
        }

        hasLockColumn ??= DataClassInfoProvider.GetDataClassInfo(MetadataObjectType)?.ClassFormDefinition?.Contains(LockedByColumn, StringComparison.OrdinalIgnoreCase) == true;
        var query = new ObjectQuery(MetadataObjectType)
            .Columns("ContentItemLanguageMetadataContentItemID", "ContentItemLanguageMetadataContentLanguageID", "ContentItemLanguageMetadataDisplayName")
            .WhereIn("ContentItemLanguageMetadataContentItemID", contentItemIds.ToList());
        if (hasLockColumn == true)
        {
            query = query.AddColumn(LockedByColumn);
        }

        return (await query.GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .GroupBy(row => Convert.ToInt32(row.GetValue("ContentItemLanguageMetadataContentItemID")))
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<Variant>)[.. group.Select(row => new Variant(
                    Convert.ToInt32(row.GetValue("ContentItemLanguageMetadataContentLanguageID")),
                    (string)row.GetValue("ContentItemLanguageMetadataDisplayName"),
                    hasLockColumn == true ? Convert.ToInt32(row.GetValue(LockedByColumn) ?? 0) : 0))]);
    }

    // Who else has it locked. Kentico lets any user delete a locked item (content locking: "all users can
    // still delete, move the item, or change its name"), and the recycle bin releases the lock, so it's
    // only said in the dialog, not refused.
    private async Task<string?> LockedByAsync(Variant variant, int userId, CancellationToken cancellationToken)
    {
        if (variant.LockedByUserId <= 0 || variant.LockedByUserId == userId)
        {
            return null;
        }

        var lockedBy = (await userInfoProvider.Get()
            .WhereEquals(nameof(UserInfo.UserID), variant.LockedByUserId)
            .TopN(1)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        return lockedBy?.UserName ?? "another user";
    }

    private static async Task<string?> GetUrlPathAsync(int webPageItemId, int languageId, CancellationToken cancellationToken) =>
        (await new ObjectQuery(UrlPathObjectType)
                .Column("WebPageUrlPath")
                .WhereEquals("WebPageUrlPathWebPageItemID", webPageItemId)
                .WhereEquals("WebPageUrlPathContentLanguageID", languageId)
                .WhereTrue("WebPageUrlPathIsLatest")
                .TopN(1)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(row => row.GetValue("WebPageUrlPath") as string)
            .FirstOrDefault();
}
