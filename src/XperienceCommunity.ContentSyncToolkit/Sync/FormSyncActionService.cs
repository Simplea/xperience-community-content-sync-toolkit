using System.Text;

using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.OnlineForms;

using Kentico.Xperience.Admin.Base.Authentication;

using Microsoft.Extensions.Options;

using XperienceCommunity.ContentSyncToolkit.Admin;
using XperienceCommunity.ContentSyncToolkit.Inventory;
using XperienceCommunity.ContentSyncToolkit.SyncStatus;

namespace XperienceCommunity.ContentSyncToolkit.Sync;

/// <summary>One form of a plan: its comparison, this instance's form, and whether it's sent.</summary>
/// <param name="Guid">The form's <c>FormGUID</c>.</param>
/// <param name="Item">Its comparison, when the target or this instance has it.</param>
/// <param name="Form">This instance's form, when it has it and the user can see it.</param>
/// <param name="Availability">Whether it's sent, and if not, why.</param>
internal sealed record FormSyncPlannedRow(Guid Guid, FormSyncStatusItem? Item, BizFormInfo? Form, ContentSyncAvailability Availability)
{
    public string RowId => Guid.ToString();

    public string Name => Item?.DisplayName ?? Guid.ToString();
}

/// <summary>What a sync of some forms would send, before anything is sent.</summary>
/// <param name="Rows">Every requested form.</param>
/// <param name="Failure">Why nothing can be planned, if so.</param>
internal sealed record FormSyncPlan(IReadOnlyList<FormSyncPlannedRow> Rows, string? Failure = null)
{
    public IReadOnlyList<FormSyncPlannedRow> Sendable => [.. Rows.Where(row => row.Availability.CanSync)];

    /// <summary>Forms that won't be sent, counted by reason.</summary>
    public IReadOnlyDictionary<string, int> Skipped =>
        Rows.Where(row => !row.Availability.CanSync)
            .GroupBy(row => row.Availability.Summary ?? row.Availability.Reason ?? string.Empty)
            .ToDictionary(group => group.Key, group => group.Count());
}

/// <summary>The Forms tab's Sync actions. See docs/specs/forms-tab.md, Syncing forms from the tab.</summary>
internal interface IFormSyncActionService
{
    /// <summary>Whether this Xperience version can sync forms (<c>30.9.0</c> and later).</summary>
    public bool SupportsForms { get; }

    /// <summary>The forms' rows (their GUIDs), checked again, without sending anything.</summary>
    public Task<FormSyncPlan> PlanAsync(IReadOnlyList<string> rowIds, CancellationToken cancellationToken);

    /// <summary>Starts the plan's sendable forms, in one sync.</summary>
    /// <param name="plan">From <see cref="PlanAsync"/>.</param>
    /// <param name="scheduledRestore">When the target restores them; <see langword="null"/> for as soon as it can.</param>
    /// <param name="waitForFailures">Wait briefly for a failure, for the toolkit's own message; Xperience's dialog follows the sync itself.</param>
    /// <param name="cancellationToken">The request's cancellation.</param>
    public Task<ContentSyncActionResult> StartAsync(FormSyncPlan plan, DateTime? scheduledRestore, bool waitForFailures, CancellationToken cancellationToken);
}

