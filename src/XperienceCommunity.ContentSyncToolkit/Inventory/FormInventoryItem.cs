namespace XperienceCommunity.ContentSyncToolkit.Inventory;

/// <summary>A form field, as the Forms tab names it when a sync would remove it.</summary>
/// <param name="Guid">The field's GUID in the form definition, the same on every instance the form was synced to.</param>
/// <param name="Name">The field's column name.</param>
/// <param name="Caption">The field's label in the form, or <see langword="null"/> when it has none.</param>
public sealed record FormInventoryField(Guid Guid, string Name, string? Caption);

/// <summary>
/// A form's identity and what Content Sync transfers of it, reduced to a fingerprint. Carries no
/// submissions or other data. See docs/specs/forms-tab.md.
/// </summary>
/// <param name="Guid">The form's <c>FormGUID</c>, which Content Sync keeps on the target.</param>
/// <param name="Id">The form's <c>FormID</c> on the instance that answered, for links to its Forms application.</param>
/// <param name="Name">The form's code name.</param>
/// <param name="DisplayName">The form's display name.</param>
/// <param name="WorkspaceName">
/// The form's workspace code name, from Xperience <c>31.11.0</c>; <see langword="null"/> on earlier versions,
/// where forms have no workspace.
/// </param>
/// <param name="LastModified">
/// When the form was last modified, in UTC. On a target, the time it was last restored: Content Sync
/// sets it then, so it can't tell whether the form is in sync.
/// </param>
/// <param name="Fingerprint">
/// A hash of what Content Sync transfers (see <see cref="FormFingerprint"/>): equal on both instances when
/// the form is in sync.
/// </param>
/// <param name="Fields">The form's fields, without its primary key.</param>
public sealed record FormInventoryItem(
    Guid Guid,
    int Id,
    string Name,
    string DisplayName,
    string? WorkspaceName,
    DateTime LastModified,
    string Fingerprint,
    IReadOnlyList<FormInventoryField> Fields)
{
    /// <summary>The form's <c>WorkspaceID</c> on the instance that answered, from <c>31.11.0</c>; for links to its Forms application.</summary>
    public int? WorkspaceId { get; init; }
}
