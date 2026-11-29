using Microsoft.Extensions.Options;

using XperienceCommunity.ContentSyncToolkit.Http;
using XperienceCommunity.ContentSyncToolkit.Inventory;

namespace XperienceCommunity.ContentSyncToolkit.SyncStatus;

/// <summary>One form's status. See docs/specs/forms-tab.md.</summary>
/// <param name="Guid">The form's <c>FormGUID</c>.</param>
/// <param name="Status"><see cref="ContentSyncStatus.New"/>, <see cref="ContentSyncStatus.Changed"/>, <see cref="ContentSyncStatus.OnlyOnTarget"/> or <see cref="ContentSyncStatus.InSync"/>.</param>
/// <param name="Local">This instance's form, unless it's only on the target.</param>
/// <param name="Remote">The target's form, unless it's new.</param>
internal sealed record FormSyncStatusItem(Guid Guid, ContentSyncStatus Status, FormInventoryItem? Local, FormInventoryItem? Remote)
{
    /// <summary>The target's fields that syncing removes, with the data submitted in them: only for a Changed form.</summary>
    public IReadOnlyList<FormInventoryField> RemovedFields { get; init; } = [];

    /// <summary>The name to show: this instance's, or the target's for a form only there.</summary>
    public string DisplayName => (Local ?? Remote)!.DisplayName;
}

/// <summary>Whether the Forms tab could compare.</summary>
internal enum FormSyncStatusAvailability
{
    Available,

    /// <summary>The target couldn't be reached or refused the request.</summary>
    TargetUnavailable,

    /// <summary>The target answered 404: its toolkit is older than the Forms tab.</summary>
    TargetOutdated,
}

/// <summary>The forms of both instances, compared; no items unless <see cref="Availability"/> is Available.</summary>
internal sealed record FormSyncStatusResult(FormSyncStatusAvailability Availability, IReadOnlyList<FormSyncStatusItem> Items);

/// <summary>Compares forms by GUID and fingerprint.</summary>
internal static class FormSyncStatusComparer
{
    public static IReadOnlyList<FormSyncStatusItem> Compare(IReadOnlyList<FormInventoryItem> local, IReadOnlyList<FormInventoryItem> remote)
    {
        var remoteByGuid = remote.GroupBy(form => form.Guid).ToDictionary(group => group.Key, group => group.First());
        var items = new List<FormSyncStatusItem>();

        foreach (var form in local.DistinctBy(form => form.Guid))
        {
            if (!remoteByGuid.Remove(form.Guid, out var target))
            {
                items.Add(new FormSyncStatusItem(form.Guid, ContentSyncStatus.New, form, null));
                continue;
            }

            items.Add(string.Equals(form.Fingerprint, target.Fingerprint, StringComparison.OrdinalIgnoreCase)
                ? new FormSyncStatusItem(form.Guid, ContentSyncStatus.InSync, form, target)
                : new FormSyncStatusItem(form.Guid, ContentSyncStatus.Changed, form, target)
                {
                    RemovedFields = FormFingerprint.RemovedFields(form.Fields, target.Fields),
                });
        }

        items.AddRange(remoteByGuid.Values.Select(form => new FormSyncStatusItem(form.Guid, ContentSyncStatus.OnlyOnTarget, null, form)));
        return items;
    }
}

/// <summary>The Forms tab's comparison, with the target's forms cached as the other tabs' lists are.</summary>
internal interface IFormSyncStatusService
{
    public Task<FormSyncStatusResult> GetFormSyncStatusAsync(bool forceRefresh, CancellationToken cancellationToken);
}

internal sealed class FormSyncStatusService(
    ILocalFormInventoryService localFormInventoryService,
    IContentInventoryClient inventoryClient,
    IContentInventoryCache cache,
    IOptions<ContentSyncToolkitOptions> options) : IFormSyncStatusService
{
    public async Task<FormSyncStatusResult> GetFormSyncStatusAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (forceRefresh || !cache.TryGetForms(out var remote))
        {
            var fetched = await inventoryClient.GetFormsAsync(cancellationToken);
            if (fetched.Status != ContentInventoryFetchStatus.Success)
            {
                return new FormSyncStatusResult(
                    fetched.EndpointMissing ? FormSyncStatusAvailability.TargetOutdated : FormSyncStatusAvailability.TargetUnavailable, []);
            }

            remote = fetched.Forms;
            cache.SetForms(remote, options.Value.InventoryCacheDuration);
        }

        // This instance's forms are read fresh, as the other tabs read their items.
        var local = await localFormInventoryService.GetFormsAsync(cancellationToken);
        return new FormSyncStatusResult(FormSyncStatusAvailability.Available, FormSyncStatusComparer.Compare(local, remote));
    }
}
