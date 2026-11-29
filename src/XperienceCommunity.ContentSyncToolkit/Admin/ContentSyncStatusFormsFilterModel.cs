using Kentico.Xperience.Admin.Base.Filters;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>
/// The Forms tab's filters: the statuses a form can have, and Hide forms in sync. Read back by property
/// name, as the other tabs' filters are. See docs/specs/forms-tab.md.
/// </summary>
internal sealed class ContentSyncStatusFormsFilterModel
{
    [CheckBoxComponent(Label = "Hide forms in sync", Order = 15)]
    public bool HideInSync { get; set; }

    [GeneralSelectorComponent(dataProviderType: typeof(ContentSyncFormStatusOptionsDataProvider), Label = "Status", Placeholder = "All", Order = 20)]
    [FilterCondition(BuilderType = typeof(ContentSyncStatusMultiValueConditionBuilder))]
    public IEnumerable<string>? Status { get; set; }
}

/// <summary>The Forms tab's Status options: the four statuses a form can have, in listing order.</summary>
internal sealed class ContentSyncFormStatusOptionsDataProvider : IGeneralSelectorDataProvider
{
    internal static IReadOnlyList<(string Value, string Text)> Options { get; } =
        [.. ContentSyncFormsListing.StatusOrder.Select(status => (status.ToString(), ContentSyncStatusListingSupport.StatusLabel(status)))];

    public Task<PagedSelectListItems<string>> GetItemsAsync(string searchTerm, int pageIndex, CancellationToken cancellationToken) =>
        Task.FromResult(new PagedSelectListItems<string>
        {
            NextPageAvailable = false,
            Items = Options
                .Where(option => string.IsNullOrEmpty(searchTerm) || option.Text.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))
                .Select(option => new ObjectSelectorListItem<string> { Value = option.Value, Text = option.Text, IsValid = true }),
        });

    public Task<IEnumerable<ObjectSelectorListItem<string>>> GetSelectedItemsAsync(IEnumerable<string> selectedValues, CancellationToken cancellationToken) =>
        Task.FromResult((selectedValues ?? []).Select(value =>
        {
            var (optionValue, optionText) = Options.FirstOrDefault(option => string.Equals(option.Value, value, StringComparison.OrdinalIgnoreCase));
            return new ObjectSelectorListItem<string> { Value = optionValue ?? value, Text = optionText ?? value, IsValid = optionValue is not null };
        }));
}
