namespace XperienceCommunity.ContentSyncToolkit;

/// <summary>
/// The toolkit's own settings. The toolkit complements Xperience's Content Sync and has no source
/// or target configuration of its own: where the target is, the shared secret, and whether this
/// instance is a source or a target all come from Xperience's
/// <c>CMS.ContentSynchronization.ContentSynchronizationOptions</c> (see
/// <see cref="IContentSyncToolkitSettings"/>). Only what Content Sync has no equivalent for is
/// configured here.
/// </summary>
public sealed class ContentSyncToolkitOptions
{
    /// <summary>
    /// Timeout applied to inventory requests sent to the target instance.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a fetched remote inventory is cached before a repeat request re-fetches it. Local
    /// inventory is never cached; only the cross-instance call is.
    /// </summary>
    public TimeSpan InventoryCacheDuration { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Where editors open the target's administration, for links to items that exist only on the
    /// target. Defaults to <c>{TargetUrl}/admin</c>, from Content Sync's source settings; set it
    /// when that address isn't one editors' browsers can reach.
    /// </summary>
    public string? TargetAdminUrl { get; set; }

    /// <summary>
    /// Whether pages in a different position among their siblings on the target show as Reordered.
    /// Off by default: the order only matters on a site that displays pages in tree order, such as
    /// a menu built from the page tree, and a partial sync often changes it. Turn it on for such a
    /// site. A page under a different parent always shows as Moved.
    /// </summary>
    public bool ComparePageOrder { get; set; }

    /// <summary>
    /// Whether the status pages offer Sync actions: a Sync button per row, and Sync for the selected rows. On by
    /// default; editors also need Xperience's Synchronize permission for the workspace or the pages.
    /// Turn it off to keep the status pages read-only. See docs/specs/sync-actions.md.
    /// </summary>
    public bool SyncActions { get; set; } = true;

    /// <summary>
    /// Whether switching the channel, workspace or language in the status lists' top bar loads the whole
    /// page again. Off by default: the lists switch without a reload and keep Content synchronization's
    /// left menu, through the administration's own navigation. Turn it on if a Kentico update breaks
    /// that (the left menu disappears after a switch) until the toolkit adapts. See
    /// docs/specs/header-dropdowns.md.
    /// </summary>
    public bool FullReloadOnSwitch { get; set; }

    /// <summary>
    /// A name for this instance, such as "Staging", shown with its host at the top of the status pages.
    /// Optional; without it the host alone is shown. See docs/specs/target-banner.md.
    /// </summary>
    public string? InstanceLabel { get; set; }

    /// <summary>
    /// A name for the target, such as "Production", shown with its host at the top of the status pages
    /// and in the Sync confirmations. Optional; without it the host alone is shown.
    /// </summary>
    public string? TargetLabel { get; set; }

    /// <summary>
    /// Whether the status pages show the Feedback link next to the instances, and the one-time line
    /// after an editor's first completed sync of each version. Both are plain links to the toolkit's
    /// GitHub Discussions; nothing is sent. Defaults to <see langword="true"/>. See
    /// docs/specs/route-chip-and-feedback.md.
    /// </summary>
    public bool FeedbackLinks { get; set; } = true;

    /// <summary>
    /// On a target: whether a source's status pages may delete items that are only here (Delete on
    /// target), into this instance's recycle bin. Off by default. Only for a user with the same user name
    /// here, with the permissions Kentico requires to delete the item here, and only on Xperience 30.12.0
    /// and later. See docs/specs/delete-on-target.md.
    /// </summary>
    public bool DeleteFromSource { get; set; }
}
