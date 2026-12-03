# Feature specification: Delete on the target

Status: **implemented** (December 2026), for 1.0.0-beta.6. Reviewed before building, after an experiment
on the rig (see Research findings); where the build differs from the proposal, this spec says so. See
Checked for what was verified.

## Context

Content Sync adds and updates content on the target, but it can't delete it
([Content sync](https://docs.kentico.com/documentation/business-users/content-sync): "Content
synchronization cannot be used to delete items on the target instance"). The status lists show what that
leaves behind:

- **Only on target**: on the target, not on this instance. The item's name opens it in the target's
  administration ([target-item-links.md](target-item-links.md)).
- **Deleted here**: deleted here and still in this instance's recycle bin (Xperience `30.12.0` and later,
  [recycle-bin-hints.md](recycle-bin-hints.md)). The tooltip offers restore, unpublish with a redirect, and
  sync.

Kentico's guide ([Work with content sync](https://docs.kentico.com/guides/digital-marketing/work-with-content-governance/work-with-content-sync),
"Remove content that shouldn't be on Production") says to unpublish on the source and sync to hide
content, and to delete on the target, by someone with delete permission there, to remove it. Both mean
leaving the list, and the second means signing in to the target.

This feature deletes those items on the target from the list: a row's **Move to recycle bin on target**,
or ticked rows and **Move to recycle bin on target**. Content Sync isn't involved. The target deletes them with Kentico's own
content API, into its recycle bin, after checking who asks.

## Principles

1. **The target decides.** Off by default; the target's own configuration turns it on. A source alone
   can't delete anything.
2. **Never permanent.** Only targets with a recycle bin (`30.12.0` and later), and always into it
   (`Permanently = false`). Anything deleted can be restored on the target.
3. **The same rules as deleting there.** The target checks that a user with the same user name exists
   there and has the permissions Kentico requires to delete that item in its admin. The source checks the
   same user's permissions here.
4. **Only what isn't here.** Only rows whose item isn't on this instance in that language: **Only on
   target** and **Deleted here**. Everything else is refused, on the client and again on the server.
5. **See before deleting.** A dialog lists what will be deleted, as the target reports it (child pages,
   other languages, usage), before anything is sent.
6. **Logged on both sides.** Who asked, from which list, what was deleted, and the result.

## Scope

- **Pages and content items.** One language version per row, as the lists show one language at a time.
- **Not forms.** Deleting a form removes its submissions, and forms have no recycle bin, so it can't be
  undone. **Only on target** forms keep their link to the target.
- **Not** the source: nothing is deleted here. (For **Deleted here**, the item already is.)

## What Kentico does when deleting

From Kentico's documentation, to be confirmed on the rig:

