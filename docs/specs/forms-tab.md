# Feature specification: Forms on the status pages

Status: **implemented** (November 2026), for 1.0.0-beta.6 (step 3). Reviewed before building; where the
build differs from the proposal, this spec says how and why (see Decisions).

## Context

Content Sync transfers forms as well as pages and content items: on their own from Kentico's Forms
application, or with the pages that show them, when the editor ticks **Include forms**
([Content sync](https://docs.kentico.com/documentation/business-users/content-sync#forms)). The status
pages didn't show forms, so nothing told an editor that a form on the target was missing or out of date.

[sync-status-more-object-types.md](sync-status-more-object-types.md) proposed a Forms tab (candidate 2).
This spec designs it, with a spike's results. The rule for this step: only what Kentico's Content Sync
supports.

## Research findings

From a spike on the rig (branch `spike/forms`, deleted), on `31.9.1`, with Kentico's public signatures
read from the `30.8.0` to `31.10.3` packages, and from the build on `31.11.0`. Nothing was decompiled.

### What Kentico supports

| Xperience | Forms in Content Sync |
| --- | --- |
| `30.8.0` | None. `ISynchronizationService.Create` takes content item IDs only, and the Sync dialog has no type setting. |
| `30.9.0` | Added ([changelog](https://docs.kentico.com/changelog), August 25, 2025): forms on their own, or with pages (**Include forms**). `Create` takes a `retrieveFunc` and `includeLinkedForms`. |
| `30.9.0`, `30.11.0`, `31.9.1` | The Sync dialog has a type setting: `ContentSynchronizationTypeEnum` = `WebPages`, `ContentItems`, `Forms`. Checked on `30.9.0` in December 2026; `30.10.x` not checked. |
| `31.11.0` (November 26, 2026) | Forms belong to **workspaces**, like Content hub, with Forms permissions per workspace. Existing forms move to the `KenticoDefault` workspace. A form's workspace must exist on the target before it's synced. Also fixes a sync failure for a form without fields. |

Kentico syncs a form **without** its submissions, autoresponder, automation processes, submission
notifications, and the workspace's featured field settings. Detailed selection isn't available for
forms. A sync can't delete anything on the target. **If a field was deleted or replaced on the source,
syncing the form removes that field's submitted data on the target** (Kentico's warning).

### What the spike checked

1. **Kentico's own Forms application** (baseline): its Sync dialog is the same client component the
   toolkit already hosts for pages, with the same commands (`GetPublishForm`,
   `LoadSynchronizationContentItems`, `CreateContentSynchronization`). The rows' identifiers are form IDs,
   and Sync sends `{"identifiers":[3],"includeLinkedForms":false}`. The form arrived on the target.
2. **A form on its own, through the toolkit's engine**: `Create` with a `retrieveFunc` returning the
   `BizFormInfo`, and its ID as the identifier. The sync completed without errors and the target's copy of
   "Contact Us" was rewritten.
3. **Include forms with a page**: see [include-forms.md](include-forms.md), built first.

### How to tell whether a form is in sync

- **Forms match by GUID.** All three Dancing Goat forms have the same `FormGUID` on both instances.
- **Timestamps don't work.** Restoring a form sets its `FormLastModified` on the target to the restore
  time, so the target is always newer than the source after a sync.
- **The raw definition doesn't either.** After syncing "Contact Us", its form definition differed on the
  target only in whitespace (the indentation of the fields' validation rules). Compared as parsed XML,
  without whitespace-only text, the two are the same. The Form Builder layout was identical.
- **What else a sync transfers** (checked on `31.11.0` by changing each on the source and syncing): the
  submit button's text, activity logging, access, the report fields, and the workspace: a sync moves the
  form to the source's workspace on the target. All of them are in the fingerprint.

## Design

### 1. A Forms tab

A third tab after **Pages** and **Content hub**, listing the forms of the source and the target:

| Column | Shows |
| --- | --- |
| Form name | The display name; the row opens the form in this instance's Forms application. A form only on the target opens there, in a new tab (↗), as on the other tabs |
| Status | New, Changed, Only on target, In sync |
| Last modified | The source's form (the target's for Only on target) |
| Actions | Sync, as on the other tabs |

- **No language dropdown.** Forms have no language versions: one definition and one set of field
  captions per form (no language column in `CMS_Form`, nothing in Kentico's Forms documentation, and
  Kentico's multilingual guide says forms are translated separately in the Forms app). A site in several
  languages uses a form per language, or localizes captions in its own form components' code, which
  Content Sync doesn't transfer.
- **Kentico's workspace dropdown, from `31.11.0`**, as on Content hub and in Kentico's Forms application:
  `/admin/content-sync/forms/{workspaceId}/all`, with the menu entry and workspace level shared with the
  other tabs, minus the language level. It lists the workspaces where the editor can see forms, and the
  last choice is remembered like the other tabs. Before `31.11.0` forms have no workspace: the level has
  a single scope, `0`, and Kentico hides the dropdown, so the tab lists every form. See Decisions.
- A form only on the target is listed in the workspace of the same name here; one in a workspace this
  instance doesn't have isn't listed (it can't be synced from here, and Content Sync can't delete it).
- **Statuses:**
  - **New**: the form is only on the source.
  - **Changed**: both have it, and its fingerprint differs (below). A target-side edit also shows as
    Changed; syncing overwrites it, as with pages.
  - **Only on target**: only on the target. Content Sync can't delete it, so it has no action, as on the
    other tabs.
  - **In sync**: the fingerprints match.
- **The fingerprint** is a SHA-256 hash of what Content Sync transfers: the display name, the form
  definition (parsed XML, without whitespace-only text), the Form Builder layout, the submit button's
  text, activity logging, access, the report fields, and the workspace's code name from `31.11.0`.
- **Fields that a sync removes.** When the target's definition has fields the source's hasn't (matched
  by the field's GUID; not the primary key or Xperience's system fields), the row's status tooltip says
  so, and the Sync dialog marks the form with a warning icon whose tooltip says the same:
  > Production has a different version. Syncing removes these fields and the data submitted in them on
  > Production: Phone, Company.

  That's Kentico's documented behaviour, shown before it happens. Nothing else changes: the editor can
  still sync.
- The tab's filters (**Hide forms in sync**, applied when it opens where Kentico supports it, and
  **Status**), search, Refresh, the failed-sync callout, the route chip and the Event log entries work as
  on the other tabs.
- **Who sees what:** the forms the editor can see in Kentico's Forms application (its **View**
  permission, per workspace from `31.11.0`). A form only on the target is shown when the editor can see
  forms in the workspace of the same name here.

### 2. Syncing forms from the tab

- Kentico's own Sync dialog, in its **Forms** mode (from `30.9.0`), from a row's **Sync** and from ticked
  rows. It restores now or later, as Kentico's, and adds its own note about what a form syncs without.
  Without the Forms mode, the toolkit's own confirmation, as on the other tabs on `30.8.0`.
- The engine calls `Create` with the forms (`BizFormInfo`) and their IDs, as Kentico's Forms application
  does, in one sync, and follows it as today. `Create` takes a language from `31.x`: the default content
  language. A request for forms fails clearly on a `Create` without forms (`30.8.0`), where form IDs would
  be read as content item IDs.
- Each form is compared again before it's sent: only New and Changed forms here go, with the permission,
  and not while a sync of it runs.
- **Permission:** Kentico's **Synchronize** permission for the Forms application (from `31.11.0`, in the
  form's workspace). Without it, the row's Sync is disabled with the reason, as on the other tabs.
- No Detailed selection (Kentico has none for forms).

### 3. Include forms on the Pages and Content hub tabs

Built ahead of the tab: see [include-forms.md](include-forms.md). Listing a page's forms in Detailed
selection, so an editor can leave one out there, isn't part of this step.

### 4. On the target

A new endpoint, `forms`, behind Content Sync's secret like the others: each form's GUID, ID, code name,
display name, workspace (code name and ID, from `31.11.0`), last modified time, fingerprint, and fields
(GUID, column name and caption). A target with an older toolkit answers 404; the tab then says the
target's Content Sync Toolkit needs updating to compare forms, and the other tabs work as today.

### 5. Versions

- Hidden on `30.8.0`: no Forms tab and no **Include forms**, because Kentico can't sync forms there.
- Shown from `30.9.0`, where `Create` takes forms, with Kentico's dialog in Forms mode.
- Workspaces from `31.11.0`, read by name at run time (the toolkit builds against `30.8.0`), with the
  workspace dropdown; before, scope `0` without one.

### What isn't added

- Submissions, autoresponders, automation processes, notifications: Kentico doesn't sync them.
- Deleting forms on the target: Content Sync can't.
- Forms on the content tree indicators ([content-tree-sync-indicators.md](content-tree-sync-indicators.md)):
  a later step, if wanted.

## Compatibility

- One new target endpoint; no change to the existing ones. Both instances need this version to compare
  forms.
- No new setting. The tab follows `ContentSyncToolkit:SyncActions` for its actions, as the others.
- `ContentInventoryItemKind` gains `Form`, for the syncs the toolkit follows. `IContentInventoryClient`
  and `IContentInventoryCache` gain members for forms, with default implementations, so implementations
  written before them still build.

## Test strategy

- Unit tests: the fingerprint (whitespace in the definition doesn't count; the name, a field, the layout,
  a transferred setting or the workspace does), the fields read and the removed ones, the statuses, the
  list's filters and sort, the tooltip, the form links, which forms can be synced, the Event log entry, and
  `Create`'s arguments for forms on `31.x` and `30.8.0`.
- On the rig, `31.9.1`, `31.11.0` and `30.8.0` (see Checked).

## Checked

November 2026, driven with the Playwright CLI:

- `31.11.0`, a second pair of sites made from Kentico's `31.11.0` templates, with the library packed as
  `1.0.0-forms6`:
  - the tab with a New form, a Changed one (renamed), a Changed one whose target copy has a field the
    source hasn't ("Company", with its column), one only on the target, and the rest In sync;
  - the workspace dropdown (`1.0.0-forms9`): the tab opens on the first workspace with forms, a switch
    lists the other workspace's forms with the left menu kept, Back and Forward move between them, and
    opening Forms again from the menu returns to the last workspace. An editor who can see forms in one
    workspace gets no dropdown. Content hub's switches work as before. Kentico's workspace dropdown drops
    the segments below its own when no language level follows it, so the navigation component puts the
    list's segment back (`keepSegmentsBelow` in the browser module);
  - the Changed form's tooltip names "Company"; in Xperience's dialog (Forms mode, with Kentico's own
    note about submissions), it has the warning icon;
  - Sync of three forms from the dialog: the new form was created on the target, the renamed one renamed,
    and "Contact Us" updated, with its Company column dropped, as Kentico warns. After the sync all three
    were In sync, and the Event log entry listed them;
  - changing the submit button text, activity logging, access and report fields on the source, then
    syncing: all four arrived. A form in another workspace on the source moved to that workspace on the
    target. All five are now in the fingerprint, and the synced forms stay In sync;
  - an editor (not an administrator) with Forms' View and Synchronize in one workspace and View only in
    another: Sync disabled for the form in the second; without View there, the form isn't listed.
- `31.9.1`, the repository's rig: the tab at `/content-sync/forms/0/all` without a dropdown, and a
  renamed form synced from its row arrived on the target.
- `30.8.0`, with the library packed as `1.0.0-forms9`: no Forms entry in the menu, and its address goes to
  Kentico's list of content synchronizations.
- `30.9.0` (December 2026), a new rig from Kentico's `30.9.0` template with the library packed from
  `main`: the tab at `/content-sync/forms/0/all` without a dropdown; a form renamed on the target and a
  field added there showed **Changed**, the second with the removed-field tooltip ("Company"); a row's
  **Sync** opened Kentico's dialog in Forms mode, with the warning icon; both forms synced and showed
  **In sync**. Kentico's dialog there is a side panel without the dialog role, which the list's reload
  now accounts for (see sync-actions.md, While a sync runs).
- Not checked: `30.10.x`.

## Decisions

- November 2026, the review's open questions:
  1. The tab is **Forms**, after Content hub.
  2. The removed-fields warning shows in the tab's tooltip and in the dialog's row.
  3. `31.11.0` is checked on a second pair of sites, so the `31.9.1` rig stays as it is.
- November 2026, while building: workspaces were first a column, because admin pages are registered once
  for every version and forms have no workspaces before `31.11.0`. After the review, the tab uses
  **Kentico's workspace dropdown**, for consistency with Content hub and Kentico's Forms application.
  Before `31.11.0` the level holds a single scope, `0`, which Kentico's template hides, so editors there
  see the same flat list.
- November 2026: **no language dropdown**, checked against Kentico's documentation and the database:
  forms have no language versions.
- November 2026: the fingerprint covers everything a sync was seen to transfer, including the workspace,
  so a form moved to another workspace shows Changed.
