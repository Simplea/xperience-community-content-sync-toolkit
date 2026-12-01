using CMS.Core;
using CMS.DataEngine;
using CMS.Membership;
using CMS.Workspaces;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Authentication;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Admin.Base.UIPages.Internal;

using Microsoft.Extensions.Options;

using XperienceCommunity.ContentSyncToolkit.Admin;
using XperienceCommunity.ContentSyncToolkit.Inventory;
using XperienceCommunity.ContentSyncToolkit.Sync;
using XperienceCommunity.ContentSyncToolkit.SyncStatus;

using LoadDataSettings = Kentico.Xperience.Admin.Base.LoadDataSettings;
using RowAction = Kentico.Xperience.Admin.Base.Action;

// Under the menu entry and the workspace (see ContentSyncStatusNavigation.cs), at the segment Kentico's
// dropdown navigates to. Forms have no language. See docs/specs/forms-tab.md.
[assembly: UIPage(
    typeof(ContentSyncFormsWorkspaceLevel),
    PageParameterConstants.PARAMETERIZED_SLUG,
    typeof(ContentSyncStatusFormsTab),
    "Forms",
    TemplateNames.LISTING,
    0,
    ParameterDefaultValue = ContentSyncStatusNavigation.ListSlug)]

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>
/// The forms of this instance and the target, compared, with Sync as on the other tabs. Hidden where
/// Content Sync can't sync forms (before <c>30.9.0</c>). See docs/specs/forms-tab.md.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
[UINavigation(false)]
[UIBreadcrumbs(false)]
internal sealed class ContentSyncStatusFormsTab(
    IContentSyncToolkitSettings settings,
    IOptions<ContentSyncToolkitOptions> options,
    IFormSyncStatusService statusService,
    IFormSyncActionService actionService,
    IContentSyncScopeAccess scopeAccess,
    IInfoProvider<WorkspaceInfo> workspaceProvider,
    ContentSyncStatusRefreshRequestStore refreshRequestStore,
    ContentSyncTracker tracker,
    IAuthenticatedUserAccessor userAccessor,
    ContentSyncDialogBackend dialog,
    IPageLinkGenerator pageLinkGenerator)
    : ListingPageBase<ListingConfiguration, ListingTemplateClientProperties>
{
    private const int DefaultPageSize = 25;
    private const string TabKey = ContentSyncApplicationExtender.FormsSlug;
    private const string TargetLinkMarker = " ↗";

    /// <summary>
    /// The workspace in the address: its WorkspaceID from <c>31.11.0</c>, and
    /// <see cref="ContentSyncFormScopes.NoWorkspace"/> before.
    /// </summary>
    [PageParameter(typeof(IntPageModelBinder), typeof(ContentSyncFormsWorkspaceLevel))]
    public int WorkspaceId { get; set; }

    // Xperience's Sync dialog in its Forms mode (30.11.0 and later); the toolkit's own confirmation before.
    private static readonly System.Reflection.PropertyInfo? dialogContentTypeProperty =
        typeof(ContentSynchronizationProperties).GetProperty("ContentType");

    internal static bool UsesSyncDialog =>
        dialogContentTypeProperty is { PropertyType.IsEnum: true } property && Enum.GetNames(property.PropertyType).Contains("Forms");

    public override ListingConfiguration PageConfiguration { get; set; } = new()
    {
        FilterFormModel = new ContentSyncStatusFormsFilterModel(),
        ColumnConfigurations =
        [
            ContentSyncStatusTabBase.SortableColumn(ContentSyncFormsListing.NameColumn, "Form name", minWidth: 30, maxWidth: 100, searchable: true),
            ContentSyncStatusTabBase.SortableColumn(ContentSyncFormsListing.StatusColumn, "Status", minWidth: 17, maxWidth: 24, tooltip: ContentSyncFormsListing.StatusLegend, defaultDirection: SortTypeEnum.Asc),
            ContentSyncStatusTabBase.SortableColumn(ContentSyncFormsListing.LastModifiedColumn, "Last modified", minWidth: 18, maxWidth: 24, tooltip: ContentSyncFormsListing.LastModifiedTooltip),
        ],
        PageSizes = [10, 25, 50, 100],
        HeaderActions =
        [
            new ActionConfiguration { Type = ActionType.Command, Name = nameof(Refresh), Parameter = nameof(Refresh), Label = "Refresh" },
        ],
        TableActions = [],
        MassActions = [],
        Callouts = [],
    };

    private bool IsSourceConfigured => settings.Source.TargetUrl is not null;

    private bool SyncActionsEnabled => IsSourceConfigured && options.Value.SyncActions && actionService.SupportsForms;

    private string TargetName => ContentSyncRules.InstanceName(ContentSyncRules.TargetName(settings.Source.TargetUrl), options.Value.TargetLabel);

    public override async Task ConfigurePage()
    {
        PageConfiguration.HeaderActions.Single(action => action.Name == nameof(Refresh)).Title =
            ContentSyncStatusListingSupport.RefreshTooltip(options.Value.InventoryCacheDuration);

        // The route chip and the navigation, as on the other tabs; the workspace is remembered as the
        // editor's last choice on the tab. Forms have no language.
        int userId = (await userAccessor.Get()).UserID;
        PageConfiguration.SubcaptionComponent = new ContentSyncStatusNavigationComponent
        {
            ComponentProperties = new ContentSyncStatusNavigationProperties
            {
                EntryPath = pageLinkGenerator.GetPath(typeof(ContentSyncFormsEntry)),
                ApplicationPath = pageLinkGenerator.GetPath(typeof(ContentSynchronizationApplication)),
                FullReload = options.Value.FullReloadOnSwitch,
                StorageKey = ContentSyncStatusNavigation.StorageKey(TabKey, userId),
                ScopeId = WorkspaceId,
                LanguageName = string.Empty,
                Route = IsSourceConfigured ? RouteProperties(userId) : null,
            },
        };

        if (IsSourceConfigured && ContentSyncRoute.NeedsCaptionLine(ContentSyncRoute.KenticoVersion))
        {
            PageConfiguration.Caption = " ";
        }

        if (SyncActionsEnabled)
        {
            AddSyncActions();
            AddFailedSyncCallout();
        }

        await base.ConfigurePage();
    }

    private ContentSyncRouteProperties RouteProperties(int userId)
    {
        var request = Service.Resolve<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext?.Request;
        string feedbackUrl = options.Value.FeedbackLinks
            ? ContentSyncRoute.FeedbackUrl(ContentSyncRoute.ToolkitVersion, ContentSyncRoute.KenticoVersion)
            : string.Empty;

        return new ContentSyncRouteProperties
        {
            This = ContentSyncRoute.Side(request?.Host.Value, options.Value.InstanceLabel, "This instance"),
            Target = ContentSyncRoute.Side(ContentSyncRules.TargetName(settings.Source.TargetUrl), options.Value.TargetLabel, "The target"),
            FeedbackUrl = feedbackUrl,
            AfterSyncUrl = feedbackUrl.Length == 0 ? string.Empty : ContentSyncRoute.AfterSyncUrl(ContentSyncRoute.ReleaseFeedbackUrl, feedbackUrl),
            FeedbackStorageKey = ContentSyncRoute.FeedbackStorageKey(ContentSyncRoute.ToolkitVersion, userId),
        };
    }

    /// <summary>The route chip's state, as on the other tabs.</summary>
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<ContentSyncRouteState>> GetRouteState()
    {
        var state = settings.Source.TargetUrl is { } target
            ? Service.Resolve<Http.IContentSyncTargetHealth>().Current(target)
            : Http.ContentSyncTargetState.Unknown;
        string userName = (await userAccessor.Get()).UserName;
        bool links = options.Value.FeedbackLinks;
        return ResponseFrom(new ContentSyncRouteState(
            state.ToString().ToLowerInvariant(),
            links && tracker.HasRecentCompletedSync(userName),
            tracker.HasRunningSync(userName),
            tracker.SyncChanges(userName),
            tracker.SecondsUntilScheduledSync(userName)));
    }

    // Without a target, or where Content Sync can't sync forms, Kentico's own list, as the other tabs do.
    public override async Task<ListingTemplateClientProperties> ConfigureTemplateProperties(ListingTemplateClientProperties properties)
    {
        properties = await base.ConfigureTemplateProperties(properties);
        properties.PageSize = DefaultPageSize;
        ContentSyncStatusTabBase.ApplyInitialFilter(properties);

        if (!IsSourceConfigured || !actionService.SupportsForms)
        {
            properties.RedirectUrl = pageLinkGenerator.GetPath(typeof(SynchronizationsList));
        }

        return properties;
    }

    private void AddSyncActions()
    {
        if (UsesSyncDialog)
        {
            PageConfiguration.TableActions.AddActionWithCustomComponent(SyncDialogComponent(), "Sync", icon: Icons.ArrowLeaveSquare);
            PageConfiguration.MassActions.AddActionWithCustomComponent(SyncDialogComponent(), "Sync", icon: Icons.ArrowLeaveSquare);
            return;
        }

        PageConfiguration.TableActions.AddCommandWithConfirmation(
            "Sync", nameof(SyncRow), confirmation: RowConfirmationTitle, confirmationButton: "Sync", confirmationDetail: RowConfirmationDetail, icon: Icons.ArrowLeaveSquare);
        PageConfiguration.MassActions.AddCommandWithConfirmation(
            "Sync selected",
            nameof(SyncSelected),
            confirmation: $"Sync the selected forms to {TargetName}?",
            confirmationButton: "Sync",
            confirmationDetail: SyncConfirmationDetail + " Selected forms that don't need a sync are skipped.",
            icon: Icons.ArrowLeaveSquare,
            confirmationModel: typeof(ContentSyncConfirmationModel));
    }

    private string RowConfirmationTitle => $"Sync this form to {TargetName}?";

    private const string SyncConfirmationDetail =
        "Content Sync sends the form without its submissions. Fields deleted here are removed on the target, with the data submitted in them.";

    private const string RowConfirmationDetail = SyncConfirmationDetail + " The target restores it right away.";

    private void AddFailedSyncCallout()
    {
        if (tracker.RecentFailures(ContentInventoryItemKind.Form) is not [var failed, ..])
        {
            return;
        }

        var progress = failed.Progress!;
        string reason = progress.Errors.Count > 0 ? string.Join(" ", progress.Errors) : $"{progress.Title} {progress.Description}".Trim();
        PageConfiguration.Callouts.Add(new CalloutConfiguration
        {
            Type = CalloutType.FriendlyWarning,
            Placement = CalloutPlacement.OnDesk,
            Headline = $"A sync of {failed.Rows.Count} form{(failed.Rows.Count == 1 ? string.Empty : "s")} failed",
            Content = $"{reason} Started by {failed.UserName}. Details are in the Event log and in List of content synchronizations.",
        });
    }

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<RowActionResult>> SyncRow(string id, CancellationToken cancellationToken)
    {
        var result = await RunSyncAsync([id], scheduledRestore: null, cancellationToken);
        var response = ResponseFrom(new RowActionResult(false));
        return result.Succeeded ? response.AddSuccessMessage(result.Message) : response.AddErrorMessage(result.Message);
    }

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<MassActionResult>> SyncSelected(
        IEnumerable<string> identifiers, ContentSyncConfirmationModel? model, CancellationToken cancellationToken)
    {
        var response = ResponseFrom(new MassActionResult(false, false));
        if (model is { IsMissingTime: true })
        {
            return response.AddErrorMessage(ContentSyncConfirmationModel.MissingTimeMessage);
        }

        var result = await RunSyncAsync([.. identifiers], model?.ScheduledRestore, cancellationToken);
        return result.Succeeded ? response.AddSuccessMessage(result.Message) : response.AddErrorMessage(result.Message);
    }

    private async Task<ContentSyncActionResult> RunSyncAsync(IReadOnlyList<string> rowIds, DateTime? scheduledRestore, CancellationToken cancellationToken)
    {
        if (!SyncActionsEnabled)
        {
            return new ContentSyncActionResult(false, "Sync actions are turned off.");
        }

        try
        {
            var plan = await actionService.PlanAsync(rowIds, cancellationToken);
            return await actionService.StartAsync(plan, scheduledRestore, waitForFailures: true, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            EventLogService.LogException(nameof(ContentSyncStatusFormsTab), "SYNC", ex);
            return new ContentSyncActionResult(false, "The sync couldn't start. Details are in the event log.");
        }
    }

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<INavigateResponse> Refresh()
    {
        refreshRequestStore.RequestRefresh(TabKey);
        string listPath = ContentSyncStatusNavigation.ListPath(pageLinkGenerator.GetPath(typeof(ContentSyncFormsEntry)), WorkspaceId, string.Empty);
        return Task.FromResult(NavigateTo(listPath, refetchAllTemplates: true));
    }

    // ---- The list --------------------------------------------------------------------------------

    protected override async Task<LoadDataResult> LoadData(LoadDataSettings settings, CancellationToken cancellationToken)
    {
        if (!IsSourceConfigured || !actionService.SupportsForms)
        {
            return new LoadDataResult { TotalCount = 0, Rows = [] };
        }

        FormSyncStatusResult result;
        try
        {
            result = await statusService.GetFormSyncStatusAsync(refreshRequestStore.ConsumeRefreshRequest(TabKey), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            EventLogService.LogException(nameof(ContentSyncStatusFormsTab), "LOADDATA", ex);
            return MessageRow("Forms couldn't be compared. Try Refresh; details are in the event log.", "Error", nameof(Color.AlertBackgroundHighEmphasis));
        }

        if (result.Availability == FormSyncStatusAvailability.TargetUnavailable)
        {
            return MessageRow(
                "The target instance couldn't be reached or rejected the request, so its forms can't be compared.",
                "Target unavailable",
                nameof(Color.AlertBackgroundHighEmphasis));
        }

        if (result.Availability == FormSyncStatusAvailability.TargetOutdated)
        {
            return MessageRow(
                "The target's Content Sync Toolkit is older than the Forms tab. Update it on the target to compare forms; the other tabs work as before.",
                "Target needs update",
                nameof(Color.BackgroundTagGrey));
        }

        var access = await scopeAccess.GetFormAccessAsync(cancellationToken);
        var workspaces = LocalFormInventoryService.FormsHaveWorkspaces
            ? (await workspaceProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList()
            : [];
        var workspaceIds = workspaces.ToDictionary(workspace => workspace.WorkspaceName, workspace => workspace.WorkspaceID, StringComparer.OrdinalIgnoreCase);

        // The workspace in the address, if the user can see forms there in Xperience's Forms application:
        // forms here in it, and forms only on the target in the workspace of the same name. Before
        // 31.11.0, every form is in scope 0.
        var visible = access.CanView(WorkspaceId)
            ? result.Items.Where(item => ContentSyncFormsListing.LocalWorkspaceId((item.Local ?? item.Remote)!, workspaceIds) == WorkspaceId)
            : [];

        string? statuses = ContentSyncStatusFilterValueExtractor.ExtractStringParameter(settings.FilterWhereCondition, nameof(ContentSyncStatusFormsFilterModel.Status));
        var request = new ContentSyncFormsListing.Request(
            (statuses ?? string.Empty).Split(ContentSyncStatusListingSupport.StatusFilterSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase),
            ContentSyncStatusFilterValueExtractor.ExtractBoolParameter(settings.FilterWhereCondition, nameof(ContentSyncStatusFormsFilterModel.HideInSync)) == true,
            settings.SearchTerm,
            settings.SortBy,
            settings.SortType == SortTypeEnum.Desc,
            settings.PageSize,
            settings.SelectedPage);
        var (page, totalCount) = ContentSyncFormsListing.Apply(visible, request);

        var dialogProperties = SyncActionsEnabled && UsesSyncDialog ? await SyncDialogComponent().GetClientProperties() : null;
        string target = TargetName;

        return new LoadDataResult
        {
            TotalCount = totalCount,
            Rows = [.. page.Select(item =>
            {
                var running = SyncActionsEnabled ? tracker.RunningSyncOf(ContentInventoryItemKind.Form, item.Guid, FormSyncActionService.NoLanguage) : null;
                var availability = running is null
                    ? FormSyncActionService.Evaluate(item, item.Local is not null, access.CanSynchronize(WorkspaceId), syncing: false)
                    : ContentSyncAvailability.Unavailable("A sync of it is in progress.", ContentSyncRules.AlreadySyncingSummary);

                return ToRow(item, target, running, availability, dialogProperties);
            })],
        };
    }

    private Row ToRow(
        FormSyncStatusItem item, string target, ContentSyncTrackedSync? running, ContentSyncAvailability availability,
        IActionComponentClientProperties? dialogProperties)
    {
        string? localPath = item.Local is { } local ? ContentSyncFormsListing.FormPath(local.WorkspaceId, local.Id) : null;
        List<Cell> cells =
        [
            NameCell(item),
            running is null
                ? ContentSyncStatusTabBase.TagCell(
                    ContentSyncStatusListingSupport.StatusLabel(item.Status),
                    ContentSyncStatusListingSupport.StatusColor(item.Status),
                    ContentSyncFormsListing.StatusTooltip(item, target))
                : ContentSyncStatusTabBase.TagCell("Syncing", Enum.Parse<Color>(nameof(Color.BackgroundTagGrey)), $"Sync started by {running.UserName}. Reload the list to see the result."),
            ContentSyncStatusTabBase.LocalDateTimeCell(ContentSyncFormsListing.LastModified(item)),
        ];

        if (SyncActionsEnabled)
        {
            cells.Add(SyncCell(availability, dialogProperties));
        }

        return new Row
        {
            Identifier = item.Guid.ToString(),
            Action = localPath is null ? null : new RowAction(ActionType.Link) { Parameter = localPath },
            Cells = cells,
        };
    }

    // A form only on the target opens there, in a new tab, from its name.
    private Cell NameCell(FormSyncStatusItem item)
    {
        if (item.Local is null && item.Remote is { } remote && settings.Source.TargetAdminUrl is { } targetAdminUrl)
        {
            return new NamedComponentCell
            {
                Name = NamedComponentCellComponentNames.LINK_COMPONENT,
                ComponentProps = new LinkNamedComponentCellProps
                {
                    Text = item.DisplayName + TargetLinkMarker,
                    Url = ContentSyncStatusTabBase.TargetLink(targetAdminUrl, ContentSyncFormsListing.FormPath(remote.WorkspaceId, remote.Id)),
                },
            };
        }

        return new StringCell { Value = item.DisplayName };
    }

    private ActionCell SyncCell(ContentSyncAvailability availability, IActionComponentClientProperties? dialogProperties)
    {
        string title = availability.CanSync ? "Sync to the target" : availability.Reason!;
        var action = dialogProperties is not null
            ? new RowAction(ActionType.CustomComponent) { ComponentProperties = dialogProperties }
            : new RowAction(ActionType.Command)
            {
                Parameter = nameof(SyncRow),
                ConfirmationDialog = new ConfirmationDialog { Title = RowConfirmationTitle, Detail = RowConfirmationDetail, Button = "Sync" },
            };
        action.Label = "Sync";
        action.Icon = Icons.ArrowLeaveSquare;
        action.Title = title;
        action.Disabled = !availability.CanSync;

        return new ActionCell { Actions = [action] };
    }

    // A message in the list's place, disabled so it can't be selected.
    private LoadDataResult MessageRow(string message, string tagLabel, string color)
    {
        List<Cell> cells =
        [
            new StringCell { Value = message },
            ContentSyncStatusTabBase.TagCell(tagLabel, Enum.Parse<Color>(color)),
            new StringCell { Value = string.Empty },
        ];

        return new LoadDataResult
        {
            TotalCount = 1,
            Rows = [new Row { Identifier = "message", Disabled = true, InactiveMessage = message, Cells = cells }],
        };
    }

    // ---- Xperience's Sync dialog, in its Forms mode ----------------------------------------------

    private static ContentSynchronizationComponent SyncDialogComponent()
    {
        var properties = new ContentSynchronizationProperties
        {
            TableConfiguration = new ContentSynchronizationTableClientProperties
            {
                Columns =
                [
                    ContentSyncStatusTabBase.DialogColumn("Name", "Name"),
                    ContentSyncStatusTabBase.DialogColumn("Status", "Status"),
                ],
                HeaderActions = [],
                PageSizes = [10, 25],
                PageSize = 25,
                PageSizesLabel = "Items per page",
                MaxVisibleRowActions = 3,
            },
        };

        dialogContentTypeProperty!.SetValue(properties, Enum.Parse(dialogContentTypeProperty.PropertyType, "Forms"));
        return new ContentSynchronizationComponent { Properties = properties };
    }

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<object>> GetPublishForm() =>
        Task.FromResult(ResponseFrom<object>(new { items = ContentSyncStatusTabBase.PublishFormItems(restoreNow: true, scheduledTime: null) }));

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<object>> ChangePublishForm(SyncDialogFormChange change)
    {
        bool restoreNow = !string.Equals(ContentSyncStatusTabBase.ReadString(change.Data, "RestoreNow"), "False", StringComparison.OrdinalIgnoreCase);
        return Task.FromResult(ResponseFrom<object>(new
        {
            items = ContentSyncStatusTabBase.PublishFormItems(restoreNow, restoreNow ? null : ContentSyncStatusTabBase.ReadString(change.Data, "ScheduledTime")),
        }));
    }

    // Include forms is for pages; syncing forms themselves has nothing to include.
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public Task<ICommandResponse<object>> LoadContentSynchronizationInitialData() =>
        Task.FromResult(ResponseFrom<object>(new { hasFormSyncPermission = false }));

    // The review list: the selected forms that go first, then those that don't, with why.
    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<object>> LoadSynchronizationContentItems(SyncDialogListRequest args, CancellationToken cancellationToken)
    {
        var rowIds = ContentSyncStatusTabBase.ToStrings(args.Identifiers);
        int userId = (await userAccessor.Get()).UserID;
        var selection = rowIds.Count == 0 && dialog.Selections.Get(userId, TabKey) is { } current
            ? current
            : dialog.Selections.Remember(userId, TabKey, rowIds);

        FormSyncPlan plan;
        try
        {
            plan = await actionService.PlanAsync(selection.RowIds, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            EventLogService.LogException(nameof(ContentSyncStatusFormsTab), "SYNCDIALOG", ex);
            plan = new FormSyncPlan([], "The forms couldn't be checked. Details are in the event log.");
        }

        if (plan.Failure is { } failure)
        {
            return ResponseFrom<object>(new LoadDataResult { Rows = [], TotalCount = 0 }).AddErrorMessage(failure);
        }

        var rows = ReviewRows(plan, TargetName);
        var page = ContentSyncStatusTabBase.Page(rows, args.CurrentPage, args.PageSize).ToList();
        selection.MarkShown(page.Select(row => (string)row.Identifier));

        var response = ResponseFrom<object>(new LoadDataResult { Rows = page, TotalCount = rows.Count });
        return args.CurrentPage <= 1 && plan.Skipped.Count > 0
            ? response.AddInfoMessage(ContentSyncActionService.DescribeSkipped(plan.Skipped).Replace("Skipped", "Won't sync", StringComparison.Ordinal))
            : response;
    }

    /// <summary>The review list: the forms that go first, then those that don't.</summary>
    internal static IReadOnlyList<Row> ReviewRows(FormSyncPlan plan, string targetName) =>
        [.. plan.Rows.OrderBy(row => row.Availability.CanSync ? 0 : 1).Select(row => ReviewRow(row, targetName))];

    internal static Row ReviewRow(FormSyncPlannedRow row, string targetName) =>
        new()
        {
            Identifier = row.RowId,
            Disabled = !row.Availability.CanSync,
            InactiveMessage = row.Availability.CanSync ? null : row.Availability.Reason,
            Cells =
            [
                new StringCell { Value = row.Name },
                new NamedComponentCell
                {
                    Name = ContentSyncStatusTabBase.DialogComponentStatusName,
                    ComponentProps = new ContentVersionStatusNamedComponentCellProps { Status = ReviewStatus(row, targetName) },
                },
            ],
        };

    // What a sync does to the form, with the fields it removes in the tooltip; or why it's left out.
    internal static ContentItemStatus ReviewStatus(FormSyncPlannedRow row, string targetName)
    {
        if (!row.Availability.CanSync)
        {
            string label = row.Item is { } skipped && !skipped.Status.NeedsSync()
                ? ContentSyncStatusListingSupport.StatusLabel(skipped.Status)
                : Capitalized(row.Availability.Summary ?? "won't sync");
            return ContentSyncStatusTabBase.Status(Icons.MinusCircle, label, nameof(Color.IconLowEmphasis), nameof(Color.TextLowEmphasis), null);
        }

        var item = row.Item!;
        return item.RemovedFields.Count > 0
            ? ContentSyncStatusTabBase.Status(
                Icons.ExclamationTriangle,
                ContentSyncStatusListingSupport.StatusLabel(item.Status),
                nameof(Color.WarningIcon),
                nameof(Color.WarningText),
                ContentSyncFormsListing.StatusTooltip(item, targetName))
            : ContentSyncStatusTabBase.Status(Icons.ArrowSend, ContentSyncStatusListingSupport.StatusLabel(item.Status), nameof(Color.InfoIcon), nameof(Color.InfoText), null);
    }

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<object>> CreateContentSynchronization(SyncDialogCreate args, CancellationToken cancellationToken)
    {
        if (!SyncActionsEnabled)
        {
            return CreateFailed("Sync actions are turned off.");
        }

        if (dialog.Selections.Get((await userAccessor.Get()).UserID, TabKey) is not { } selection)
        {
            return CreateFailed("Close this dialog and open it again from the list.");
        }

        if (!ContentSyncStatusTabBase.TryReadRestore(args, DateTime.UtcNow, out var scheduledRestore, out string? restoreError))
        {
            return CreateFailed(restoreError!);
        }

        var rowIds = selection.Ticked(args.Identifiers is null ? null : ContentSyncStatusTabBase.ToStrings(args.Identifiers));
        if (rowIds.Count == 0)
        {
            return CreateFailed("Select what to sync.");
        }

        try
        {
            var plan = await actionService.PlanAsync(rowIds, cancellationToken);
            var result = await actionService.StartAsync(plan, scheduledRestore, waitForFailures: false, cancellationToken);
            return result.SyncGuids.Count == 0
                ? CreateFailed(result.Message)
                : ResponseFrom<object>(new { success = true, synchronizationGuid = tracker.AddGroup(result.SyncGuids), formItems = (object?)null });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            EventLogService.LogException(nameof(ContentSyncStatusFormsTab), "SYNCDIALOG", ex);
            return CreateFailed("The sync couldn't start. Details are in the event log.");
        }
    }

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<object>> GetContentSynchronizationProgress(SyncDialogProgressRequest args, CancellationToken cancellationToken)
    {
        var progresses = new List<ContentSyncProgress>();
        foreach (var syncGuid in tracker.SyncsOf(args.SynchronizationGuid))
        {
            progresses.Add(await dialog.Engine.GetProgressAsync(syncGuid, cancellationToken));
        }

        var shown = ContentSyncStatusTabBase.ShownProgress(progresses);
        return ResponseFrom<object>(new
        {
            status = ContentSyncStatusTabBase.KenticoStatus(shown.State),
            title = shown.Title,
            description = shown.Description,
            errors = shown.Errors.Count == 0 ? null : shown.Errors.Select(error => new { title = (string?)null, message = error }).ToList(),
        });
    }

    private ICommandResponse<object> CreateFailed(string message) =>
        ResponseFrom<object>(new { success = false, synchronizationGuid = (Guid?)null, formItems = (object?)null }).AddErrorMessage(message);
}