/// <summary>
/// Syncs forms with Kentico's engine, as its Forms application does: the forms themselves, identified by
/// their IDs. Each requested form is compared again and its permission checked; forms that can't go stay in
/// the plan with the reason.
/// </summary>
internal sealed class FormSyncActionService(
    IContentSyncEngine engine,
    IFormSyncStatusService statusService,
    IContentSyncScopeAccess scopeAccess,
    IContentSyncToolkitSettings settings,
    IAuthenticatedUserAccessor userAccessor,
    IInfoProvider<BizFormInfo> formProvider,
    IInfoProvider<ContentLanguageInfo> languageProvider,
    IEventLogService eventLogService,
    IOptions<ContentSyncToolkitOptions> options,
    ContentSyncTracker tracker,
    TimeProvider timeProvider) : IFormSyncActionService
{
    /// <summary>Forms have no language: their rows are tracked with this one.</summary>
    internal const string NoLanguage = "";

    internal const string NoPermission = "You don't have the Synchronize permission for forms.";
    internal const string NoPermissionInWorkspace = "You don't have the Synchronize permission for forms in this workspace.";

    public bool SupportsForms => engine.SupportsLinkedForms;

    public async Task<FormSyncPlan> PlanAsync(IReadOnlyList<string> rowIds, CancellationToken cancellationToken)
    {
        var requested = rowIds.Select(id => Guid.TryParse(id, out var guid) ? guid : (Guid?)null).OfType<Guid>().Distinct().ToList();
        if (requested.Count == 0)
        {
            return new FormSyncPlan([]);
        }

        var status = await statusService.GetFormSyncStatusAsync(forceRefresh: false, cancellationToken);
        if (status.Availability != FormSyncStatusAvailability.Available)
        {
            return new FormSyncPlan([], "The target couldn't be reached, so nothing was synced. Try again later.");
        }

        var items = status.Items.ToDictionary(item => item.Guid);
        var access = await scopeAccess.GetFormAccessAsync(cancellationToken);
        var forms = (await formProvider.Get().WhereIn(nameof(BizFormInfo.FormGUID), requested).GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .ToDictionary(form => form.FormGUID);

        return new FormSyncPlan([.. requested.Select(guid =>
        {
            var item = items.GetValueOrDefault(guid);
            var form = forms.GetValueOrDefault(guid);
            int workspaceId = form is null ? 0 : LocalFormInventoryService.WorkspaceId(form);
            if (form is not null && !access.CanView(workspaceId))
            {
                // A form the user can't see is treated as if it weren't here.
                form = null;
            }

            return new FormSyncPlannedRow(guid, item, form, Evaluate(item, form is not null, access.CanSynchronize(workspaceId), tracker.RunningSyncOf(ContentInventoryItemKind.Form, guid, NoLanguage) is not null));
        })]);
    }

    /// <summary>Whether a form can be synced, and if not, why.</summary>
    internal static ContentSyncAvailability Evaluate(FormSyncStatusItem? item, bool onThisInstance, bool canSynchronize, bool syncing)
    {
        if (!onThisInstance || item?.Local is null)
        {
            return ContentSyncAvailability.Unavailable(ContentSyncRules.NotOnThisInstance, ContentSyncRules.OnlyOnTargetSummary);
        }

        if (!item.Status.NeedsSync())
        {
            return ContentSyncAvailability.Unavailable(ContentSyncRules.NothingToSync, ContentSyncRules.InSyncSummary);
        }

        if (syncing)
        {
            return ContentSyncAvailability.Unavailable("A sync of it is in progress.", ContentSyncRules.AlreadySyncingSummary);
        }

        if (canSynchronize)
        {
            return ContentSyncAvailability.Available;
        }

        string reason = LocalFormInventoryService.FormsHaveWorkspaces ? NoPermissionInWorkspace : NoPermission;
        return ContentSyncAvailability.Unavailable(reason, ContentSyncRules.NoPermissionSummary);
    }

    public async Task<ContentSyncActionResult> StartAsync(FormSyncPlan plan, DateTime? scheduledRestore, bool waitForFailures, CancellationToken cancellationToken)
    {
        if (scheduledRestore is { } when && when.ToUniversalTime() <= timeProvider.GetUtcNow().UtcDateTime)
        {
            return new ContentSyncActionResult(false, "Choose a restore time in the future.");
        }

        if (plan.Failure is { } failure)
        {
            return new ContentSyncActionResult(false, failure);
        }

        var sendable = plan.Sendable;
        if (sendable.Count == 0)
        {
            return new ContentSyncActionResult(false, "Nothing was synced. " + ContentSyncActionService.DescribeSkipped(plan.Skipped));
        }

        var user = await userAccessor.Get();
        var forms = sendable.Select(row => row.Form!).ToList();
        var syncGuid = await engine.StartAsync(
            new ContentSyncEngineRequest([.. forms], [.. forms.Select(form => form.FormID)], await DefaultLanguageIdAsync(cancellationToken), user.UserName, user.UserID, scheduledRestore)
            {
                Forms = true,
            },
            cancellationToken);

        tracker.Add(new ContentSyncTrackedSync(
            syncGuid, ContentInventoryItemKind.Form, [.. sendable.Select(row => (row.Guid, NoLanguage))], user.UserName, timeProvider.GetUtcNow(), scheduledRestore));
        eventLogService.LogInformation(ContentSyncActionService.EventSource, "SYNCSTARTED", DescribeStarted(syncGuid, user.UserName, scheduledRestore, sendable));

        var failures = waitForFailures
            ? await ContentSyncActionService.WaitForFailuresAsync(engine, timeProvider, [syncGuid], scheduledRestore is not null, cancellationToken)
            : [];
        if (failures.Count > 0)
        {
            return new ContentSyncActionResult(false, "The sync failed: " + string.Join(" ", failures)) { SyncGuids = [syncGuid] };
        }

        return new ContentSyncActionResult(true, DescribeResult(sendable.Count, scheduledRestore, plan.Skipped)) { SyncGuids = [syncGuid] };
    }

    // Forms have no language, but Create takes one from 31.x: the default content language, as any.
    private async Task<int> DefaultLanguageIdAsync(CancellationToken cancellationToken)
    {
        var languages = (await languageProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
        return (languages.FirstOrDefault(language => language.ContentLanguageIsDefault) ?? languages.FirstOrDefault())?.ContentLanguageID ?? 0;
    }

    private string DescribeResult(int count, DateTime? scheduledRestore, IReadOnlyDictionary<string, int> skipped)
    {
        string noun = count == 1 ? "form" : "forms";
        string target = ContentSyncRules.InstanceName(ContentSyncRules.TargetName(settings.Source.TargetUrl), options.Value.TargetLabel);
        string message = scheduledRestore is { } when
            ? $"Sync scheduled: {count} {noun} to {target}, restored on {ContentSyncRules.RestoreTimeText(when, timeProvider.LocalTimeZone)}."
            : $"Sync started: {count} {noun} to {target}. The target usually restores it within 30 seconds; then reload the list.";

        return skipped.Count > 0 ? $"{message} {ContentSyncActionService.DescribeSkipped(skipped)}" : message;
    }

    /// <summary>
    /// The Event log entry for a started sync of forms: who, when, and each form, with the fields the sync
    /// removes on the target.
    /// </summary>
    internal static string DescribeStarted(Guid syncGuid, string userName, DateTime? scheduledRestore, IReadOnlyList<FormSyncPlannedRow> rows)
    {
        var text = new StringBuilder()
            .AppendLine($"Sync {syncGuid} started from the Content Sync Toolkit's Forms tab by {userName}.")
            .AppendLine($"Forms: {rows.Count}.")
            .AppendLine(scheduledRestore is { } when ? $"Restore on the target: {when:u}." : "Restore on the target: immediately.");

        foreach (var row in rows)
        {
            text.AppendLine($"- {row.Name} ({row.Item?.Status}, {row.Guid})");
            if (row.Item is { RemovedFields.Count: > 0 } item)
            {
                text.AppendLine($"  Removes these fields and the data submitted in them on the target: {FieldList(item.RemovedFields)}.");
            }
        }

        return text.ToString();
    }

    /// <summary>"Phone, Company": each field by its caption, or its name when it has none.</summary>
    internal static string FieldList(IReadOnlyList<FormInventoryField> fields) =>
        string.Join(", ", fields.Select(field => field.Caption ?? field.Name));
}
