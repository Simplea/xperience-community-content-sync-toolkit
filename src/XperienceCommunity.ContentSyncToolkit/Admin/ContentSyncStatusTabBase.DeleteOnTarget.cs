using CMS.Membership;

using Kentico.Xperience.Admin.Base;

using XperienceCommunity.ContentSyncToolkit.Delete;
using XperienceCommunity.ContentSyncToolkit.Sync;
using XperienceCommunity.ContentSyncToolkit.SyncStatus;

using RowAction = Kentico.Xperience.Admin.Base.Action;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>What the Delete on target dialog sends: the rows, as the list identifies them.</summary>
public sealed class DeleteOnTargetCommandArguments
{
    public IEnumerable<string> Identifiers { get; set; } = [];
}

/// <summary>
/// Delete on target on the status list: a Delete on target button on each row, and for ticked rows, both
/// opening the toolkit's own dialog, which asks this page what would go and then deletes. Offered only when
/// the target accepts it. See docs/specs/delete-on-target.md.
/// </summary>
internal abstract partial class ContentSyncStatusTabBase
{
    private const string DeleteLabel = "Move to recycle bin on target";

    private DeleteOnTargetComponent DeleteDialogComponent() => new()
    {
        Properties = new DeleteOnTargetProperties
        {
            TargetName = ContentSyncRules.InstanceName(ContentSyncRules.TargetName(settings.Source.TargetUrl), options.Value.TargetLabel),
        },
    };

    // As for Sync: rows carry their own button, and Xperience's client needs the matching table action declared.
    private void AddDeleteActions()
    {
        PageConfiguration.TableActions.AddActionWithCustomComponent(DeleteDialogComponent(), DeleteLabel, icon: Icons.Bin);
        PageConfiguration.MassActions.AddActionWithCustomComponent(DeleteDialogComponent(), DeleteLabel, icon: Icons.Bin);
    }

    /// <summary>What each row's Delete on target button needs: the dialog, and whether the editor may delete here.</summary>
    private sealed record DeleteButton(IActionComponentClientProperties Dialog, string? NoPermission);

    private async Task<DeleteButton?> GetDeleteButtonAsync(ContentSyncScope? scope, CancellationToken cancellationToken)
    {
        if (scope is null || !await dialog.Deletes.IsAvailableAsync(cancellationToken))
        {
            return null;
        }

        return new DeleteButton(
            await DeleteDialogComponent().GetClientProperties(),
            await dialog.Deletes.NoPermissionReasonAsync(Kind, scope, cancellationToken));
    }

    // Only rows that aren't on this instance can go: Only on target and Deleted here. Moved here is on this
    // instance, in another workspace.
    private static IEnumerable<RowAction> DeleteActions(ContentSyncStatusItem item, RowDetails details, DeleteButton? button)
    {
        if (button is null)
        {
            return [];
        }

        string? reason = button.NoPermission;
        if (item.Local is not null || item.Remote is null || details.MovedItem is not null)
        {
            reason = "It's on this instance; only items that aren't here can be moved to the recycle bin on the target.";
        }

        return
        [
            new RowAction(ActionType.CustomComponent)
            {
                Label = DeleteLabel,
                Icon = Icons.Bin,
                Title = reason ?? "Move it to the recycle bin on the target",
                Disabled = reason is not null,
                Destructive = true,
                ComponentProperties = button.Dialog,
            },
        ];
    }

    private async Task<ContentSyncScope?> GetSelectedScopeAsync(CancellationToken cancellationToken) =>
        (await GetScopesAsync(cancellationToken)).FirstOrDefault(scope => scope.Id == SelectedScopeId);

    /// <summary>What deleting the rows on the target would do, before anything is deleted.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<DeleteOnTargetDialogPlan>> PlanDeleteOnTarget(DeleteOnTargetCommandArguments args, CancellationToken cancellationToken)
    {
        if (!SyncActionsEnabled || await GetSelectedScopeAsync(cancellationToken) is not { } scope)
        {
            return ResponseFrom(new DeleteOnTargetDialogPlan([], 0, "Move to recycle bin on target isn't available here."));
        }

        return ResponseFrom(await dialog.Deletes.PlanAsync(Kind, scope, [.. args.Identifiers], cancellationToken));
    }

    /// <summary>Deletes the rows on the target, into its recycle bin; the plan is worked out again first.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<DeleteOnTargetDialogResult>> DeleteOnTarget(DeleteOnTargetCommandArguments args, CancellationToken cancellationToken)
    {
        if (!SyncActionsEnabled || await GetSelectedScopeAsync(cancellationToken) is not { } scope)
        {
            return ResponseFrom(new DeleteOnTargetDialogResult(false, "Move to recycle bin on target isn't available here.", []));
        }

        var result = await dialog.Deletes.DeleteAsync(Kind, scope, [.. args.Identifiers], cancellationToken);
        var response = ResponseFrom(result);
        return result.Succeeded ? response.AddSuccessMessage(result.Message) : response.AddErrorMessage(result.Message);
    }
}
