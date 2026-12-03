using System.Text;

using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;

using Kentico.Xperience.Admin.Base.Authentication;

using Microsoft.Extensions.Options;

using XperienceCommunity.ContentSyncToolkit.Admin;
using XperienceCommunity.ContentSyncToolkit.Http;
using XperienceCommunity.ContentSyncToolkit.Inventory;
using XperienceCommunity.ContentSyncToolkit.Sync;
using XperienceCommunity.ContentSyncToolkit.SyncStatus;

namespace XperienceCommunity.ContentSyncToolkit.Delete;

/// <summary>One row of the Delete on target dialog.</summary>
/// <param name="RowId">The list's row identifier.</param>
/// <param name="Name">Its name, or path for a page.</param>
/// <param name="State">"goes", "withParent" (goes with a ticked parent page), or "refused".</param>
/// <param name="Reason">Why it doesn't go, when refused.</param>
/// <param name="Notes">What else happens: child pages, last language, usage, what visitors get.</param>
/// <param name="ChildPages">For a page, the child pages that go with it.</param>
public sealed record DeleteOnTargetDialogRow(
    string RowId, string Name, string State, string? Reason, IReadOnlyList<string> Notes, IReadOnlyList<string> ChildPages);

/// <summary>What the dialog shows before anything is deleted.</summary>
/// <param name="Rows">Every selected row: those that go first.</param>
/// <param name="Count">How many language versions would be deleted, child pages included.</param>
/// <param name="Failure">Why nothing can be planned, if so.</param>
public sealed record DeleteOnTargetDialogPlan(IReadOnlyList<DeleteOnTargetDialogRow> Rows, int Count, string? Failure);

/// <summary>What happened, for the dialog's result and the message.</summary>
public sealed record DeleteOnTargetDialogResult(bool Succeeded, string Message, IReadOnlyList<DeleteOnTargetDialogRow> Rows);

/// <summary>Whether the target accepts Delete on target, and until when that's assumed (a singleton).</summary>
internal sealed class DeleteOnTargetAvailabilityCache
{
    public (bool Available, DateTimeOffset Until)? Known { get; set; }
}

/// <summary>Delete on target, on the source: the dialog's plan, and deleting. See docs/specs/delete-on-target.md.</summary>
internal interface ISourceDeleteService
{
    /// <summary>Whether the target accepts it; cached briefly, as the target's lists are.</summary>
    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken);

    /// <summary>Why the editor can't delete in this channel or workspace; <see langword="null"/> if they can.</summary>
    public Task<string?> NoPermissionReasonAsync(ContentInventoryItemKind kind, ContentSyncScope scope, CancellationToken cancellationToken);

    public Task<DeleteOnTargetDialogPlan> PlanAsync(ContentInventoryItemKind kind, ContentSyncScope scope, IReadOnlyList<string> rowIds, CancellationToken cancellationToken);

    public Task<DeleteOnTargetDialogResult> DeleteAsync(ContentInventoryItemKind kind, ContentSyncScope scope, IReadOnlyList<string> rowIds, CancellationToken cancellationToken);
}

