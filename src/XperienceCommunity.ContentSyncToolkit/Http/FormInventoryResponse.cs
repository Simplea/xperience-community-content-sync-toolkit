using XperienceCommunity.ContentSyncToolkit.Inventory;

namespace XperienceCommunity.ContentSyncToolkit.Http;

/// <summary>The target's answer to the <c>forms</c> endpoint: every form it has. See docs/specs/forms-tab.md.</summary>
/// <param name="SchemaVersion">The toolkit's schema version on the target (see <see cref="ContentInventoryResponse"/>).</param>
/// <param name="GeneratedAtUtc">When the target answered.</param>
/// <param name="Forms">The target's forms.</param>
public sealed record FormInventoryResponse(int SchemaVersion, DateTimeOffset GeneratedAtUtc, IReadOnlyList<FormInventoryItem> Forms);

/// <summary>
/// The source's attempt to fetch the target's forms. As with <see cref="ContentInventoryFetchResult"/>, a failed
/// fetch has no forms, and must never be read as a target without forms.
/// </summary>
/// <param name="Status">Whether the target answered.</param>
/// <param name="Forms">The target's forms, on success.</param>
/// <param name="EndpointMissing">The target answered 404: its toolkit is older than the Forms tab.</param>
public sealed record FormInventoryFetchResult(ContentInventoryFetchStatus Status, IReadOnlyList<FormInventoryItem> Forms, bool EndpointMissing = false)
{
    public static FormInventoryFetchResult Success(IReadOnlyList<FormInventoryItem> forms) => new(ContentInventoryFetchStatus.Success, forms);

    public static FormInventoryFetchResult Failed(ContentInventoryFetchStatus status, bool endpointMissing = false) => new(status, [], endpointMissing);
}
