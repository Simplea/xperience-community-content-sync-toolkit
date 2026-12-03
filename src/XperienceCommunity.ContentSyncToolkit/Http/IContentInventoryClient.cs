namespace XperienceCommunity.ContentSyncToolkit.Http;

/// <summary>
/// Calls the target instance's inventory endpoint. Requires Xperience's Content Sync source settings
/// (enabled, with a target URL); every implementation must fail fast with a clear error if they're
/// missing, rather than silently reporting the target as unreachable.
/// </summary>
public interface IContentInventoryClient
{
    public Task<ContentInventoryFetchResult> GetWebPagesAsync(string channelName, string languageName, CancellationToken cancellationToken);

    public Task<ContentInventoryFetchResult> GetContentHubItemsAsync(string workspaceName, string languageName, CancellationToken cancellationToken);

    /// <summary>
    /// The target's content hub items with these GUIDs, in whatever workspace each is. A target on an
    /// older toolkit version doesn't answer it; implementations written before this member existed
    /// report an error.
    /// </summary>
    public Task<ContentInventoryFetchResult> GetContentHubItemsByGuidAsync(
        string languageName, IReadOnlyCollection<Guid> guids, CancellationToken cancellationToken) =>
        Task.FromResult(ContentInventoryFetchResult.Failed(ContentInventoryFetchStatus.Error));

    /// <summary>The target's content types, languages, website channels and workspaces.</summary>
    public Task<RequiredObjectsFetchResult> GetRequiredObjectsAsync(CancellationToken cancellationToken);

    /// <summary>The target's <c>WebPageItemID</c> for each page GUID it has, and its <c>WebsiteChannelID</c>.</summary>
    public Task<TargetItemIdsFetchResult> GetWebPageIdsAsync(
        string channelName, string languageName, IReadOnlyCollection<Guid> guids, CancellationToken cancellationToken);

    /// <summary>The target's <c>ContentItemID</c> for each content item GUID it has, and its <c>WorkspaceID</c>.</summary>
    public Task<TargetItemIdsFetchResult> GetContentItemIdsAsync(
        string workspaceName, string languageName, IReadOnlyCollection<Guid> guids, CancellationToken cancellationToken);

    /// <summary>
    /// The target's forms, for the Forms tab. A target on an older toolkit version answers 404
    /// (<see cref="FormInventoryFetchResult.EndpointMissing"/>); implementations written before this member
    /// existed report an error.
    /// </summary>
    public Task<FormInventoryFetchResult> GetFormsAsync(CancellationToken cancellationToken) =>
        Task.FromResult(FormInventoryFetchResult.Failed(ContentInventoryFetchStatus.Error));

    /// <summary>
    /// Whether the target accepts Delete on target (on there, with a recycle bin). Implementations written
    /// before this member existed say no. See docs/specs/delete-on-target.md.
    /// </summary>
    public Task<bool> CanDeleteOnTargetAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>What deleting the rows on the target would do; <see langword="null"/> if the target didn't answer.</summary>
    public Task<IReadOnlyList<DeleteOnTargetPlanRow>?> PlanDeleteOnTargetAsync(DeleteOnTargetRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeleteOnTargetPlanRow>?>(null);

    /// <summary>Deletes the rows on the target, into its recycle bin; <see langword="null"/> if the target didn't answer.</summary>
    public Task<IReadOnlyList<DeleteOnTargetResultRow>?> DeleteOnTargetAsync(DeleteOnTargetRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeleteOnTargetResultRow>?>(null);
}
