using XperienceCommunity.ContentSyncToolkit.Inventory;
using XperienceCommunity.ContentSyncToolkit.Sync;
using XperienceCommunity.ContentSyncToolkit.SyncStatus;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>What the Forms tab's list needs, apart from the page: filtering, sorting, texts and links.</summary>
internal static class ContentSyncFormsListing
{
    // Column names double as the sort values the listing sends back.
    public const string NameColumn = "name";
    public const string StatusColumn = "status";
    public const string LastModifiedColumn = "lastModified";

    /// <summary>The statuses a form can have, in listing order: what a sync creates or updates, what only the target has, what's done.</summary>
    public static IReadOnlyList<ContentSyncStatus> StatusOrder { get; } =
        [ContentSyncStatus.New, ContentSyncStatus.Changed, ContentSyncStatus.OnlyOnTarget, ContentSyncStatus.InSync];

    /// <summary>The Status column's tooltip. Its markup is HTML.</summary>
    public const string StatusLegend =
        "What a sync from here would do on the target:<br>"
        + "<strong>New</strong>: create the form.<br>"
        + "<strong>Changed</strong>: update it to the form here. Hover it to see fields a sync would remove.<br>"
        + "<strong>Only on target</strong>: nothing; Content Sync can't delete it.<br>"
        + "<strong>In sync</strong>: nothing; the target has the same form.";

    public const string LastModifiedTooltip =
        "When the form was last changed on this instance, in your time zone. For forms only on the target, when it was last changed or restored there.";

    /// <summary>The list's request, from the listing's settings and filters.</summary>
    internal sealed record Request(
        IReadOnlySet<string> Statuses, bool HideInSync, string? SearchTerm, string? SortBy, bool SortDescending, int PageSize, int Page);

    /// <summary>The forms to list on the requested page, and how many match in all.</summary>
    public static (IReadOnlyList<FormSyncStatusItem> Items, int TotalCount) Apply(IEnumerable<FormSyncStatusItem> items, Request request)
    {
        var matching = items
            .Where(item => !request.HideInSync || item.Status != ContentSyncStatus.InSync)
            .Where(item => request.Statuses.Count == 0 || request.Statuses.Contains(item.Status.ToString()))
            .Where(item => string.IsNullOrWhiteSpace(request.SearchTerm) || item.DisplayName.Contains(request.SearchTerm.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var sorted = Sort(matching, request.SortBy, request.SortDescending).ToList();
        var page = request.PageSize <= 0
            ? sorted
            : [.. sorted.Skip((Math.Max(request.Page, 1) - 1) * request.PageSize).Take(request.PageSize)];

        return (page, matching.Count);
    }

    // By status in listing order unless another column is chosen; then by name, so the order is stable.
    private static IEnumerable<FormSyncStatusItem> Sort(IEnumerable<FormSyncStatusItem> items, string? sortBy, bool descending)
    {
        var sorted = sortBy?.ToLowerInvariant() switch
        {
            "name" => Order(items, item => item.DisplayName, descending, StringComparer.CurrentCultureIgnoreCase),
            "lastmodified" => Order(items, LastModified, descending, Comparer<DateTime?>.Default),
            _ => Order(items, item => StatusRank(item.Status), descending, Comparer<int>.Default),
        };

        return sorted.ThenBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase);
    }

    private static IOrderedEnumerable<FormSyncStatusItem> Order<TKey>(
        IEnumerable<FormSyncStatusItem> items, Func<FormSyncStatusItem, TKey> key, bool descending, IComparer<TKey> comparer) =>
        descending ? items.OrderByDescending(key, comparer) : items.OrderBy(key, comparer);

    private static int StatusRank(ContentSyncStatus status)
    {
        int rank = StatusOrder.ToList().IndexOf(status);
        return rank < 0 ? StatusOrder.Count : rank;
    }

    /// <summary>This instance's last change, or the target's for a form only there.</summary>
    public static DateTime? LastModified(FormSyncStatusItem item) => (item.Local ?? item.Remote)?.LastModified;

    /// <summary>The status tag's tooltip. A Changed form names the fields a sync would remove, with their data.</summary>
    public static string StatusTooltip(FormSyncStatusItem item, string targetName) => item.Status switch
    {
        ContentSyncStatus.New => $"Only on this instance. A sync creates it on {targetName}.",
        ContentSyncStatus.Changed when item.RemovedFields.Count > 0 =>
            $"{targetName} has a different version. Syncing removes these fields and the data submitted in them on {targetName}: {FormSyncActionService.FieldList(item.RemovedFields)}.",
        ContentSyncStatus.Changed => $"{targetName} has a different version. A sync updates it to the form here.",
        ContentSyncStatus.OnlyOnTarget => $"Only on {targetName}. Content Sync can't delete it: delete it there if it isn't needed.",
        ContentSyncStatus.InSync => $"{targetName} has the same form.",

        // Statuses forms don't have.
        ContentSyncStatus.Unpublished or ContentSyncStatus.Moved or ContentSyncStatus.Reordered or ContentSyncStatus.NotPublished or _ => string.Empty,
    };

    /// <summary>
    /// A form in Xperience's Forms application, below the admin path: <c>/forms/list/3</c>, or from
    /// <c>31.11.0</c>, where forms belong to workspaces, <c>/forms/1/list/3</c>. The same on both instances.
    /// </summary>
    public static string FormPath(int? workspaceId, int formId) =>
        workspaceId is int workspace ? $"/forms/{workspace}/list/{formId}" : $"/forms/list/{formId}";

    /// <summary>The form's workspace on this instance, by its code name; 0 before <c>31.11.0</c>.</summary>
    public static int LocalWorkspaceId(FormInventoryItem form, IReadOnlyDictionary<string, int> workspaceIdsByName) =>
        form.WorkspaceName is { } name ? workspaceIdsByName.GetValueOrDefault(name, -1) : 0;
}