- **API:** `IContentItemManager.Delete(new DeleteContentItemParameters(id, language) { Permanently = false })`
  for content items and `IWebPageManager.Delete(new DeleteWebPageParameters(id, language) { Permanently = false })`
  for pages ([Content items API](https://docs.kentico.com/api/content-management/content-items),
  [Pages API](https://docs.kentico.com/api/content-management/pages)). They delete one language version;
  the last one takes the whole item. `Permanently = false` keeps it in the recycle bin.
- **Child pages:** "Deleting a page that has only one language variant also deletes its child pages"
  ([Delete pages](https://docs.kentico.com/documentation/business-users/website-content/delete-pages)).
  Deleting one language version of a page with several doesn't touch its children. Kentico's own dialog
  lists every page that goes, and recommends deleting pages individually.
- **Permissions for a page:** *Access channel* for the website channel, and *Read* and *Delete* page
  permissions on the page and all its children
  ([Page permission management](https://docs.kentico.com/documentation/developers-and-admins/configuration/users/role-management/page-permission-management)).
  For a content item: *Delete* for Content hub in its workspace.
- **Redirects:** Kentico's delete dialog asks where to send visitors: the fallback language, a page, or
  nowhere (404). A redirect from a deleted page can't be added in the admin later.
- **Usage:** Kentico warns, but doesn't block, when the item is used in other content. The recycle bin
  keeps the references, and restoring brings them back.

## Research findings

From an experiment on the `31.11.0` rig (December 2026): a temporary controller in the rig's site, not in
the toolkit, calling Kentico's public API on the target. Public signatures were read with reflection;
nothing was decompiled.

| Question | Finding |
| --- | --- |
| Deleting as a given user | Public: `IWebPageManagerFactory.Create(websiteChannelId, userId)` and `IContentItemManagerFactory.Create(userId)`. The recycle bin records that user (`RecycleBinContentItemCreatedByUserID`). |
| A page with one language and a child | `Delete(new DeleteWebPageParameters(id, "en") { Permanently = false })` took the page and its child. Both are in the recycle bin, each with its original path. |
| A page with two languages and a child | Deleting `en` removed only that language. The page kept `es`, and its `en`-only child stayed under it. |
| **Permissions** | **The managers don't check them.** A user with no roles deleted a page through the API. The target has to check the user's permissions itself, before calling the API. |
| Checking another user's permissions | Pages: public, `IWebPageAclManagerFactory.Create(channelId).GetPermissions(pageId)` gives each role's page permissions, to match against the user's roles. Content hub (Delete in a workspace) and *Access channel*: only `.Internal` evaluators take a given user (`IWorkspaceDataPermissionEvaluator.EvaluateApplicationPermission(permission, application, workspaceId, user)`). |
| Usage | Public: `IContentItemUsageRetriever.Retrieve(contentItemId, language)` and `IWebPageItemUsageRetriever.Retrieve(webPageItemId, language)`. Each using item comes with its name and `LockedBy`. |
| Redirects | `DeleteWebPageParameters` has `RedirectToWebPageID` (a page) and `Permanently`. There's no fallback-language option: without a redirect, Kentico's fallback language serves when the page has one, otherwise a 404. |
| Locks | Kentico's API doesn't check content locks, and Kentico doesn't need it to: [content locking](https://docs.kentico.com/documentation/business-users/content-locking) lets all users delete, move or rename a locked item, and the recycle bin releases the lock. On `31.11.0` an item locks only with a draft (`TryCreateDraft`, then `TryLock`); content locking doesn't exist on `30.12.0` (no `TryLock`). |

## Design

### Where it shows

- **Rows:** a **Move to recycle bin on target** action in the Actions column, next to Sync, on **Only on target** and
  **Deleted here** rows. Disabled with the reason when the user can't (the same pattern as Sync: "You don't
  have the Delete permission for this workspace here", "Deleting is off on the target", "The target has
  no recycle bin (before 30.12.0)").
- **Ticked rows:** a **Move to recycle bin on target** button above the list, next to Sync. Ticking works as for Sync,
  across pages of the list.
- Only when the target answers that deleting is on (`GET …/delete-on-target/capability`, cached as long as
  the target's lists, `InventoryCacheDuration`), so most installations never see it. `SyncActions` off
  hides it too.

### The dialog

A side panel (`DeleteOnTargetPanel`), like Kentico's Sync panel; the first version, a plain dialog
(`DeleteOnTarget`), is kept as a fallback, chosen by `DeleteOnTargetComponent.UseSidePanel`. The toolkit's own React component (Kentico's documented custom action component,
`AddActionWithCustomComponent` on `TableActions` and `MassActions`, available from `30.8.0`). Kentico's
Sync dialog can't be reused: it's built around syncing and sends only sync commands.

1. **Asks the target** (through the source) what deleting the selected rows would do: a *plan*.
2. **Shows the plan:**
   - Under **Pages** and **Content items**, what will be moved: each row's name, and for a page the child
     pages moved with it, as a tree tagged **Child page** ("With 5 child pages").
   - Under **Not moved**, what won't be, with the reason: "It's on this instance", "Not on the target any more",
     "3 of its child pages are still on this instance", "You can't delete it on the target".
   - Per row, when it applies: "Used in 2 items on the target", "Last language variant on the
     target: the page and its child pages are moved to the recycle bin", "Other language variants stay on
     the target".
   - For pages, "After removal: …": a redirect, the fallback language or a 404 error (see Redirects).
   - "Moved items can be restored from the recycle bin on *target*. Nothing changes on this instance."
3. **Move *n* to recycle bin** and **Cancel**, under the title **Move to recycle bin on *target*?**.
   Nothing is moved before that.
4. **The result,** per row (**Moved**, **Moved with its parent**): "Moved to the recycle bin on *target*:
   3 pages", or "… 1 couldn't be moved; the panel says why." Then the list reloads,
   as after a sync.

### Wording

The UI uses Kentico's own words for deleting, from its **Move to recycle bin?** dialog and the docs
([Delete pages](https://docs.kentico.com/documentation/business-users/website-content/delete-pages)): **Move
to recycle bin** (not "Delete", which Kentico keeps for deleting permanently), **language variant**,
**After removal**, **Redirect to**, **fallback language**, **404 error**, **restore**. The permission is
still Kentico's **Delete**. Tags only where they add something: **Child page** before, **Moved** and
**Moved with its parent** after. "Delete on target" stays the feature's name in the code and this spec.

### Child pages

The target works out which pages Kentico would delete (the page, and its children when it's the page's
last language there). The source checks each of them against this instance:

- **None of them is here** in that language: they go, and the dialog lists them.
- **Any of them is here:** the page is refused, "3 of its child pages are still on this instance". They'd
  lose their parent on the target, and the next sync of them would fail or bring the parent back.

### Overlapping selections

A ticked page can be a child of another ticked page, for example a parent and its only child, both
**Only on target**. That's allowed: both are gone here.

- When the parent's deletion takes its children (its last language on the target), the child goes with
  it. The dialog lists the child under its parent, "With 1 child page", not as an item of its own, and
  counts it once.
- Only the parent is sent to Kentico. The child's row reads "Moved with its parent page", and its result is the
  parent's, so nothing fails with "not found" for a page that already went.
- When the parent keeps other languages on the target, its deletion doesn't take its children, so a ticked
  child is deleted on its own, as its own row.
- The rule in Child pages still applies: a parent is refused if any page that would go with it is still on
  this instance, ticked or not.

### Languages

A row is one language version. Deleting it removes that language on the target; when it's the last one
there, the whole item goes, and the dialog says so.

### Redirects (pages)

Decided (December 2026): **the target does what the editor chose when the page was deleted here.**

Kentico's delete dialog offers a fallback language, a page, or nothing. A redirect to a page is kept as a
former URL: the deleted page's URL path and language, pointing to the chosen page, marked as a redirect
(`CMS_WebPageFormerUrlPath`). Without a redirect, nothing is kept. Checked on the `31.11.0` rig: deleting a
page with a redirect to `/Home` left `spike-a-child` (English) → `/Home`, a redirect; deleting one without
left no row. The former URL keeps the path, not the deleted page's ID.

So, per page:

1. The plan from the target includes the page's URL path in that language. Content Sync syncs URLs, so
   it's the same path here.
2. The source looks for a redirect from that path and language among its former URLs.
3. **Found, and the page it points to is on the target:** the target deletes the page with
   `RedirectToWebPageID` set to its copy of that page, found by GUID. The dialog says "Redirects to
   */Home*, as when it was deleted here."
4. **Found, but the page it points to isn't on the target:** no redirect, and the dialog says why: "It
   redirects to */Promo* here, which isn't on the target."
5. **Not found** (deleted here without a redirect, or never here): no redirect. The dialog says what
   visitors get: "Visitors get the page in *fallback language*" or "Visitors get a 404."

The editor can't change it in the dialog. To redirect elsewhere, the supported route stays: unpublish
with a redirect here, and sync.

### Limits

- At most **100 rows** per request; more are refused with "Delete at most 100 at a time".
- A page's children count toward the limit as Kentico deletes them; a plan over **200 pages** in all is
  refused, as Kentico recommends deleting pages individually.

### Who can delete

On the **source**, the user needs the permission Kentico requires to delete in the list's workspace or
channel here: *Delete* for Content hub in the workspace; for pages, which aren't here any more, *Access
channel* and the *Delete* page permission on the channel's root (what new pages there inherit), or *Manage
permissions* on the channel. Without it, a row's button is disabled with the reason. The role data is read
as for the target (`ContentSyncRolePermissions`, shared with the status pages' existing checks).

On the **target**:

1. `ContentSyncToolkit:DeleteFromSource` (new, `false` by default) must be `true`.
2. The request comes with Content Sync's shared secret, as the inventory requests do.
3. **Same user, always:** a user with the source user's user name exists on the target, is enabled, and
   has the permissions above there, for the item and, for pages, all children that would go. Otherwise:
   "No user *name* with Delete permission on the target." There's no setting to turn this off (decided
   December 2026): Kentico's API checks no permissions (see Research findings), so without it nothing on
   the target would check who deletes.
4. **Locks, as Kentico:** a locked item isn't refused, since Kentico lets any user delete one (see
   Research findings; the review first proposed refusing it). The dialog says "*name* is editing it on the
   target (locked); deleting it releases the lock." Content locking's column is read where it exists.

The deletion runs as that target user (the managers' factories take a user ID), so the target's recycle
bin shows them.

How the target checks them (decided December 2026: the same way the toolkit already checks the status
pages' permissions): through the user's roles, from the data Role management writes, with public types
only. Workspace permissions from `CMS_WorkspaceDataPermission` (`WorkspaceDataPermissionInfo`), channel
permissions from `CMS_ApplicationPermission`, and page permissions from the public `IWebPageAclManager`,
matched against the user's roles (`ContentSyncRolePermissions`). Administrators pass, as in Kentico.
(The review first proposed Kentico's `.Internal` evaluators; the existing approach needs none.)

### The target's API

Endpoints next to the inventory ones (`…/inventory/delete-on-target/…`), with the same secret check and
`Cache-Control: no-store`: `GET capability`, and two POSTs:

- **Plan:** rows (GUID, language, kind) → per row: exists, what Kentico would delete (with child page
  GUIDs and paths), other languages, usage count, whether the target user may delete it, the page's URL
  path, and whether a fallback language serves it.
- **Delete:** rows, each page with the GUID of the page to redirect to (if any), plus the user name → per row: deleted or the reason it wasn't. The target re-checks
  everything; the plan isn't trusted.

All three answer a bodiless `404` when `DeleteFromSource` is off or there's no recycle bin, so a target with
it off looks the same as an older one. Kentico's delete parameters with `Permanently` arrived with the
recycle bin, after the toolkit's build version (`30.8.0`), so they're bound at run time (`KenticoDeleteApi`),
public types and members only. Workspace permissions are read from `CMS_WorkspaceDataPermission`
(`WorkspaceDataPermissionInfo`, public), as Role management writes them, so no `.Internal` API is needed.

### Audit

- **Source** Event log, `ContentSyncToolkit`: `DELETEONTARGET` (information) with the user, the target,
  each row and the result; `DELETEONTARGETFAILED` (error) when the target refused or failed.
- **Target** Event log, `ContentSyncToolkit`: `DELETEDFROMSOURCE` with the source's host, the user name,
  each item and the result.
- The target's recycle bin shows the deleting user (the target user, see above).

### After deleting

- Rows show their new status: an item deleted on the target and not here leaves the list (it's on
  neither side); a **Deleted here** row disappears the same way.
- The cached target list is cleared, and the list reloads, as after a sync.

## Experiment

Done (see Research findings): deleting pages with children in one and two languages, the user recorded
in the recycle bin, permissions, usage, redirects, and locks (from Kentico's docs).

During the build, on `31.11.0`: Kentico gives the toolkit's dialog its client properties and
`componentData.selectedIdentifiers`, one row identifier from a row's button and an array from ticked rows,
in the list's `{guid}_{language}` form, so no Kentico internals are needed. An action with an empty label
isn't shown, which leaves the result with one Close button.

Not checked on the rig: an item in a workflow step on the target. Kentico's requirements for deleting
([Delete pages](https://docs.kentico.com/documentation/business-users/website-content/delete-pages), page
permission management) don't depend on the workflow step, so the toolkit doesn't either.

## Checked

December 2026, on the `31.11.0` rig with `DeleteFromSource` on the target, as an administrator unless
said:

- The target's API: the capability, a plan for a page with a child (the child listed under it), a user
  without page permissions and an unknown user refused, a wrong secret answered a bodiless `404`, and a
  delete of a ticked parent and child: the parent sent once, the child "Went with its parent page", both
  in the recycle bin as the user, and `DELETEDFROMSOURCE` in the target's Event log.
- Pages tab, a row's button on `/Articles/On_Roasts`, deleted here with a redirect to `/Home`: "Redirects
  to /Home, as when it was deleted here", its last language, used in 4 items. Then that page and
  `/Products/AeroPress_Filters` (only on the target: "Visitors get a 404") ticked and deleted: both in the
  target's recycle bin, and the target's former URL `Articles/On-Roasts` redirects to `/Home`.
- Content hub tab: an item deleted here, deleted on the target from its row; the list no longer showed it
  after the dialog closed.
- An editor with Content hub View but not Delete in the workspace here: the row's button disabled. With
  Delete here: the dialog opened, and the target refused, "There's no user … on the target."
- Pages tab, child pages: `/Spike_P` and its child, both only on the target and both ticked, showed as one
  page "With 1 child page" and the child under "Goes with its parent page", 2 in all, and both went.
  `/Spike_Q`, with an article under it on the target that's also on this instance, was refused: "1 of its
  child pages is still on this instance."
- An editor (not an administrator) with Content hub's Delete in the workspace here, and a user with the
  same name on the target with View and Delete there: the item went, the target's recycle bin shows that
  user, and this instance's Event log names the editor.
- A locked item on the target (content locking on, locked by the administrator), deleted by the editor:
  the dialog said who is editing it, and it went, as Kentico allows.
- `30.12.0`, a new pair from Kentico's template, the oldest version with a recycle bin: a page deleted
  here with a redirect (the same redirect on the target) and a content item, from their rows. The row
  buttons there have no accessible names, as on `30.8.0`.
- `30.8.0` with `DeleteFromSource` on: the capability answered `404` (no recycle bin), and the lists showed
  no Delete on target, with Sync as before.
- Unit tests: the option's default, the minimum version without a recycle bin, the controller behind the
  secret and its bodiless `404`, the client's three requests, and the page permission check.

## Out of scope

- Forms (see Scope).
- Targets before `30.12.0` (no recycle bin).
- Choosing a different redirect in the dialog (see Redirects).
- Deleting on the source, or restoring on the target from the list.
- Deleting content that is on this instance ("only on target" is the rule).

## Acceptance criteria

- With `DeleteFromSource` off on the target (the default), no delete action appears, and the endpoints
  answer `404`.
- A row's **Move to recycle bin on target** and ticked rows open the panel; nothing is moved before
  **Move *n* to recycle bin**.
- Only **Only on target** and **Deleted here** rows can go; others are shown greyed out with the reason,
  and refused by the server even if sent.
- A page whose deletion would take a page that's still here is refused, with the reason.
- A ticked parent and its ticked child both go; the child is counted once, under its parent, and only the
  parent is sent when its deletion takes its children.
- Everything deleted is in the target's recycle bin and can be restored there.
- A page deleted here with a redirect is deleted on the target with the same redirect, when the page it
  points to is on the target; otherwise without one, and the dialog says why.
- Without a target user with the permissions (when required), nothing is deleted, with the reason.
- Both Event logs record the request and each result.
- The list shows the new statuses afterwards without Refresh.
