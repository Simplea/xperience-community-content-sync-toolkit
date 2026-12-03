namespace XperienceCommunity.ContentSyncToolkit.Http;

// The wire format of Delete on target, between a source and its target. See docs/specs/delete-on-target.md.

/// <summary>One language version the source asks the target about, or to delete.</summary>
/// <param name="Guid">The row's GUID: <c>WebPageItemGUID</c> for a page, <c>ContentItemGUID</c> for a content item.</param>
/// <param name="LanguageName">The language version.</param>
/// <param name="IsPage">A page (Pages tab) or a content item (Content hub tab).</param>
/// <param name="RedirectToPageGuid">For a page: the page visitors are redirected to, as when it was deleted on the source.</param>
public sealed record DeleteOnTargetRow(Guid Guid, string LanguageName, bool IsPage, Guid? RedirectToPageGuid = null);

/// <summary>What a source sends: who asks, and the rows.</summary>
/// <param name="UserName">The source user's user name; the target checks a user with this name.</param>
/// <param name="Rows">At most <see cref="DeleteOnTargetLimits.MaxRows"/>.</param>
public sealed record DeleteOnTargetRequest(string UserName, IReadOnlyList<DeleteOnTargetRow> Rows);

/// <summary>A page that goes with a deleted page: a child page, in every language it has.</summary>
public sealed record DeleteOnTargetPage(Guid Guid, string TreePath);

/// <summary>What deleting one row would do on the target.</summary>
/// <param name="Guid">The row's GUID.</param>
/// <param name="LanguageName">The language version.</param>
/// <param name="CanDelete">Whether the target would delete it.</param>
/// <param name="Reason">Why not, when it wouldn't.</param>
/// <param name="Name">Its name in that language.</param>
/// <param name="TreePath">For a page, where it is in the tree.</param>
/// <param name="UrlPath">For a page, its URL path in that language, to find the redirect it had on the source.</param>
/// <param name="IsLastLanguage">Its last language on the target: the whole item goes.</param>
/// <param name="UsedIn">How many items use it on the target.</param>
/// <param name="FallbackLanguage">For a page, the language visitors get instead, if any.</param>
/// <param name="PagesThatGo">For a page, the child pages Kentico deletes with it.</param>
/// <param name="LockedBy">Who has it locked on the target, if anyone: Kentico lets it be deleted anyway, which releases the lock.</param>
public sealed record DeleteOnTargetPlanRow(
    Guid Guid,
    string LanguageName,
    bool CanDelete,
    string? Reason,
    string? Name,
    string? TreePath,
    string? UrlPath,
    bool IsLastLanguage,
    int UsedIn,
    string? FallbackLanguage,
    IReadOnlyList<DeleteOnTargetPage> PagesThatGo,
    string? LockedBy = null);

/// <summary>The target's plan, row by row.</summary>
public sealed record DeleteOnTargetPlanResponse(int SchemaVersion, IReadOnlyList<DeleteOnTargetPlanRow> Rows);

/// <summary>What happened to one row.</summary>
/// <param name="Guid">The row's GUID.</param>
/// <param name="LanguageName">The language version.</param>
/// <param name="Deleted">Whether it's in the target's recycle bin now.</param>
/// <param name="Reason">Why not, or a note (a redirect that couldn't be set).</param>
public sealed record DeleteOnTargetResultRow(Guid Guid, string LanguageName, bool Deleted, string? Reason);

/// <summary>The target's results, row by row.</summary>
public sealed record DeleteOnTargetResponse(int SchemaVersion, IReadOnlyList<DeleteOnTargetResultRow> Rows);

/// <summary>That the target accepts Delete on target: it's on there, and it has a recycle bin.</summary>
public sealed record DeleteOnTargetCapabilityResponse(int SchemaVersion, bool Enabled);

/// <summary>Limits on one request, as Kentico recommends deleting pages individually.</summary>
public static class DeleteOnTargetLimits
{
    /// <summary>The most rows one request may ask about.</summary>
    public const int MaxRows = 100;

    /// <summary>The most pages one request may delete, counting the child pages that go with them.</summary>
    public const int MaxPages = 200;
}
