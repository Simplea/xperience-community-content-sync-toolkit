# Usage Guide

Content Sync Toolkit shows which content on one Xperience by Kentico instance
(the **source**) is missing from or out of date on another (the **target**),
so editors can see what Xperience's Content Sync still needs to push.

The toolkit is in beta. See the [README](../README.md) for status and the
[compatibility policy](Compatibility.md) for supported Xperience versions.

## How it works

Install the toolkit on **both** instances:

- The **target** answers inventory requests from the source: a list of its
  items' identities and publish timestamps. No field values leave the
  instance.
- The **source** compares its own content with the target's inventory and
  shows the result in the **sync status** pages of the **Content synchronization**
  application.

An instance can be a source, a target, or both. Content Sync itself requires
source and target to run the same Xperience version; run the same toolkit
version on both as well.

## Install the package

On each instance:

```powershell
dotnet add package XperienceCommunity.ContentSyncToolkit --prerelease
```

## Register the toolkit

In `Program.cs` on each instance:

```csharp
using XperienceCommunity.ContentSyncToolkit;

builder.Services.AddContentSyncToolkit();
builder.Services.Configure<ContentSyncToolkitOptions>(
    builder.Configuration.GetSection("ContentSyncToolkit"));

// Optional: RequestTimeout, InventoryCacheDuration and ComparePageOrder (see below).
```

The target's inventory endpoint is an attribute-routed controller under
`/xperience-community/content-sync-toolkit/inventory/`. It's served by the
same controller routing Xperience sites already use (`MapControllerRoute` or
`MapControllers`).

## Configure source and target

