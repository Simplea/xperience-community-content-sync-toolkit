using CMS.DataEngine;
using CMS.OnlineForms;
using CMS.Workspaces;

namespace XperienceCommunity.ContentSyncToolkit.Inventory;

/// <summary>This instance's forms, as the Forms tab compares them. See docs/specs/forms-tab.md.</summary>
public interface ILocalFormInventoryService
{
    /// <summary>Every form on this instance, with its fingerprint and fields.</summary>
    public Task<IReadOnlyList<FormInventoryItem>> GetFormsAsync(CancellationToken cancellationToken);
}

internal sealed class LocalFormInventoryService(
    IInfoProvider<BizFormInfo> formProvider,
    IInfoProvider<WorkspaceInfo> workspaceProvider) : ILocalFormInventoryService
{
    /// <summary>Forms belong to workspaces from Xperience <c>31.11.0</c>; the toolkit builds against <c>30.8.0</c>.</summary>
    internal const string FormWorkspaceIdColumn = "FormWorkspaceID";

    /// <summary>Whether this Xperience version puts forms in workspaces (<c>31.11.0</c> and later).</summary>
    internal static readonly bool FormsHaveWorkspaces = typeof(BizFormInfo).GetProperty(FormWorkspaceIdColumn) is not null;

    public async Task<IReadOnlyList<FormInventoryItem>> GetFormsAsync(CancellationToken cancellationToken)
    {
        var forms = (await formProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
        if (forms.Count == 0)
        {
            return [];
        }

        // An object query: Kentico registers no info provider for classes on every supported version.
        var definitions = (await new ObjectQuery(DataClassInfo.OBJECT_TYPE)
                .Columns(nameof(DataClassInfo.ClassID), nameof(DataClassInfo.ClassFormDefinition))
                .WhereIn(nameof(DataClassInfo.ClassID), forms.Select(form => form.FormClassID).Distinct().ToList())
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .ToDictionary(
                dataClass => Convert.ToInt32(dataClass.GetValue(nameof(DataClassInfo.ClassID))),
                dataClass => dataClass.GetValue(nameof(DataClassInfo.ClassFormDefinition)) as string);

        var workspaces = FormsHaveWorkspaces
            ? (await workspaceProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
                .ToDictionary(workspace => workspace.WorkspaceID, workspace => workspace.WorkspaceName)
            : [];

        return [.. forms.Select(form =>
        {
            string? definition = definitions.GetValueOrDefault(form.FormClassID);
            string? workspaceName = FormsHaveWorkspaces ? workspaces.GetValueOrDefault(WorkspaceId(form)) : null;
            return new FormInventoryItem(
                form.FormGUID,
                form.FormID,
                form.FormName,
                form.FormDisplayName,
                workspaceName,
                ContentInventoryTime.ToUtc(form.FormLastModified) ?? form.FormLastModified,
                FormFingerprint.Compute(
                    form.FormDisplayName,
                    definition,
                    form.FormBuilderLayout,
                    form.FormSubmitButtonText,
                    form.FormLogActivity.ToString(),
                    form.FormAccess.ToString(),
                    form.FormReportFields,
                    workspaceName),
                FormFingerprint.ReadFields(definition))
            {
                WorkspaceId = FormsHaveWorkspaces ? WorkspaceId(form) : null,
            };
        })];
    }

    /// <summary>The form's workspace from <c>31.11.0</c>; 0 before.</summary>
    internal static int WorkspaceId(BaseInfo form) =>
        FormsHaveWorkspaces ? Convert.ToInt32(form.GetValue(FormWorkspaceIdColumn) ?? 0) : 0;
}