/// <summary>
/// Works out what deleting the selected rows on the target would do: only rows that aren't on this instance
/// can go, the editor needs the Delete permission here, the target checks its user and permissions, a page
/// whose child pages are still here can't go, and a page deleted here with a redirect gets the same redirect
/// there. Nothing is deleted on this instance.
/// </summary>
internal sealed class SourceDeleteService(
    IContentInventoryClient client,
    IContentSyncStatusService statusService,
    IContentSyncScopeAccess scopeAccess,
    IAuthenticatedUserAccessor userAccessor,
    IContentInventoryCache inventoryCache,
    IInfoProvider<ContentLanguageInfo> languageInfoProvider,
    IContentSyncToolkitSettings settings,
    IOptions<ContentSyncToolkitOptions> options,
    IEventLogService eventLogService,
    TimeProvider timeProvider,
    DeleteOnTargetAvailabilityCache availabilityCache) : ISourceDeleteService
{
    private const string EventSource = "ContentSyncToolkit";
    private const string Goes = "goes";
    private const string WithParent = "withParent";
    private const string Refused = "refused";

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (settings.Source.TargetUrl is null || !options.Value.SyncActions)
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        if (availabilityCache.Known is { } known && known.Until > now)
        {
            return known.Available;
        }

        bool available;
        try
        {
            available = await client.CanDeleteOnTargetAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            eventLogService.LogException(EventSource, "DELETEONTARGET", ex);
            available = false;
        }

        availabilityCache.Known = (available, now + options.Value.InventoryCacheDuration);
        return available;
    }

    public async Task<string?> NoPermissionReasonAsync(ContentInventoryItemKind kind, ContentSyncScope scope, CancellationToken cancellationToken)
    {
        if (kind == ContentInventoryItemKind.WebPage)
        {
            return await scopeAccess.CanDeletePagesAsync(scope, cancellationToken)
                ? null
                : "You don't have the Delete permission for pages in this channel here.";
        }

        return await scopeAccess.CanDeleteInWorkspaceAsync(scope.Id, cancellationToken)
            ? null
            : "You don't have the Delete permission for Content hub in this workspace here.";
    }

    private string TargetName => ContentSyncRules.InstanceName(ContentSyncRules.TargetName(settings.Source.TargetUrl), options.Value.TargetLabel);

    /// <summary>A row of the plan, with what deleting it needs.</summary>
    private sealed record PlannedRow(string RowId, Guid Guid, string LanguageName, DeleteOnTargetDialogRow Dialog, Guid? RedirectToPageGuid);

    public async Task<DeleteOnTargetDialogPlan> PlanAsync(
        ContentInventoryItemKind kind, ContentSyncScope scope, IReadOnlyList<string> rowIds, CancellationToken cancellationToken)
    {
        var (planned, failure) = await PlanRowsAsync(kind, scope, rowIds, cancellationToken);
        return new DeleteOnTargetDialogPlan(
            [.. planned.Select(row => row.Dialog).OrderBy(row => row.State == Refused)],
            // A ticked child under its ticked parent is one of the parent's child pages: counted once.
            planned.Where(row => row.Dialog.State == Goes).Sum(row => 1 + row.Dialog.ChildPages.Count),
            failure);
    }

    public async Task<DeleteOnTargetDialogResult> DeleteAsync(
        ContentInventoryItemKind kind, ContentSyncScope scope, IReadOnlyList<string> rowIds, CancellationToken cancellationToken)
    {
        var (planned, failure) = await PlanRowsAsync(kind, scope, rowIds, cancellationToken);
        if (failure is not null)
        {
            return new DeleteOnTargetDialogResult(false, failure, []);
        }

        var going = planned.Where(row => row.Dialog.State == Goes).ToList();
        if (going.Count == 0)
        {
            return new DeleteOnTargetDialogResult(false, "Nothing selected can be moved to the recycle bin on the target.", [.. planned.Select(row => row.Dialog)]);
        }

        string userName = (await userAccessor.Get()).UserName;
        bool pages = kind == ContentInventoryItemKind.WebPage;
        var request = new DeleteOnTargetRequest(
            userName,
            [.. going.Select(row => new DeleteOnTargetRow(row.Guid, row.LanguageName, pages, row.RedirectToPageGuid))]);

        IReadOnlyList<DeleteOnTargetResultRow>? results;
        try
        {
            results = await client.DeleteOnTargetAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            eventLogService.LogException(EventSource, "DELETEONTARGETFAILED", ex);
            results = null;
        }

        if (results is null)
        {
            eventLogService.LogError(EventSource, "DELETEONTARGETFAILED", $"Delete on target by {userName}: {TargetName} didn't answer. Nothing is known to be deleted.");
            return new DeleteOnTargetDialogResult(false, $"{TargetName} didn't answer, so it's not known what was moved to the recycle bin. Refresh the list to see.", []);
        }

        // The target's list changed: the next load fetches it again.
        inventoryCache.Clear();

        var byRow = results.ToDictionary(result => ContentSyncRules.RowId(result.Guid, result.LanguageName).ToLowerInvariant());
        var parentsDeleted = going
            .Where(row => byRow.TryGetValue(row.RowId.ToLowerInvariant(), out var result) && result.Deleted)
            .SelectMany(row => row.Dialog.ChildPages)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var outcome = planned.Select(row =>
        {
            if (row.Dialog.State == WithParent)
            {
                return row.Dialog with { Notes = [parentsDeleted.Contains(row.Dialog.Name) ? "Moved with its parent page." : "Not moved: its parent page wasn't."] };
            }

            if (row.Dialog.State == Refused)
            {
                return row.Dialog;
            }

            if (!byRow.TryGetValue(row.RowId.ToLowerInvariant(), out var result) || !result.Deleted)
            {
                return row.Dialog with { State = Refused, Reason = result?.Reason ?? "The target didn't say." };
            }

            return row.Dialog with { Notes = result.Reason is null ? [] : [result.Reason] };
        }).ToList();

        // With the child pages that went with them, as the dialog counted before deleting.
        int deleted = going
            .Where(row => byRow.TryGetValue(row.RowId.ToLowerInvariant(), out var result) && result.Deleted)
            .Sum(row => 1 + row.Dialog.ChildPages.Count);
        int failed = going.Count - going.Count(row => byRow.TryGetValue(row.RowId.ToLowerInvariant(), out var result) && result.Deleted);
        Log(userName, scope, outcome, deleted, failed);

        string message = failed == 0
            ? $"Moved to the recycle bin on {TargetName}: {Count(deleted, pages)}."
            : $"Moved to the recycle bin on {TargetName}: {Count(deleted, pages)}. {failed} couldn't be moved; the panel says why.";
        return new DeleteOnTargetDialogResult(failed == 0, message, outcome);
    }

    private static string Count(int count, bool pages) => $"{count} {(pages ? "page" : "item")}{(count == 1 ? string.Empty : "s")}";

    private void Log(string userName, ContentSyncScope scope, IReadOnlyList<DeleteOnTargetDialogRow> rows, int deleted, int failed)
    {
        var text = new StringBuilder()
            .AppendLine($"Delete on target by {userName}, from {scope.DisplayName}, on {TargetName}: {deleted} deleted into its recycle bin, {failed} not.");
        foreach (var row in rows)
        {
            text.AppendLine($"- {row.Name}: {(row.State == Refused ? "not deleted. " + row.Reason : string.Join(" ", row.Notes))}");
        }

        if (failed == 0)
        {
            eventLogService.LogInformation(EventSource, "DELETEONTARGET", text.ToString());
        }
        else
        {
            eventLogService.LogError(EventSource, "DELETEONTARGETFAILED", text.ToString());
        }
    }

    private async Task<(IReadOnlyList<PlannedRow> Rows, string? Failure)> PlanRowsAsync(
        ContentInventoryItemKind kind, ContentSyncScope scope, IReadOnlyList<string> rowIds, CancellationToken cancellationToken)
    {
        bool pages = kind == ContentInventoryItemKind.WebPage;
        var requested = rowIds.Select(ContentSyncRules.ParseRowId).OfType<(Guid Guid, string LanguageName)>().Distinct().ToList();
        if (requested.Count > DeleteOnTargetLimits.MaxRows)
        {
            return ([], $"Move at most {DeleteOnTargetLimits.MaxRows} at a time.");
        }

        if (!await IsAvailableAsync(cancellationToken))
        {
            return ([], $"{TargetName} doesn't allow Move to recycle bin on target.");
        }

        string? noPermission = await NoPermissionReasonAsync(kind, scope, cancellationToken);
        bool allowed = noPermission is null;

        var planned = new List<PlannedRow>();
        var candidates = new List<(Guid Guid, string LanguageName, ContentSyncStatusItem Item)>();

        foreach (var language in requested.GroupBy(row => row.LanguageName.ToLowerInvariant()))
        {
            string languageName = language.First().LanguageName;
            var status = pages
                ? await statusService.GetWebPageSyncStatusAsync(scope.Name, languageName, forceRefresh: false, cancellationToken)
                : await statusService.GetContentHubSyncStatusAsync(scope.Name, languageName, forceRefresh: false, cancellationToken);
            if (!status.TargetAvailable)
            {
                return ([], $"{TargetName} couldn't be reached, so nothing was moved. Try again later.");
            }

            var items = status.Items.ToDictionary(item => item.Guid);
            var here = await ExistingHereAsync(pages, [.. language.Select(row => row.Guid)], languageName, cancellationToken);
            foreach (var (guid, _) in language)
            {
                var item = items.GetValueOrDefault(guid);
                string name = item is null ? guid.ToString() : ContentSyncStatusListingSupport.DisplayName(item);
                string rowId = ContentSyncRules.RowId(guid, languageName);

                string? reason = null;
                if (item?.Remote is null)
                {
                    reason = "It isn't on the target any more.";
                }
                else if (item.Local is not null || here.Contains(guid))
                {
                    reason = "It's on this instance; only items that aren't here can be moved to the recycle bin on the target.";
                }
                else if (!allowed)
                {
                    reason = noPermission;
                }

                if (reason is not null)
                {
                    planned.Add(new PlannedRow(rowId, guid, languageName, new DeleteOnTargetDialogRow(rowId, name, Refused, reason, [], []), null));
                }
                else
                {
                    candidates.Add((guid, languageName, item!));
                }
            }
        }

        if (candidates.Count == 0)
        {
            return (planned, null);
        }

        string userName = (await userAccessor.Get()).UserName;
        IReadOnlyList<DeleteOnTargetPlanRow>? targetPlan;
        try
        {
            targetPlan = await client.PlanDeleteOnTargetAsync(
                new DeleteOnTargetRequest(userName, [.. candidates.Select(row => new DeleteOnTargetRow(row.Guid, row.LanguageName, pages))]),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            eventLogService.LogException(EventSource, "DELETEONTARGET", ex);
            targetPlan = null;
        }

        if (targetPlan is null)
        {
            return ([], $"{TargetName} didn't answer, so nothing was moved. Try again later.");
        }

        var targetRows = targetPlan.ToDictionary(row => (row.Guid, row.LanguageName.ToLowerInvariant()));
        var languages = pages
            ? (await languageInfoProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
                .ToDictionary(language => language.ContentLanguageName, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (var (guid, languageName, item) in candidates)
        {
            string rowId = ContentSyncRules.RowId(guid, languageName);
            string name = ContentSyncStatusListingSupport.DisplayName(item);
            if (!targetRows.TryGetValue((guid, languageName.ToLowerInvariant()), out var target) || !target.CanDelete)
            {
                planned.Add(new PlannedRow(rowId, guid, languageName,
                    new DeleteOnTargetDialogRow(rowId, name, Refused, target?.Reason ?? "The target didn't say.", [], []), null));
                continue;
            }

            name = target.TreePath ?? target.Name ?? name;
            var notes = new List<string>();
            Guid? redirect = null;

            if (pages)
            {
                // Child pages that are still here would lose their parent on the target.
                var childrenHere = await ExistingHereAsync(pages: true, [.. target.PagesThatGo.Select(page => page.Guid)], languageName: null, cancellationToken);
                if (childrenHere.Count > 0)
                {
                    planned.Add(new PlannedRow(rowId, guid, languageName, new DeleteOnTargetDialogRow(
                        rowId, name, Refused,
                        $"{childrenHere.Count} of its child pages {(childrenHere.Count == 1 ? "is" : "are")} still on this instance.",
                        [], []), null));
                    continue;
                }

                (redirect, string visitors) = await RedirectAsync(scope, languageName, target, languages!, cancellationToken);
                notes.Add(visitors);
            }

            string whole = "the whole item is";
            if (pages)
            {
                whole = target.PagesThatGo.Count > 0 ? "the page and its child pages are" : "the whole page is";
            }

            notes.Add(target.IsLastLanguage
                ? $"Last language variant on the target: {whole} moved to the recycle bin."
                : "Other language variants stay on the target.");
            if (target.LockedBy is { } lockedBy)
            {
                notes.Add($"{lockedBy} is editing it on the target (locked); moving it to the recycle bin releases the lock.");
            }

            if (target.UsedIn > 0)
            {
                notes.Add($"Used in {target.UsedIn} item{(target.UsedIn == 1 ? string.Empty : "s")} on the target.");
            }

            planned.Add(new PlannedRow(rowId, guid, languageName, new DeleteOnTargetDialogRow(
                rowId, name, Goes, null, notes, [.. target.PagesThatGo.Select(page => page.TreePath)]), redirect));
        }

        // A ticked child of a ticked page goes with it, once.
        var withParents = planned
            .Where(row => row.Dialog.State == Goes)
            .SelectMany(row => row.Dialog.ChildPages)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        planned = [.. planned.Select(row => row.Dialog.State == Goes && withParents.Contains(row.Dialog.Name)
            ? row with { Dialog = row.Dialog with { State = WithParent, Notes = ["Moved with its parent page."] } }
            : row)];

        int pageCount = planned.Where(row => row.Dialog.State == Goes).Sum(row => 1 + row.Dialog.ChildPages.Count);
        if (pages && pageCount > DeleteOnTargetLimits.MaxPages)
        {
            return ([], $"That's {pageCount} pages with their child pages; move at most {DeleteOnTargetLimits.MaxPages} at a time.");
        }

        return (planned, null);
    }

    private const string WebPageObjectType = "cms.webpageitem";
    private const string ContentItemObjectType = "cms.contentitem";
    private const string MetadataObjectType = "cms.contentitemlanguagemetadata";
    private const string FormerUrlObjectType = "cms.webpageformerurlpath";

    // The GUIDs that are on this instance: in that language, or in any language when it's null. Checked in
    // the database, so an item in a channel or workspace the editor can't see still counts as here.
    private async Task<IReadOnlySet<Guid>> ExistingHereAsync(bool pages, IReadOnlyList<Guid> guids, string? languageName, CancellationToken cancellationToken)
    {
        var found = new HashSet<Guid>();
        if (guids.Count == 0)
        {
            return found;
        }

        int? languageId = null;
        if (languageName is not null)
        {
            languageId = (await languageInfoProvider.Get()
                .WhereEquals(nameof(ContentLanguageInfo.ContentLanguageName), languageName)
                .TopN(1)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault()?.ContentLanguageID ?? -1;
        }

        foreach (var batch in guids.Chunk(500))
        {
            var query = pages
                ? new ObjectQuery(WebPageObjectType).Columns("WebPageItemGUID", "WebPageItemContentItemID").WhereIn("WebPageItemGUID", batch.ToList())
                : new ObjectQuery(ContentItemObjectType).Columns("ContentItemGUID", "ContentItemID").WhereIn("ContentItemGUID", batch.ToList());
            var rows = (await query.GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
                .ToDictionary(
                    row => Convert.ToInt32(row.GetValue(pages ? "WebPageItemContentItemID" : "ContentItemID")),
                    row => (Guid)row.GetValue(pages ? "WebPageItemGUID" : "ContentItemGUID"));
            if (rows.Count == 0)
            {
                continue;
            }

            if (languageId is null)
            {
                found.UnionWith(rows.Values);
                continue;
            }

            var inLanguage = await new ObjectQuery(MetadataObjectType)
                .Column("ContentItemLanguageMetadataContentItemID")
                .WhereIn("ContentItemLanguageMetadataContentItemID", rows.Keys.ToList())
                .WhereEquals("ContentItemLanguageMetadataContentLanguageID", languageId)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);
            found.UnionWith(inLanguage.Select(row => rows[Convert.ToInt32(row.GetValue("ContentItemLanguageMetadataContentItemID"))]));
        }

        return found;
    }

    // The redirect the page had when it was deleted here: Kentico keeps it as a former URL with the deleted
    // page's path, pointing to the chosen page. The target gets the same one when that page is there too.
    private async Task<(Guid? Redirect, string Visitors)> RedirectAsync(
        ContentSyncScope channel, string languageName, DeleteOnTargetPlanRow target, IReadOnlyDictionary<string, ContentLanguageInfo> languages, CancellationToken cancellationToken)
    {
        string noRedirect = target.FallbackLanguage is { } fallback
            ? $"After removal: visitors get the page in the fallback language ({LanguageDisplayName(languages, fallback)})."
            : "After removal: visitors get a 404 error.";

        if (string.IsNullOrEmpty(target.UrlPath) || !languages.TryGetValue(languageName, out var language))
        {
            return (null, noRedirect);
        }

        var formerUrl = (await new ObjectQuery(FormerUrlObjectType)
                .Column("WebPageFormerUrlPathWebPageItemID")
                .WhereEquals("WebPageFormerUrlPath", target.UrlPath)
                .WhereEquals("WebPageFormerUrlPathContentLanguageID", language.ContentLanguageID)
                .WhereEquals("WebPageFormerUrlPathWebsiteChannelID", channel.Id)
                .WhereTrue("WebPageFormerUrlPathIsRedirect")
                .TopN(1)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (formerUrl?.GetValue("WebPageFormerUrlPathWebPageItemID") is not int redirectId)
        {
            return (null, noRedirect);
        }

        var redirectPage = (await new ObjectQuery(WebPageObjectType)
                .Columns("WebPageItemGUID", "WebPageItemTreePath")
                .WhereEquals("WebPageItemID", redirectId)
                .TopN(1)
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).FirstOrDefault();
        if (redirectPage is null)
        {
            return (null, noRedirect);
        }

        var redirectGuid = (Guid)redirectPage.GetValue("WebPageItemGUID");
        string redirectPath = (string)redirectPage.GetValue("WebPageItemTreePath");
        var status = await statusService.GetWebPageSyncStatusAsync(channel.Name, languageName, forceRefresh: false, cancellationToken);
        bool onTarget = status.Items.Any(item => item.Guid == redirectGuid && item.Remote is not null);

        return onTarget
            ? (redirectGuid, $"After removal: redirect to {redirectPath}, as chosen when it was moved to the recycle bin here.")
            : (null, $"Here it redirects to {redirectPath}, which isn't on the target. {noRedirect}");
    }

    private static string LanguageDisplayName(IReadOnlyDictionary<string, ContentLanguageInfo> languages, string languageName) =>
        languages.TryGetValue(languageName, out var language) ? language.ContentLanguageDisplayName : languageName;
}