There's nothing toolkit-specific to configure: the toolkit uses Xperience's
own Content Sync configuration
([Content sync configuration](https://docs.kentico.com/documentation/developers-and-admins/configuration/content-sync-configuration)).

| Content Sync setting | What the toolkit does with it |
| --- | --- |
| `Source:Enabled` + `Source:TargetUrl` | This instance is a source, and the status page compares against that target. |
| `Source:Secret` | Sent with the toolkit's inventory requests. |
| `Target:Enabled` | This instance answers the toolkit's inventory requests. |
| `Target:Secret` | Required on those requests. |

So the page always compares against the instance Content Sync pushes to, with
the same secret. That adds no exposure: whoever holds the secret can already
push content to the target. Content Sync requires the target on HTTPS with a
trusted certificate, so the toolkit's requests use HTTPS too.

If Content Sync isn't configured as a source, the instance has nothing to
compare, so the sync status pages stay hidden and **Content synchronization**
works as it does without the toolkit. If it isn't configured as a target, the
target rejects inventory requests. The toolkit has no purpose without Content
Sync.

Four optional toolkit settings, all on the source:

```json
{
  "ContentSyncToolkit": {
    "RequestTimeout": "00:00:30",
    "InventoryCacheDuration": "00:01:30",
    "TargetAdminUrl": "https://prod.example.com/admin",
    "ComparePageOrder": true
  }
}
```

| Setting | Default | Meaning |
| --- | --- | --- |
| `RequestTimeout` | 30 seconds | Timeout for requests to the target. |
| `InventoryCacheDuration` | 90 seconds | How long the target's inventory is cached on the source. The source's own content is never cached. |
| `TargetAdminUrl` | `{TargetUrl}/admin` | Where **Only on target** rows open the target's administration. Set it when Content Sync's `TargetUrl` isn't an address editors' browsers can reach, such as an internal host name. |
| `ComparePageOrder` | `false` | Whether pages in a different position among their siblings on the target show as **Reordered**. Turn it on if your site displays pages in page tree order, such as a menu built from the tree. Without it, those pages show as **In sync** and **Reordered** isn't offered. Pages under a different parent always show as **Moved**. |
| `SyncActions` | `true` | Whether editors can sync from the status pages (see [Sync from the status pages](#sync-from-the-status-pages)). Turn it off to keep the pages read-only. |
| `InstanceLabel` | none | A name for this instance, such as "Staging", shown at the top of the status pages instead of its host (the host shows on hover). |
| `TargetLabel` | none | A name for the target, such as "Production", shown at the top of the status pages instead of its host (the host shows on hover), and with its host in the sync confirmations. |
| `DeleteFromSource` | `false` | On a target: whether a source's status pages may delete items that are only here, into this instance's recycle bin (Xperience 30.12.0 and later). See [Delete on the target](#delete-on-the-target). |
| `FeedbackLinks` | `true` | Whether the status pages show the **Feedback** link, and a one-time line after an editor's first completed sync of each version. Both open the toolkit's GitHub Discussions; nothing is sent from your site. Turn it off to hide both. |
| `FullReloadOnSwitch` | `false` | Whether switching the channel, workspace or language in the top bar loads the whole page again. Leave it off: the list switches without a reload. Turn it on only if, after a Kentico update, Content synchronization's left menu disappears when you switch, until a toolkit update fixes it. |

## Give editors access

The sync status pages are part of Xperience's **Content synchronization**
application (under **Configuration**), so they use its **View** permission.
Administrators have it automatically. For other users, open **Role
management**, edit a role, **Add permission set**, and choose **For** *Content
synchronization* **allow users to** *View*. Users without it don't see the
application, and direct navigation to it is refused. The permission also lets
them see **List of content synchronizations**; deleting a synchronization needs
the separate **Delete** permission.

**Upgrading from 1.0.0-beta.3 or earlier:** the separate **Sync status**
application is gone, and so is its permission. Grant **View** on *Content
synchronization* to the roles that had it, or their users get Access Denied. The
address changes from `/admin/content-sync-status` to `/admin/content-sync`.
`AddContentSyncToolkitAdmin()` is no longer needed, because
`AddContentSyncToolkit()` includes it; leaving the call in changes nothing.

On these pages, editors only see what they could open in Xperience itself:

- **Pages** lists only website channels whose Pages application they can view.
- **Content hub** lists only workspaces whose content items they can view.

- **Pages** also lists only the pages they can see in that channel's page tree:
  page permissions (Display) apply here too, including sections where
  inheritance is broken. Administrators and roles with **Manage permissions**
  on the channel see every page, as in the page tree.

So a role with access to one workspace sees only that workspace here, even
with View on Content synchronization, and an editor who can't see a section of
the page tree doesn't see it here either.

Syncing from these pages needs the same permission as Xperience's own Sync:

- **Content hub items:** **Synchronize** for Content hub in the item's workspace.
- **Pages:** the **Synchronize** page permission (with **Read**) on the page, or
  **Manage permissions** on the channel.

- **Forms:** the Forms tab lists the forms an editor can see in Xperience's
  Forms application (**View**), and syncs those with **Synchronize** for Forms.
  From Xperience 31.11.0, both are per workspace.

View on Content synchronization alone lets an editor see the status but not
sync; rows they can't sync have their Sync button disabled, with the reason.

## Use the sync status pages

Open **Configuration → Content synchronization**. On a source instance it opens
on the sync status, with three pages in its navigation: **Pages** (one website
channel at a time), **Content hub** (one workspace at a time) and **Forms** (one
workspace at a time, from Xperience 30.9.0; see [The Forms tab](#the-forms-tab)). Xperience's own **List of
content synchronizations** stays below them.

The line at the top says which instances are compared, by host name, for
example **staging.example.com → production.example.com**. Set `InstanceLabel`
and `TargetLabel` to show names such as **Staging → Production** instead; hover
a name to see its host. Confirmations, such as the Move to recycle bin panel,
name the target with its host, for example **Production (production.example.com)**,
so you always know which server you're changing. The dot before the target shows how the list's last
request to it went: green when it answered, red when it didn't (hover it for
why; the details are in the Event log), grey before the list has loaded. It
checks nothing on its own.

**Feedback** at the end of the line opens the toolkit's feedback form on GitHub,
with your toolkit and Xperience versions filled in. After your first completed
sync with a new version, a short line takes its place to ask how the toolkit
works for you; close it and it doesn't come back until the next version.
`FeedbackLinks` hides both.

Each page shows one channel or workspace in one language, chosen in the top bar
with Kentico's own dropdowns, as in Kentico's Content hub and Pages:

- **Channel** (Pages) or **Workspace** (Content hub). With only one, Kentico
  hides the dropdown.
- **Language**. Each row is that language version of an item, and clicking it
  opens that version.

Opening a page from the navigation brings back the channel or workspace and
language you last chose on it, in this browser. The first time, or when that
choice is no longer available, it opens on the first channel or workspace with
content you can see, in the channel's primary language (Pages) or the default
content language (Content hub). Switching keeps the page's address up to date,
so Back, Forward, bookmarks and shared links open the same list.

The list opens with **Hide items in sync** applied, so it shows only what's
pending, sorted by **Status**. Remove it from the applied filters to see every
item, pending ones first; Xperience remembers that in your browser. On
Xperience versions before 31.2.0, which can't apply a filter on opening, every
item is listed, pending ones first.

![Pages tab in Content synchronization: the language dropdown in the top bar, the instances compared (Staging → Production, with a green dot) and a Feedback link above the list, Hide items in sync applied, and pages listed as Incompatible, Unpublished, New, Changed, Moved and Reordered, with Modified by and a Sync button on each row](images/pages-statuses.jpg)

- **Filter** opens the filter panel. All fields are optional and combine:
  - **Only my changes**: lists only the items you last edited on this instance
    (saving a draft counts), so you can see what you still need to sync. If
    someone edits an item after you, it's theirs: the **Modified by** column
    shows who. Items only on the target never match. Off by default, so you see
    everyone's changes; Xperience remembers it once you check it.
  - **Hide items in sync**: lists only what differs, Incompatible and Only on
    target included. Selecting a **Status** or searching still looks at every
    item, so you can find an item that's in sync. When nothing is pending, the
    list says it couldn't find any matches; **Clear your filters here** shows
    everything.
  - **Status**: choose one or more of the [statuses](#statuses); the list shows items
    matching any of them. Each option matches the tag shown, so an incompatible item
    only matches **Incompatible**.
  - **Content type**.
  - **Published from** / **Published to**: whole days, both included, matched
    against the Last published column.

  <img src="images/filter-panel.png" width="380" alt="Filter panel with Only my changes, Hide items in sync checked, Unpublished and New selected in the Status filter, Content type and the Published dates">
- **Search** by path (Pages) or name (Content hub, the name the Content hub
  shows); press Enter to apply.
- **Modified by** shows who last edited each item on this instance, saving a
  draft included, so you know whom to ask before syncing someone else's
  change. It's empty for items only on the target. Hover a shortened name to
  see it in full.
- **Sort** by clicking a column header. The list starts sorted by **Status**,
  in the order of the [statuses table](#statuses): Incompatible first, then Unpublished, New,
  Changed, Moved, Reordered (when compared), Not published, Only on target, and In sync. Within each status,
  the most recently published items come first. Click **Status** to reverse
  the order.
  The page doesn't remember a different sort: it starts sorted by Status again
  each time you open it or use Refresh.
- **Click a row** to open the item in its editor. To sync it, use its
  **Sync** button or select it (see [Sync from the status pages](#sync-from-the-status-pages)).
  **Only on target** rows can't be opened here, because the item doesn't
  exist on this instance; their name links to it on the target instead.
- **Refresh** fetches the target's inventory again instead of using the cached
  copy. The applied filters and search are kept. Without it, the target's list
  is reused for up to 90 seconds (`InventoryCacheDuration`), so after a sync
  started outside the list, such as in the Content hub, a page can still show
  the item as New. The target also
  applies a sync within about 30 seconds of receiving it, so wait that long,
  then use Refresh. Hover the button for a reminder.
- Hover the ⓘ next to **Status** or **Last published** for a short
  explanation, and hover a status tag for details about that item.

## Sync from the status pages

Each row has a **Sync** button in its **Actions** column, and selected rows
have **Sync** above the list. Both open Xperience's own Content Sync dialog,
the one Content hub uses, so you see what goes before anything is sent.

- **One row:** its **Sync** button.
- **Several rows:** tick them, then **Sync**. A selection carries across the
  list's pages, as in Content hub.
- **Everything pending:** apply **Hide items in sync** (or choose statuses),
  select all on each page of the list, and use **Sync** once.

Only rows that a sync would change can go: **Unpublished**, **New**,
**Changed**, **Moved** and **Reordered**. Other rows have their Sync button
disabled, and hovering it says why: nothing to sync (**In sync**), no
published version (**Not published**), a content type the target is missing
(**Incompatible**), the item isn't on this instance (**Only on target**,
**Deleted here**), it moved to another workspace here (**Moved here**: its changes
sync from there, and you move it on the target yourself), or you
don't have the Synchronize permission. You can still tick any row; the dialog
lists the rows that go first, and the others greyed out with the reason, and
sends only what can go.

In the dialog:

- **Restore on the target immediately**, or **Postpone restoration on the
  target** to a date and time.
- Untick rows you don't want to send.
- **Include forms** sends the forms the pages show (added with the Form
  widget) along with them, as in Kentico's own Sync dialog. It's there from
  Xperience 30.9.0 and starts unticked. Without the Synchronize permission
  for Forms, it's greyed out.

  <img src="images/include-forms.png" width="500" alt="Top of Xperience's Sync dialog: Restore on the target immediately or Postpone restoration on the target, then the Include forms checkbox with an info icon, above Select items and their dependencies to sync">
- **Detailed selection** lists the selected items with everything that goes
  with them (linked content items, parent pages), so you can leave some out.
  Forms aren't listed there, so a sync from Detailed selection sends none.
- After **Sync**, the dialog follows the sync until it finishes.

What the toolkit adds to a sync:

- **Reordered pages take their siblings along:** the other pages on the same
  level, in the same language, go too, so the order on the target matches.
- **Large selections are split** into syncs of at most 200 pages or 1,000
  content items, as Kentico recommends.

After a sync:

- Rows in a running sync show a grey **Syncing** tag; hover it for its
  progress. They can't be synced again until it ends.
- The list updates by itself: when you close Xperience's Sync dialog, the
  rows show **Syncing**, and once the target has restored the sync (usually
  within 30 seconds) they show their new status. A sync scheduled for later
  shows **Syncing** until about a minute after its time, when the target has
  applied it. Syncs started elsewhere, such as in the Content hub, show after
  Refresh.
- If a sync fails, a message at the top of the page says why and who started
  it, until those rows are synced again or 24 hours pass.
- Each sync is in Xperience's **List of content synchronizations**, and the
  Event log has an entry (source `ContentSyncToolkit`) listing the items it
  included and who started it.

On the Pages tab, the blue bar at the bottom of the dialog is empty: Xperience
fills it only for content items. Pages go with their linked content items and
missing parent pages, as when synced from the page tree.

On Xperience versions without this dialog, such as 30.8.0, Sync shows a
confirmation instead: **Sync selected** offers **Immediately** or **At a
scheduled time**, with the time in **Scheduled time**, and a row's own Sync
restores immediately.

To keep the pages read-only, set `ContentSyncToolkit:SyncActions` to `false`.
It also hides Move to recycle bin on target.

## Move to recycle bin on the target

Content Sync can't delete anything on the target. When the target turns it on,
the Pages and Content hub tabs can: items that are on the target but not on
this instance (**Only on target** and **Deleted here** rows) are moved to the
target's recycle bin, where they can be restored. Nothing changes on this
instance. The wording follows Kentico's own **Move to recycle bin** dialog.

**Turn it on, on the target.** Set `ContentSyncToolkit:DeleteFromSource` to
`true` in the target's configuration. The target needs Xperience 30.12.0 or
later (it has a recycle bin) and this toolkit version. Until then, the source
shows no Move to recycle bin on target actions.

**Who can delete.** The editor needs, on this instance, Content hub's
**Delete** permission in the workspace, or for pages **Access channel** and the
**Delete** page permission on the channel (or **Manage permissions**). On the
target there must be a user with the **same user name**, enabled, with the
permissions Kentico requires to delete the item there: for a page, **Read** and
**Delete** on the page and every child page moved with it. The target moves
them as that user, so its recycle bin shows them. Kentico's delete API checks no
permissions itself, so this check can't be turned off.

**How.** A row's **Move to recycle bin on target** button (the bin), or tick
rows and use **Move to recycle bin on target** above the list. A side panel,
**Move to recycle bin on *target*?**, lists before anything is moved:

- the **Pages** and **Content items** that will be moved, and under **Not
  moved** the ones that won't, with the reason: it's on this instance, its
  child pages are still here, the target user may not delete it;
- who is editing it on the target, if someone has it locked: as in Kentico, a
  locked item can still be moved to the recycle bin, which releases the lock;
- the **Child pages** moved with a page, as a tree (Kentico moves them with a
  page's last language variant), and a ticked child page under its ticked
  parent, counted once;
- whether it's the item's **last language variant** on the target (the whole
  item is moved) or its **other language variants** stay;
- how many items use it on the target;
- for a page, what happens **after removal**: the same redirect as when it was
  moved to the recycle bin here, if the page it redirects to is on the target;
  otherwise the page in its fallback language, or a 404 error. To redirect elsewhere, unpublish the page with a
  redirect here and sync it instead.

<img src="images/move-to-recycle-bin.png" width="500" alt="Side panel Move to recycle bin on Production (localhost:27511)?: under Pages, /Seasonal_menu, with After removal: visitors get a 404 error, its last language variant on the target, and one child page; under Not moved, /Articles/Coffee_Beverages_Explained because it's on this instance; a notice that moved items can be restored from the recycle bin on the target, and the Move 2 to recycle bin button">

**Move *n* to recycle bin** moves them, and the panel shows what happened to
each row. The list updates when you close it. At most 100 rows and 200 pages
(child pages included) at a time. Both instances log it in the Event log
(source `ContentSyncToolkit`): `DELETEONTARGET` here, `DELETEDFROMSOURCE` on the
target.

Forms can't be deleted this way: deleting a form removes its submissions, and
forms have no recycle bin.

## The Forms tab

From Xperience 30.9.0, when Content Sync can sync forms, **Forms** lists the
forms of this instance and the target. Earlier versions don't show it.

From Xperience 31.11.0, forms belong to workspaces, and the tab shows one
workspace at a time, chosen with Kentico's **Workspace** dropdown in the top bar,
as in Kentico's Forms application. It lists the workspaces where you can see
forms, and remembers your last choice like the other tabs. A form only on the
target is listed in the workspace of the same name here. Forms have no language
versions, so there's no language dropdown. Before 31.11.0, the tab lists every
form, without a dropdown.

| Column | Shows |
| --- | --- |
| Form name | Opens the form in Xperience's Forms application; a form only on the target opens there, in a new tab (↗) |
| Status | **New**, **Changed**, **Only on target** or **In sync** |
| Last modified | When the form was last changed here; for a form only on the target, there |

![Forms tab on Xperience 31.11.0, with the Workspace dropdown in the top bar and Staging → Production above the list: Event registration 2027 is Changed, Old survey is Only on target and links to the target, and four forms are In sync](images/forms-tab.png)

A form is **Changed** when anything Content Sync transfers differs: its name,
fields, Form Builder layout, submit button text, activity logging, access,
report fields, or (from 31.11.0) its workspace. A sync moves the form to the
same workspace on the target, so a form you moved here shows as Changed in its
new workspace until you sync it. Submissions, autoresponders, automation
processes and notifications don't count, because Content Sync doesn't transfer
them.

**Fields a sync removes.** If a field was deleted here since the last sync,
syncing the form deletes it on the target, with the data submitted in it, as
Kentico warns. Hover a Changed status to see which fields; Xperience's Sync
dialog marks the form with a warning icon and names them too. You can still
sync it.

Sync works as on the other tabs: a row's **Sync**, or ticked rows and **Sync**,
open Xperience's own Sync dialog in its Forms mode. There's no Detailed selection for forms, in
Xperience either. Content Sync can't delete a form, so a form only on the target
has to be deleted there.

Both instances need this version of the toolkit: an older target can't list its
forms, and the tab says so. The other tabs work as before.

## Statuses

The status color says what to do, and the label says what's different:

- **Red**: a developer has to act first; a sync would fail.
- **Orange**: you can sync it; the label says what a sync would change.
- **Grey**: a sync can't change it right now: publish it first, or it's only
  on the target, which Content Sync can't delete.
- **Green**: nothing to do.

The list is sorted the same way: red first, then orange, grey and green.
Hover the ⓘ next to **Status** for the same summary in the application:

![Status column tooltip summarizing each status, including Deleted here and Moved here](images/status-legend-tooltip.png)

| Status | Color | Meaning | What to do |
| --- | --- | --- | --- |
| **Incompatible** | Red | A compatibility error: Content Sync would fail, because the target is missing something this item uses or has it differently. | Ask a developer; hover the tag for what to deploy. |
| **Unpublished** | Orange | Unpublished here, still published on the target. | Sync it to unpublish it there. |
| **New** | Orange | Not on the target yet. | Sync it to create it (unpublished, if it's unpublished here). |
| **Changed** | Orange | The target has an older copy, or has it unpublished. | Sync it to update it. |
| **Moved** | Orange | At a different place in the page tree on the target. | Sync it, or the parent page that moved with it. |
| **Reordered** | Orange | Out of place among the pages on its level on the target. Only with `ComparePageOrder` on. | Use **Sync with all subpages** on the level's parent. |
| **Not published** | Grey | No published version here (unpublished, then edited again; or never published while the target has it). | Publish it; Content Sync can't sync it until then. |
| **Only on target** | Grey | On the target but not on this instance. | Nothing to sync: Content Sync can't delete. Open it on the target with the link on its name, and delete it there if it shouldn't be there. |
| **In sync** | Green | The target has the same published version. | Nothing. |

Hover a status tag for details about that item.

![Content hub tab, with the workspace and language dropdowns in the top bar, Staging → Production above the list and Hide items in sync applied, listing items as Unpublished, Changed, Not published, Moved here, Only on target and Deleted here; items not on this instance link to the target and Deleted here shows an In recycle bin link](images/content-hub-statuses.jpg)

### What each status covers

The situations below lead to each status. They follow what Content Sync can
and can't transfer, as described in Kentico's
[Content sync](https://docs.kentico.com/documentation/business-users/content-sync)
documentation.

**Incompatible**

- The target has a content type this item uses with different fields, for
  example because a field was added here but not deployed to the target.
- The target doesn't have the item's content type, language, website channel
  (pages) or workspace (content hub items) at all.
- The target has one of them, but it was recreated by hand instead of deployed,
  so it doesn't match.
- A linked item or parent page has one of these problems with its content type.
  Content Sync syncs them along with this item, so the whole sync fails. The
  tooltip names the item, for example "Linked item AeroPress: Content type Image
  has different field definitions on the source and target instance.", and
  adds that you can leave it out in **Detailed selection** if the target already
  has it.

Content Sync doesn't transfer these objects and fails for items that use them,
so a developer has to deploy them to the target first (CI/CD or a deployment
package). Incompatible takes the place of the item's other status. Its tooltip
uses the same message Kentico's Content Sync dialog shows for a compatibility
error, for example "Content type Image has different field definitions on the
source and target instance.", then says what a sync will do once it's fixed.
The languages, channels and workspaces of linked items, reusable field schemas,
image variants, member roles and project code aren't checked.

![Tooltip on an Incompatible tag: Content type Home page has different field definitions on the source and target instance](images/incompatible-tooltip.png)

**Unpublished**

- You unpublished an item here that was synced while published, so it's still
  live on the target. Syncing it unpublishes it there.

It's listed first among the statuses you can sync, because content taken down
here but still live on the target is the gap with the most consequences.

**New**

- You created and published an item here and haven't synced it yet, including
  a cloned item once it's published.
- You created a page and unpublished it before syncing: a sync creates it on
  the target, unpublished. (An unpublished content hub item the target doesn't
  have isn't listed, because Content Sync makes no change for it.)
- Right after a sync started outside the list, until the target applies it
  and the page is refreshed; see Refresh above.

**Changed**

- You published the item again here after its last sync, for example after
  editing and publishing it.
- The item is published here but unpublished on the target, for example
  because you published it again here after it had been unpublished on both.
  The tooltip says a sync publishes it there.

A changed item can also have a newer draft; the sync still sends the published
version (see In sync).

**Moved**

- You moved a page to another place in the page tree here. Moving doesn't
  republish a page, so this is found by comparing the page's full path.
- You moved one of its parents. All the pages under it are listed, because their
  paths changed too. **Sync this page** on the parent moves them all on the
  target.

Renaming a page doesn't move it: its path stays the same, and it shows as
**Changed** once published.

Syncing the page moves it on the target, but the pages it left and joined keep
their positions there. If your site depends on page order, follow Kentico's
advice and sync all pages on both levels.

Content hub folders aren't compared, because they only organize the
administration and don't affect what the site shows. An item moved to another
folder stays **In sync**. If you sync it, Content Sync moves it to that folder
on the target, creating the folder if needed; the old folder stays there.

**Reordered**

Only checked with `ComparePageOrder` on (see
[Configure source and target](#configure-source-and-target)).

- A page is out of place among the pages on its level on the target, for
  example after you reordered pages here, or after syncing only some pages of
  the level.

Content Sync sends each synced page's position with it, but pages you don't
include keep their old positions on the target. So syncing only some pages of
a level, such as a single new page, can leave the level in a different order
there. The status page marks the pages out of place, but Content Sync only
transfers an order change when the whole level is synced.

![Tooltip on a Reordered tag naming the page out of place and the level to sync](images/reordered-tooltip.png)

- Hover the tag: it names the page or pages that are out of place.
- To fix it, open the page tree, and on the level's parent page use **Sync with
  all subpages**.

**Not published**

- You unpublished an item here and then clicked **Create new version** to edit
  it again. Kentico puts it back in Draft (Initial), so it has no published
  version, and its Content Sync dialog greys it out: it can't be synced until
  it's published again. The tooltip says what the target has meanwhile,
  which is often the published version that was taken down here.
- The item was never published here, but the target has it, for example
  because the database was copied or a sync was interrupted. Only a draft
  exists here, so Content Sync can't sync it.

![Tooltip on a Not published tag: unpublished here, then edited again; Content Sync can't sync it until it's published again](images/not-published-tooltip.png)

Publish it to sync it: it then shows as **Changed** (or **In sync**, if the
target already has that version). This is different from editing a published
item, which Kentico calls Draft (New version): that item keeps its status (see
In sync).

**Only on target**

- You deleted the item here; Content Sync can't delete it on the target.
- Someone created the item directly on the target.

The item's name (its path on the Pages tab) is a link, marked ↗, that opens
it in the target's administration in a new tab, where you can delete it,
unpublish it, or schedule the unpublish. You need an account on the target;
sign in there if asked. The link needs the target on this toolkit version or
later; with an older target, the name is plain text.

If the target turns it on, the **Move to recycle bin on target** button moves
it to the target's recycle bin from the list; see
[Move to recycle bin on the target](#move-to-recycle-bin-on-the-target).

If the item was deleted here and is still in the recycle bin (Xperience 30.12.0
and later), its status reads **Deleted here**, the tooltip says who deleted it
and until when it can be restored, and **In recycle bin ↗** replaces its date,
opening the **Recycle bin** application in a new tab. To take it off the target
without signing in there: restore it, publish it, unpublish it with a redirect,
and sync it; the target unpublishes it and redirects its URL. You see this for
items you could find in the Recycle bin application: the ones you deleted, or
everyone's with **Manage recycle bin**. The **Only on target** filter includes
these rows.

![Deleted here row: the tooltip says who deleted the item here and until when it can be restored from the recycle bin, and an In recycle bin link replaces its date](images/deleted-here-tooltip.png)

If you moved a content item to another workspace here, its status reads **Moved
here** in the old workspace. Content Sync doesn't move items between workspaces:
a sync updates the item on the target, but leaves it in the workspace it was in
there. So move it to the same workspace on the target yourself, and don't delete
it there: it's the same item. Its changes sync from the workspace it moved to. The
tooltip names that workspace, or says "another workspace" if you can't open it.
The **Only on target** filter includes these rows.

In the workspace it moved to, the item is compared with its copy on the target,
wherever that is, so it reads **In sync** or **Changed** rather than **New**. Its
tooltip says which workspace it's still in on the target. This needs the toolkit
updated on the target too; with an older target, the item reads **New** there.

![Moved here tooltip: moved to Dancing Goat Events here, but still in this workspace on the target; Content Sync doesn't move items between workspaces, so move it to Dancing Goat Events on the target and don't delete it there](images/moved-here-tooltip.png)

**In sync**

- The target has the same published version, publish state and position.
- You edited a published item and saved it without publishing (Draft (New
  version)), moved that new version to a workflow step, or scheduled it to
  publish later. Content Sync only sends the published version, so the target
  still matches; the tooltip says there's a newer draft. Publish it to see
  **Changed**.
- The item is unpublished on both instances.

![Tooltip on an In sync tag noting a newer draft that isn't published yet](images/newer-draft-tooltip.png)

**Not listed**

Some items don't appear at all, because Content Sync can't sync them or they're
outside the current view:

- An item created and saved but never published (Draft (Initial)), still in
  a workflow step before its first publish, or with its first publish
  scheduled for later. Content Sync can't send never-published items, and its
  Sync dialog greys them out. Publish it to see it here, as **New**. (If the
  target already has it, it shows as **Not published** instead.)
- An unpublished content hub item the target doesn't have.
- Items in another language, website channel or workspace than the one
  selected in the top bar.
- Items not translated into the selected language, even when the language
  falls back to another. Content Sync syncs each language version separately.
- Pages you can't see in the page tree, and channels or workspaces you have no
  access to (see Give editors access).

### Other states

- **Content synchronization shows only Xperience's list**: Content Sync isn't
  configured as a source on this instance (`Source:Enabled` with a
  `Source:TargetUrl`), so there's nothing to compare.
- **A "Target unavailable" row**: the target couldn't be reached, rejected the
  secret, or doesn't have Content Sync's target role enabled. The **Event log**
  (source `ContentSyncToolkit`) says which: on this instance, why the target
  didn't answer (`TARGETUNREACHABLE`, `TARGETREJECTED`, `TARGETERROR`), and
  on the target, why it refused the request (`REQUESTREJECTED`: a different
  secret, or the target role off). Each problem is logged once when it starts,
  with `TARGETRECOVERED` when the target answers again, not on every page load.
  `TARGETOLDER` means the target runs an older version of the toolkit.
- **No rows**: nothing matches the applied filters, or the channel or
  workspace has no published content in the selected language.
- **A "Not available" row**: the address names a channel, workspace or
  language that doesn't exist or that you can't open, for example from an old
  bookmark. Choose another in the top bar.

## What is compared

- **Published and unpublished content, not drafts.** Each item is compared by
  its last published version, which is what Content Sync sends. See
  [Publication-state scope](specs/content-inventory-foundation.md#publication-state-scope).
- **Secured pages are included,** like any other page.
- **Dates are in your time zone,** in the Last published column, like the rest
  of the administration. The Published from and Published to filters use the
  server's time zone, so near midnight a day can differ slightly.
- **Timestamps, not content.** Status comes from publish dates (compared in
  UTC, so servers in different time zones are fine) and from publish state and
  position. Large clock differences between the two servers can still affect
  **Changed**.
- **What the page can't see:**
  - **Edits made directly on the target.** After a sync, the target's copy has
    the newer date, so later edits there still show as **In sync**. Kentico
    recommends editing only on the source; a sync overwrites target edits.
  - **Scheduled publish or unpublish dates.** Content Sync doesn't transfer
    them, and no status reflects them.
- **One language at a time.** Each language version is compared on its own,
  as Content Sync syncs them, so an item can be **In sync** in one language and
  **Changed** in another. Switch the language in the top bar to see another
  language's changes.
