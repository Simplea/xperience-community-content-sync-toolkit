# Feature specification: Content inventory and sync status foundation

Status: Implemented and runtime smoke-tested on Xperience by Kentico `31.7.2`
Repository: `Simplea/xperience-community-content-sync-toolkit`
Supported baseline: Xperience by Kentico `30.8.0` or newer (the first version
where Content Sync covers both content-hub items and website channel pages);
build-verified through `31.7.2`; .NET 8
Research date: 2026-08-11

## Context

Xperience Community Content Sync Toolkit is an independently owned integration
maintained by Simplea for Xperience by Kentico. It is a reusable library, not an
Xperience website and not a Kentico-owned product. The Dancing Goat project
under `examples/` is the integration host used to run and verify the library.

This specification covers the toolkit's shared foundation, not an end-user
feature by itself. Two planned editor-facing features —
[sync-status-admin-page](sync-status-admin-page.md) and
[content-tree-sync-indicators](content-tree-sync-indicators.md) — both need the
same missing capability: knowing what content exists on a target Xperience
instance and diffing it against the source. This foundation provides that
capability so both features consume one implementation instead of two. See
[Architecture](../Architecture.md) for how these pieces fit into the toolkit as
a whole.

## Research findings

As of the research date, the current Xperience by Kentico documentation and
shipped SDK confirm:

- Content Sync shipped in two phases, confirmed via Kentico's own refresh
  announcements: content-hub items in the **May 2025 Refresh (`30.5.0`)**, and
  website channel pages in the **July 2025 Refresh (`30.8.0`)**. Since this
  toolkit covers both content kinds from the start, `30.8.0` is the earliest
  version where it has anything to be useful for — an older version's Content
  Sync can't sync pages at all, regardless of what this toolkit's own query
  APIs could technically run against.
- Content Sync (the built-in feature, distinct from this toolkit) connects a
  source instance to a target instance over HTTPS using a shared secret
  (`ContentSynchronizationOptions.Source.TargetUrl`/`.Secret` on the source,
  `.Target.Enabled`/`.Secret` on the target). Synchronization tasks are stored
  in `CMS_Synchronization` and asset files under `~/assets/synchronizations`,
  applied by a "Content sync restoration" scheduled task on the target that
  runs every 30 seconds.
- The only sync-visibility UI — the **Content synchronization** application —
  lists the completed/scheduled syncs an instance has received, not a diff of
  what's missing.
- No documented public REST or Management API exists for a third party to query
  whether a given content item GUID exists on a target instance.
  `Kentico.Xperience.ManagementApi` (currently preview) was checked and only
  covers content-type/schema management, entirely under an `Internal`
  namespace — not applicable to content item instances.
- The relevant content-query APIs ship in `CMS.ContentEngine` (reusable content
  items: `IContentQueryExecutor`, `ContentItemQueryBuilder`,
  `ContentItemQueryBuilder.InWorkspaces(string[])`) and `CMS.Websites` (web
  pages: `ContentTypesQueryParametersExtensions.ForWebsite(ContentTypesQueryParameters,
  string websiteChannelName, PathMatch, bool)`), both transitively available via
  the `kentico.xperience.admin`/`kentico.xperience.webapp` packages already
  referenced by this repository. Confirmed directly against the shipped XML
  documentation for `kentico.xperience.core` `31.7.2` rather than assumed.
- Identity and staleness signals available on queried content:
  `SystemFields.ContentItemGUID` / `WebPageItemGUID`,
  `SystemFields.ContentItemCommonDataLastPublishedWhen`,
  `ContentItemCommonDataVersionStatus`. No content hash is exposed — only
  publish timestamps.

This specification therefore treats the inventory/diff foundation as a toolkit
extension with no equivalent in Xperience itself: nothing here wraps or extends
an existing product feature.

## Goal

Let a source instance determine, for a given website channel or content-hub
workspace, which of its local content items are missing, out of date, or
in sync on a configured target instance — without requiring direct database
access to the target and without depending on Kentico's internal Content Sync
implementation types.

## Data contract

### Configuration: Xperience's Content Sync settings

The toolkit complements Xperience's Content Sync and has no source or target
configuration of its own. Content Sync already configures everything the
toolkit needs — the target's URL and a shared secret, in the public
`CMS.ContentSynchronization.ContentSynchronizationOptions` — so the toolkit
reads those directly, through `IContentSyncToolkitSettings`:

| Toolkit behavior | Content Sync setting |
| --- | --- |
| This instance is a source, comparing against that target | `Source.Enabled` and an absolute `Source.TargetUrl` |
| Secret sent with inventory requests | `Source.Secret` |
| This instance answers inventory requests | `Target.Enabled` |
| Secret required on those requests | `Target.Secret` |

An instance's role therefore follows its Content Sync role exactly; one may be
both (for example, a staging environment that's a sync target of production
and a sync source toward a further environment). Every consumer (the HTTP
client, the secret validator, the admin page's "not configured" check) reads
the resolved settings.

Why not separate toolkit settings: an earlier version had its own
`TargetUrl`/`Secret`/`Enabled` settings, later with a fallback to Content
Sync's. Duplicating them made installers configure a second URL and secret,
and allowed the comparison to point at a different instance than the one
Content Sync pushes to. Without Content Sync the toolkit has nothing to
complement, so its settings were removed. Accepting Content Sync's target
secret on the inventory endpoint adds no exposure: whoever holds it can
already push content to the target. Content Sync requires the target on HTTPS
with a trusted certificate, so the toolkit's requests are HTTPS too.

The toolkit's own options are only what Content Sync has no equivalent for:

```csharp
public sealed class ContentSyncToolkitOptions
{
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan InventoryCacheDuration { get; set; } = TimeSpan.FromSeconds(90);
}
```

Verified live on 31.7.2 with only `ContentSynchronization__*` environment
variables on both rig instances: the target answered the Content Sync secret
with `200` and any other secret with `404`, and the source's status page
loaded without the "not configured" banner, fetching over
`https://localhost:27311`.

SaaS: Kentico configures Content Sync automatically for SaaS deployment
environments, from the connections defined in Xperience Portal. It does so
through the same options. `AddKenticoCloud(configuration)`, which Kentico's
SaaS `Program.cs` requires in every cloud environment, calls an internal
`AddXperienceCloudContentSynchronization` that binds
`ContentSynchronizationOptions` to the `CMSContentSynchronization`
configuration section the platform provides (checked by decompiling
`Kentico.Xperience.Cloud` 31.7.2). A LOCAL development source is configured by
hand with the Target URL and Connection secret Xperience Portal shows. Still
not verified on a real SaaS environment: what the platform puts in that
section, and that the SaaS edge lets the inventory GET requests through. Check
both before the first release.

Inventory responses carry `Cache-Control: no-store` (`ResponseCache` with
`NoStore` on the controller). Cloudflare, which fronts SaaS, wouldn't cache an
extensionless JSON route by default, but secret-gated responses must never
come from a shared cache.

### Inventory item

```csharp
public enum ContentInventoryItemKind { WebPage, ContentHubItem }

public sealed record ContentInventoryItem(
    Guid Guid,
    ContentInventoryItemKind Kind,
    string ContentTypeName,
    string ScopeName,             // website channel name or workspace name
    string LanguageName,
    string? TreePath,             // web pages only; null for content-hub items
    DateTime? LastPublishedWhen,  // UTC since schema version 2; see Time zones
    string? VersionStatus)
{
    public string Name { get; init; } = string.Empty;  // WebPageItemName / ContentItemName
    public int? Order { get; init; }                   // WebPageItemOrder; pages only, schema 2
    public string? DisplayName { get; init; }          // the name editors see; schema 3
    public string? ContentTypeDisplayName { get; init; } // schema 3
}
```

`Name`, `Order` and the display names were added after the first version as
init-only properties rather than positional parameters, so the positional
constructor stays source- and binary-compatible. `Name` is the item's code
name. `Order` is the page's position among its siblings, so a reorder can be
detected (see Comparison rules). `DisplayName` and `ContentTypeDisplayName` are
what editors see in Xperience; readers fall back to `Name` and
`ContentTypeName` when they're missing, as from a target on schema version 2.

### Display names

Editors know content hub items by the name the Content hub shows ("Guatemala
Finca El Injerto"), not by the code name (`GuatemalaFincaElInjerto-k3bwkxk3`),
so the admin page shows, searches and sorts by display names.

- **Content types:** `ClassDisplayName`, read once and kept in Xperience's data
  cache until a content type changes (see [Lookups and caching](#lookups-and-caching)).
- **Items:** the display name is stored per language in the item's language
  metadata (`ContentItemLanguageMetadataDisplayName`). Verified live and in the
  generated SQL: the content query doesn't join that table, so it can't return
  the column, and the metadata's Info class is in an `.Internal` namespace. The
  public `IContentItemManager.GetContentItemLanguageMetadata` returns one item
  per call. The inventory therefore reads the names in one extra query for the
  whole channel or workspace (the item IDs are a subquery on the channel's pages
  or the workspace's items, not a list sent from the application), through
  Kentico's public generic `ObjectQuery`,
  naming the object type (`cms.contentitemlanguagemetadata`) and its columns as
  strings. Both exist in 30.8.0 and 31.7.2. This ties the toolkit to an object
  type Kentico treats as internal, so it's a convenience with a fallback: if
  the query fails, the inventory keeps code names and the error goes to the
  event log. The two-version release check covers a rename.

Pages show their tree path in the admin page, which also says where they are;
their display name is on the wire too, for the content tree indicators.

### Time zones

Xperience stores date and time values in the time zone of the **server** the
application runs on, and the content query returns them with an unspecified
kind (confirmed live: the database held `20:04` server time, UTC−5, for a
publish at `01:04` UTC). Schema version 1 of this spec assumed UTC and sent the
values unchanged, so two instances in different time zones compared wrong
moments and "out of date" could flip either way; it only worked because both
rig instances shared a machine.

Since schema version 2, `ContentInventoryTime.ToUtc` converts every
`LastPublishedWhen` to UTC when the inventory is built, and the endpoint sends
it with a `Z` suffix. The source normalizes what it receives the same way: a
value without a time zone, which a target on schema version 1 sends, is taken
as the source's own local time — exactly how it was compared before, so a mixed
pair is no worse than it was.

`VersionStatus` is a plain string, not Kentico's `VersionStatus` enum, so the
wire contract does not couple to Kentico's internal type layout across
potentially different versions running on the source and target. Values:

| Value | Meaning |
| --- | --- |
| `"Published"` | The published version (an item with a newer draft is still sent this way). |
| `"Unpublished"` | Unpublished. `"Archived"` is read the same: 30.8.0's enum alias for it. |
| `"UnpublishedDraft"` | Since 1.0.0-beta.2: unpublished, then edited again; no published version. |
| `"NeverPublished"` | Since 1.0.0-beta.2: never published; only a draft. |

The two newer values were added without a schema version change: an older
toolkit version reads them as published (see Publication-state scope).

### Target endpoint

- Route: `xperience-community/content-sync-toolkit/inventory`.
- `GET .../web-pages?channelName={name}&languageName={name}` and
  `GET .../content-hub-items?workspaceName={name}&languageName={name}`.
- Required header: `X-ContentSyncToolkit-Secret`.
- Response body: `{ SchemaVersion: 5, GeneratedAtUtc, Items: ContentInventoryItem[] }`.
  `SchemaVersion` is a forward-compatibility hook for a source and target
  running different toolkit versions. `1`: publish dates in server-local time
  without a time zone. `2`: publish dates in UTC, plus `Order` for pages. `3`:
  plus display names, and the required-objects route below. `4`: the item ID
  routes below; the inventory itself is unchanged. `5`: content item GUIDs on
  those routes. Readers accept all five; an
  older reader ignores the fields it doesn't know.
- `GET .../required-objects` (schema 3): `{ SchemaVersion, GeneratedAtUtc,
  Objects: RequiredObject[] }`, the target's content types, languages, website
  channels and workspaces. See Required objects. A target on schema 2 or
  earlier answers `404`, which the source treats as "not checked".
- `GET .../web-page-ids` and `GET .../content-item-ids` (schema 4): the
  target's own IDs for items the source lists as Only on target, so the admin
  page can link to them on the target. See
  [Open items on the target](target-item-links.md). A target on schema 3 or
  earlier answers `404`, and those rows stay without links.
- Rejection (missing/wrong secret, or Content Sync's `Target.Enabled == false`): a bodiless
  `404`, which the host renders exactly as it renders any unknown URL — see
  Security and privacy.

### Required objects

Content Sync doesn't transfer content types, languages, channels or
workspaces, and a sync fails for an item whose objects the target doesn't have
exactly. Kentico's documentation: objects are matched "based on their GUID
identifiers and all available data. It is not sufficient to manually recreate
objects with the same code name (with the exception of languages, which are
only validated by their code name)." The toolkit warns before an editor tries
such a sync.

```csharp
public enum RequiredObjectKind { ContentType, Language, WebsiteChannel, Workspace }

public sealed record RequiredObject(RequiredObjectKind Kind, Guid Guid, string Name, string DisplayName)
{
    public string? DefinitionHash { get; init; }  // content types: SHA-256 of ClassFormDefinition
}
```

- `ILocalRequiredObjectsService` lists an instance's website and reusable
  content types (email and headless content isn't synced), languages, website
  channels (`ChannelGUID`) and workspaces. The target serves its list; the
  source compares its own against it.
- `RequiredObjectsComparer` (pure) reports, for each local object: **missing
  on target** (no GUID match, and no code-name match); **different GUID on
  target** (same code name, different GUID: recreated by hand rather than
  deployed); or, for content types, **definition differs** (same GUID,
  different field definition hash). Languages are matched by code name only.
- The definition hash stands in for "all available data": a type deployed with
  CI/CD or a deployment package has a byte-identical `ClassFormDefinition` on
  both instances (verified on the rig: all 29 content types match), so a
  difference means fields were changed on one side only. The definition itself
  isn't sent.
- `IContentSyncStatusService.CheckRequiredObjectsAsync` fetches the target's
  list (cached like an inventory) and compares. The status methods attach the
  relevant issues (`RequiredObjectIssues`) to each item Content Sync still has
  to push (any status a sync would change): its content type, its language, and its
  channel (pages) or workspace (content hub items). They only ask the target
  when some item needs a push. A failed or unsupported check never fails the
  status: items are compared as before, without issues.
- Content Sync sends an item with everything it links to, at any depth, and a
  page with its parents, and refuses the whole sync if any of them has an
  incompatible content type. So when a content type has an issue, the status
  methods also attach it to each pushed item that reaches an item of that type,
  with `RequiredObjectIssue.ViaLinkedItem` naming the linked item or parent page.
  An issue the item has itself isn't repeated.
- `ILocalContentLinksService` reads the links into a `ContentLinkGraph`, and
  `FindItemsLinkingTo` walks them backwards from the items of the type, so one
  pass per incompatible type covers every item, cycles included. It reads
  content item references (`cms.contentitemreference`) of the published and
  unpublished versions in the language, which is what a sync sends. Links are
  only read when a content type has an issue and an item needs a push, so a
  compatible target costs nothing. If reading them fails, the error is logged
  and items are checked by their own objects only.
- Parents are found by tree path among the listed pages
  (`RequiredObjectsComparer.FindParentOfType`), so they need no query.
- Not checked: the languages, channels and workspaces of linked items, reusable
  field schemas, image variant definitions, member roles, the channels a
  reusable item is used in, and project code (Page Builder components, routing).
  Kentico's documentation lists these too.

Verified live on the rig (31.7.2): with the target's Image content type
definition changed and its Events workspace given another GUID, the Content
hub tab showed both in the banner, and the Image item missing on the target
said in its Status tooltip that it can't sync yet; restoring the values
cleared both. Since 1.0.0-beta.2 there's no banner: such items show the
Incompatible status, with each object in the tooltip.

Linked items, verified live on the rig (31.9.1). `/Products/Clone_AeroPress`
links to the AeroPress product, which links to the AeroPress image. With a field
caption of the Image content type changed on the source in the admin UI, that
page, `/Products/AeroPress` and the AeroPress product in the Content hub showed
Incompatible, each saying "Linked item AeroPress: Content type Image has
different field definitions on the source and target instance.", and
`/Products/AeroPress_Filters`, already in sync, stayed In sync: only items a
sync would change are checked. With matching definitions, **Sync this page** on
`/Products/Clone_AeroPress` finished and the page reached the target.

## Local inventory behavior

`ILocalContentInventoryService` exposes two methods, not one method with a
kind discriminator, because the underlying query shapes genuinely differ:

```csharp
public interface ILocalContentInventoryService
{
    Task<IReadOnlyList<ContentInventoryItem>> GetWebPagesAsync(
        string websiteChannelName, string languageName, CancellationToken cancellationToken);

    Task<IReadOnlyList<ContentInventoryItem>> GetContentHubItemsAsync(
        string workspaceName, string languageName, CancellationToken cancellationToken);
}
```

Both take the channel/workspace name as an explicit parameter rather than
relying on ambient `IWebsiteChannelContext`, because the implementation must
answer for whatever scope a remote caller asks about, not "the current
request's channel." Both read the items in batches (see [Large
inventories](#large-inventories)) and return one complete in-memory list — see
Out of scope for why wire-level pagination is not part of this version.

Two things the original specification got wrong, corrected after verification
against a live two-instance test rig (not just doc/reflection inspection — see
[Contributing-Setup](../Contributing-Setup.md) for how to stand up the same
rig):

- `ContentItemQueryBuilder.ForContentTypes(...)` does **not** default to "all
  content types" when given an empty configuration — a live instance throws
  `"Cannot generate query without limiting content types"`. The doc phrasing
  ("Limits the collection... to...") implied an unfiltered baseline; it does
  not have one. `GetContentHubItemsAsync` therefore first enumerates every
  reusable content type's class name and passes that explicit list to
  `.OfContentType(...)`, using `CMS.DataEngine.DataClassInfoProvider`
  instantiated directly (`new DataClassInfoProvider()`), not injected — that
  class implements `CMS.DataEngine.Internal.INotManagedByContainer`, so
  Kentico deliberately excludes it from DI and expects direct construction,
  unlike `IContentQueryExecutor` and most other Info providers.
- An unknown website channel or language makes the content query **throw**
  (`ArgumentException` "Unable to find website channel…",
  `InvalidOperationException` "Language '…' does not exist"); only an unknown
  workspace quietly matches nothing. Found by a live check after the first
  release of this spec: the target answered `500` with the exception text, which
  both broke the "empty inventory" rule below and made the source report
  "Target unavailable" whenever the target lacked a channel or language the
  source had. `LocalContentInventoryService` now checks that the channel (of
  website type) and the language exist, through a small `IContentScopeLookup`,
  and returns an empty inventory if not. The check isn't a timing-safe
  operation, but an unknown and an empty scope both return the same body.
- The controller in [Target endpoint](#target-endpoint) must be declared `public`,
  not `internal`. ASP.NET Core's default `ControllerFeatureProvider` silently
  excludes non-public classes from controller discovery — the route never
  registers at all, and requests fall through to the host application's own
  404 handling with no error indicating why.

### Large inventories

The inventory is read in batches of 20,000 items by content item ID (keyset
paging): each batch is `WhereGreater(ContentItemID, <highest ID of the previous
batch>)`, ordered by `ContentItemID`, with `TopN(20000)`, and reading stops at the
first batch with fewer items. Both the published and the unpublished queries
(see [Inventory queries](#inventory-queries)) are read this way.

The first release used `Offset` with 500-item batches. Measured on the
two-instance rig with 20,000 pages and 20,000 Content hub items (31.9.1, local
SQL Server):

| Inventory of 20,000 | `Offset`, 500 per batch | Keyset, 5,000 per batch |
| --- | --- | --- |
| Pages query | ~3.9 s | ~0.4 s |
| Content hub query | ~1.8 s | ~0.2 s |
| Target endpoint, pages (8 MB) | 3.6-5.4 s | ~0.5 s |
| Target endpoint, Content hub (7 MB) | 1.8-2.2 s | ~0.3 s |

`Offset` re-reads every earlier row for each batch, so the total grows with the
square of the inventory size. Each batch also has a fixed cost across every
content type it covers, which is why batches are large: keyset paging with
500-item batches still took ~0.9 s for the Content hub query. Display names
(one more query) add ~0.1 s, and the comparison ~5-25 ms.

Batches were 5,000 items until 1.0.0-beta.7. With the database in another
region than the application (a local instance on a cloud database), each
query is a round trip of 0.1-0.2 s, so the number of queries matters more than
their size. Measured on a site with ~35,000 Content hub items and an Azure SQL
database: the inventory took ~2.2 s in 5,000-item batches and 0.7-1.0 s in
20,000-item ones. Display names batched by 1,000 IDs were another ~35 queries;
the single query with a subquery replaced them.

The queries also name the columns they read (`Columns(...)`): the content item
ID, language ID, publish state and last publish date, plus the GUID, code name,
and for pages the tree path and order. `ContentTypeName` isn't a column; the
content query provides it either way. Without the list, every system column of
every row was read and discarded:

| Inventory of 20,000, per request | All columns | Named columns |
| --- | --- | --- |
| Pages query | ~500 ms, 205 MB allocated | ~270 ms, 90 MB allocated |
| Content hub query | ~280 ms, 110 MB allocated | ~175 ms, 70 MB allocated |

The whole inventory is held in memory while a request compares it: the local
one for the request, the target's for the cache duration (see
`InventoryCacheDuration`). Values most items share (content type name and
display name, channel or workspace, language, publish state) are kept once per
response rather than once per item, which brings the target's cached list for
20,000 pages from ~12 MB to ~7 MB.

With both changes, a listing request on a 20,000-item channel takes ~0.3 s
(paging, sorting, searching) and ~1 s with Refresh, which also fetches the
target's inventory. Measured with the target on the same machine; a remote
target adds the transfer of its 7-8 MB response.

### Lookups and caching

Besides the inventory, a list needs the objects around it: the website
channels and workspaces for the top bar, languages and content types for the
filters and display names, and the required objects to compare with the
target's. These change rarely, and Xperience's own admin keeps them in its data
cache. Until 1.0.0-beta.7 the toolkit read them again for every request, and
loading a list makes about seven requests (the page, its rows, the counts,
the dropdowns), so the same lookups ran several times over.

They now follow Kentico's own pattern:

- **Lists of objects** (website channels, workspaces, languages, content types,
  content type display names, the local required objects) are loaded through
  `IProgressiveCache` with a cache dependency on the object type's `|all` key
  (`cms.workspace|all`, `cms.class|all`, and so on), so saving or deleting any
  such object clears them immediately. The 60-minute duration is only a
  ceiling.
- **Single objects** come from `IInfoProvider<T>.GetAsync(name)`, which reads
  through Xperience's info cache for channels, languages and workspaces.
- **The signed-in user** is the `AdminApplicationUser` that
  `IAuthenticatedUserAccessor` already holds, rather than a second read by user
  name. Whether they're an administrator, and their roles, are read once per
  request.
- **Permissions aren't cached across requests.** Which channels and workspaces a
  user can open is checked on every request against Xperience's own permission
  service, so a role change applies on the next page load.

The local inventory itself isn't cached: an editor who just published expects
the list to show it. Verified on the rig with an administrator and a user
limited to some workspaces: the same channels and workspaces open, with the same
counts, rows and enabled Sync buttons, before and after the change; renaming a
workspace shows the new name on the next load.

Measured on the site above (~35,000 Content hub items, Azure SQL database,
repeat loads): the Pages list went from ~9.5 s to ~2 s and the Content hub list
from ~10.4 s to ~3.6 s, with the toolkit's own queries per load down from ~44
to 7 and from ~30 to 9.

## Comparison rules

`ContentSyncStatusComparer` is pure, static logic matching local and remote
inventory by GUID. Each status names what a sync from the source would do on
the target, so consumers don't need a second field to explain it:

| Status | Meaning |
| --- | --- |
| `New` | Only on the source; a sync creates it. |
| `Unpublished` | Unpublished on the source, still published on the target; a sync unpublishes it. |
| `Changed` | The target's copy is out of date: published on the source after it, or unpublished on the target while published on the source; a sync updates (and publishes) it. |
| `Moved` | A page at a different tree path on the target. |
| `Reordered` | A page out of place among its siblings on the target; only with `ComparePageOrder` on. |
| `NotPublished` | No published version on the source (unpublished, then edited again; or never published while the target has it); Content Sync can't sync it until it's published. |
| `OnlyOnTarget` | Only on the target; Content Sync can't delete it. |
| `InSync` | Nothing to do. |

`ContentSyncStatusExtensions.NeedsSync` is true for every status except
`NotPublished`, `OnlyOnTarget` and `InSync`. Whether the target can accept the item (see
Required objects) is separate: `ContentSyncStatusItem.HasCompatibilityIssues`.

1.0.0-beta.1 had four statuses (`MissingOnTarget`, `OutOfDateOnTarget`,
`ExtraOnTarget`, `InSync`) plus a `Reason` for `OutOfDateOnTarget`;
1.0.0-beta.2 replaced them with the statuses above. (A beta.2 draft also had
`PublishPending`, folded into `Changed` because editors do the same thing for
both, and `UnpublishPending`, renamed `Unpublished`.) The verification records
below keep the names used at the time.

| Local present | Remote present | Local timestamp | Remote timestamp | Status |
| --- | --- | --- | --- | --- |
| no | yes | — | — | `OnlyOnTarget` |
| yes | no | — | — | `New` |
| yes | yes | null | any | `InSync` |
| yes | yes | not null | null | `Changed` |
| yes | yes | not null | not null | `Changed` if local > remote, else `InSync` (equal timestamps are `InSync`) |

Timestamps are compared in UTC (see Time zones). Publication state is checked
before this table (see Publication-state scope), and two page rules after it,
because moving or reordering a page changes neither its version nor its publish
date (position lives on the page record, `WebPageItemTreePath` and
`WebPageItemOrder`, not on its published version):

- **Moved:** both sides have the page, the table says `InSync`, but
  the tree paths differ (case-insensitively) → `Moved`.
- **Reordered:** only with `ContentSyncToolkitOptions.ComparePageOrder` on (off
  by default: the order only matters on a site that displays pages in tree
  order, and a partial sync often changes it). For each parent level, the pages
  present on both sides are compared by their **relative** order. If it differs,
  the `InSync` pages out of place become `Reordered`; the rest of the level stays
  `InSync`, so one difference doesn't list a whole level. Order values can't be
  compared directly: a page that exists on only one side shifts every later
  sibling's value. Kentico's
  [Content sync](https://docs.kentico.com/documentation/business-users/content-sync#sync-moved-or-reordered-pages)
  documentation says reordered or moved pages need **all** pages on the level
  synced, so the tooltip says to sync the level. A page out of place that's
  already pending keeps its status. Skipped when either side has no `Order` (a
  schema 1 target).
  Each marked page also carries a `ContentSyncReorder`: the level's parent path
  (and the parent page, when it's in the inventory, for its display name) and
  the **pages out of place**, the fewest pages whose removal leaves the rest of
  the level in the same order on both sides (the pages outside a longest
  common subsequence of the two orders, found in O(n log n); ties resolve the
  same way every time). The usual cause is a partial sync: Content Sync sends
  each synced page's order value, and pages left out keep their old values on
  the target, so one page that wasn't synced ends up in another position.
  Pages that **share an order value on the target** count as out of order:
  Kentico then shows them in whatever order the database returns, so their
  order there is undefined. Breaking such ties by GUID (as the first version
  did) can report a level `InSync` while the target's site shows it in another
  order.

Verified live on 31.7.2: dragging `(Clone) On Roasts` above `On Roasts` in the
source's page tree swapped their `WebPageItemOrder` (7/6 → 6/7) and left both
publish dates unchanged. The status page then showed every page under
`/Articles` that also exists on the target as `OutOfDateOnTarget`, with "Page
order on this level changed here. To reorder the target, sync all pages on this
level."; `/Articles/Clone_Coffee_processing_techniques`, which exists only on
the source, stayed `MissingOnTarget`. Before the reorder the same level was
`InSync`, which also confirmed that a page present on only one side doesn't
cause a false reorder.

The move rule, verified live on 31.9.1 by dragging pages in the source's tree:
moving `Grinders` from `/Navigation_menu/Store` to `/Navigation_menu` changed its
tree path and left its publish date and version count unchanged, and it showed as
`Moved`. **Sync this page** on it alone moved it on the target and cleared the
row. Moving `Store` with its 4 child pages under `/Navigation_menu/Articles`
listed all 5 as `Moved`; **Sync this page** on `Store` alone moved all 5 on the
target. Renaming a page changes its display name but not `WebPageItemTreePath`
or `WebPageItemName`, so there's no false `Moved`: it shows `Changed` once
published. Sibling order on the target isn't fixed by such a sync.

Content folders aren't compared. Verified live on 31.9.1: moving a content item
to another folder changes only `ContentItemContentFolderID` (no new version, no
new publish or modified date), so the item stays `InSync`. A sync of that item
does create the folder on the target and moves the item into it; the old folder
stays there, empty. Kentico documents folders as a way to organize the admin that
can't control content delivery, so nothing on the site differs.

Workspaces are compared one at a time, so a content item moved to another
workspace looks missing on each side: `OnlyOnTarget` in the old workspace and
`New` in the new one. The move changes neither version nor publish date. The
status stays `OnlyOnTarget`, but the Content hub tab looks up that listing page's
rows on this instance (`ContentSyncWorkspaceMoveLookup`). A row whose item is here
in another workspace, with a variant in the listed language, reads **Moved here**,
and its tooltip says not to delete it. A workspace the user can't open isn't named.

Corrected in November 2026: an earlier version of this note said a sync from the
new workspace moves the item on the target. It doesn't: on 31.9.1, a sync, from the
status list or from Xperience's own Content hub, restores the item in the workspace
it's in on the target. The new workspace now compares the item with that copy. See
[moved-between-workspaces.md](moved-between-workspaces.md).

Also seen on the rig: syncing only some articles moved them to their source
positions on the target, but `Coffee Beverages Explained`, not in that sync,
kept its old order value there and so came first on the target and third on
the source. The status page marked the level, and the out-of-place page is
exactly that one; Sync with all subpages on Articles brought the level back to
`InSync`.

End to end on 31.7.2, with the Playwright CLI:

1. Dragged `Which brewing fits you?` from last to first in the source's page
   tree. Every article showed **Order differs on target**, and the tooltip
   named only that page.
2. Used **Sync this page** on it. Kentico also synced the articles it links to,
   which brought their source order values, so two pairs of articles ended up
   sharing a value on the target (3/3 and 8/8), and the target's page tree
   showed one pair (`On Roasts`, `(Clone) On Roasts`) in the opposite order to
   the source. The first version of this rule reported the level `InSync` here,
   because its GUID tie-break happened to match the source; with the tie rule
   above, the level shows Order differs and the tooltip names one page of each
   tied pair.
3. Used **Sync with all subpages** on Articles. The level returned to `InSync`,
   and the target's page tree matched the source's order.

Each status is specific enough to explain itself (see the table above), so
`ContentSyncStatusItem` has no separate reason field.

This remains a timestamp comparison across two independently running servers,
so it's sensitive to clock skew between instances. No content hash is available
to compare instead: Content Sync only exposes publish timestamps, and Kentico's
public `HashCalculationHelper` only hashes its own compatibility reports. It
also can't see edits made directly on the target after a sync (the target's
copy then has the newer date, so it reads `InSync`); Kentico's
[documentation](https://docs.kentico.com/documentation/business-users/content-sync#editing-process-when-using-content-sync)
says to edit only on the source, so this is documented rather than solved.
A content fingerprint (a hash of field values per item, computed on each side)
would close it, and is deferred: see Out of scope.

A failed remote fetch (target unreachable, rejected, or erroring) must never be
treated as "target has zero items" — that would make every local item falsely
report as `New`. `IContentSyncStatusService` surfaces fetch failure
as `TargetAvailable = false` and does not run the comparer in that case.

### Status ordering for consumers

The comparer returns items unordered. Features that list them should use one
shared order, so the same content reads the same way everywhere:

1. Incompatible items first (`HasCompatibilityIssues`), since they need a developer before
   anyone can sync them.
2. Content still live on the target that was taken down here, then what a
   sync would create, update, move or reorder, then what only the target has,
   then what a sync can't change, then what's done: `Unpublished`, `New`,
   `Changed`, `Moved`, `Reordered`, `NotPublished`, `OnlyOnTarget`, `InSync`.
3. Within a status, most recently published first (the local publish date, or
   the target's for `OnlyOnTarget`); never-published items last.
4. Then by path or name.

The [sync status admin page](sync-status-admin-page.md#sorting) uses this as
its default sort (`ContentSyncStatusListingSupport.StatusSortRank` and
`ApplySort`). It lives with the admin page rather than in this foundation
because ordering is presentation; if
[content-tree-sync-indicators](content-tree-sync-indicators.md) needs it, move
it next to the comparer instead of duplicating it.

## Publication-state scope

Both inventories (local, and the target's via its endpoint) list what Content
Sync can act on, per Kentico's
[Content sync](https://docs.kentico.com/documentation/business-users/content-sync)
documentation:

| Item state | In the inventory? | Why |
| --- | --- | --- |
| Draft (Initial), a custom workflow step before the first publish, or a scheduled first publish | Yes, `VersionStatus = "NeverPublished"`, but only to tell the comparer the item exists here | Content Sync cannot synchronize never-published items (greyed out in its dialog, verified live), so the comparer never lists one on its own. Listing them as `New` would ask an editor to do something they can't. When the other instance has the item, it shows as `NotPublished` here instead of `OnlyOnTarget`; a never-published item on the target is ignored, so the source's published item shows as `New`. |
| Published | Yes, `VersionStatus = "Published"` | — |
| Published, with a pending Draft (New version) or workflow step | Yes, compared by its last **published** version | Content Sync synchronizes the latest published version, not the draft — so a pending draft does not make the item out of date. Kentico added syncing such items in 30.8.0, this toolkit's minimum. The admin page mentions the draft in the status tooltip (see the admin page spec). |
| Unpublished (published once, then unpublished) | Yes, `VersionStatus = "Unpublished"` | Content Sync can push an unpublish: unpublished pages without restriction, and unpublished content-hub items when the target has them published. |
| Unpublished, then re-drafted (Draft (Initial) with a `LastPublishedWhen`) | Yes, `VersionStatus = "UnpublishedDraft"` | Kentico's Content Sync dialog greys it out (verified live on 31.9.1), so it can't be synced until it's published again. It's listed so it doesn't look deleted: left out, the target's copy showed as `OnlyOnTarget` with a "delete it on the target" hint while the item still existed here. The comparer classifies it as `NotPublished`, whatever the target has. On the target side, it has no published version, so it counts like an unpublished item. `"UnpublishedDraft"` and `"NeverPublished"` are new inventory values (no schema change); an older toolkit version treats them as published. Not Kentico's `Draft`, which is a new version of an item that's still published. |
| Secured (requires authentication) | Yes, in any of the states above | Content Sync syncs secured items like any other. |

In practice: a newly created or cloned item only appears once it's published.
That's expected, not a bug.

### Scenarios

Every lifecycle state, what Content Sync can do with it, and what the status
page shows. Verified live on 31.9.1 where marked.

On the source:

| Item state | Kentico state | Content Sync | Status page |
| --- | --- | --- | --- |
| New, never published | Draft (Initial), no publish date | Can't sync (greyed out, verified) | Not listed (verified) |
| New, in a workflow step before the first publish | Workflow step | Can't sync | Not listed (verified: an unpublished Articles page) |
| New, first publish scheduled | Scheduled | Can't sync until published | Not listed; **New** once published |
| Published | Published | Syncs | Compared |
| Published, then edited and saved | Draft (New version) | Syncs the published version | Its status, plus the newer-draft note (verified) |
| Published, new version in a workflow step | `VersionStatus.Draft` with a step | Syncs the published version | Same (verified: Ready for review) |
| Published, new version scheduled | `VersionStatus.Draft`, scheduled | Syncs the published version; scheduling isn't synced | Same (verified) |
| Published, unpublish scheduled | Published | Syncs as published; scheduling isn't synced | Compared |
| Unpublished | Unpublished | Pushes the unpublish | **Unpublished**, **In sync**, or **New** for a page (verified) |
| Unpublished content hub item the target doesn't have | Unpublished | No change (Kentico docs) | Not listed |
| Unpublished, then edited again | Draft (Initial) with a publish date | Can't sync (greyed out, verified) | **Not published** (verified) |
| Never published here, but the target has it | Draft (Initial), no publish date | Can't sync | **Not published** |
| Deleted here | Recycle bin | Can't delete on the target | **Only on target** |
| Not translated into the selected language | No language variant | One language at a time | Not listed (verified) |

On the target:

| Item state | Status page |
| --- | --- |
| Missing | **New** |
| Published | Compared |
| Published, with its own newer draft | Compared by the published version; edits made on the target aren't visible |
| Unpublished | **Changed** ("a sync publishes it there") or **In sync** (verified) |
| Unpublished, then edited again | Counts as unpublished |
| Never published (only a draft, for example after an interrupted sync) | Ignored: the source's item shows as **New** |

Verified live on 31.9.1 (October 2026): a content item (Macap M2D) unpublished
on the source and then edited with **Create new version** became Draft
(Initial) with its `LastPublishedWhen` kept; Kentico's Content Sync dialog
greyed it out with Sync disabled. Before the `UnpublishedDraft` rule the status
page showed it as `OnlyOnTarget` ("…not on this instance… delete it on the
target"); with it, the page shows `NotPublished` (then labeled Draft), "The target still has it
published." Republishing it showed `Changed` ("Published here, unpublished on
the target" after the unpublish had been synced), and a sync brought it back
to `InSync`.

Verified live on 31.9.1 (October 2026), for pages and content items:

- A new Article page and a new Reference content item, saved but never
  published (Draft (Initial)), weren't listed. Kentico's own Sync dialog showed
  the content item greyed out with Sync disabled. An article created under the
  Articles section's workflow and never published wasn't listed either.
- A published, in-sync page (Contacts, SEO title changed) and content item
  (Hario Mini Mill Slim, name changed), each saved as Draft (New version),
  stayed **In sync**: they're compared by their published versions.

### Inventory queries

Each inventory runs two content queries, both with
`IncludeSecuredItems = true`, and merges them (a GUID is never listed twice;
the published row wins):

1. **Published versions** — the default `ForPreview = false`, which returns
   each item's published version even when a newer draft exists.
2. **Items without a published version** — `ForPreview = true`, restricted to
   `ContentItemCommonDataVersionStatus` Unpublished or InitialDraft. Two
   queries rather than one `ForPreview = true` query, because the latter
   returns a pending draft's row in place of the published version for
   published-with-draft items, changing what those are compared by.

The second query's rows get their `VersionStatus` from constants, not from
`VersionStatus.ToString()` (see the naming difference below): `"Unpublished"`,
or for an InitialDraft row `"UnpublishedDraft"` when it has a
`LastPublishedWhen` (unpublished, then edited again) and `"NeverPublished"`
when it doesn't.

Both queries call `InLanguage(languageName, useLanguageFallbacks: false)`. With
the default fallbacks, an item with no variant in the language came back with
its fallback language's data, labelled with the requested language: on the
test rig, Spanish (which falls back to English) listed all 20,279 pages
although only 9 had a Spanish variant. Content Sync syncs one language
variant, so an untranslated item isn't listed. The admin page's ID and draft
lookups (`ContentSyncItemIdResolver`) turn fallbacks off too. Fallbacks also
made translated items wrong: the display name query took its language from
the first row, often an English fallback, so Spanish pages showed English
names; and an item never published in Spanish showed its English published
version. Verified live on 31.9.1: the Spanish inventories list exactly the
items with a Spanish variant (7 pages and 2 content hub items on the source,
6 and 2 on the target), with Spanish names, and English is unchanged. A target
older than this change still applies fallbacks, so a source on this version
shows its untranslated items as **Only on target** in that language until the
target is upgraded.

`IncludeSecuredItems` defaults to `false`. Before it was set, a secured page
(Dancing Goat's `/Articles/Coffee_Beverages_Explained`) was missing from both
inventories, so the admin page never listed it at all.

### Comparison rules for publication state

No wire-contract change: the rules use the existing `VersionStatus` field.
They're evaluated before the timestamp rule, because unpublishing keeps
`LastPublishedWhen`:

| Local | Remote | Status |
| --- | --- | --- |
| Unpublished page | absent | `New` (Content Sync can create it) |
| Unpublished content-hub item | absent | left out — Content Sync makes no change for a new unpublished content item |
| Unpublished | Published | `Unpublished` |
| Published | Unpublished | `Changed` |
| Unpublished | Unpublished | the timestamp rule |
| absent | Unpublished | `OnlyOnTarget` (the existing rule) |
| UnpublishedDraft | anything, or absent | `NotPublished` |
| NeverPublished | Published or Unpublished | `NotPublished` |
| NeverPublished | absent | left out — nothing to sync, and nothing on the target |
| Published | UnpublishedDraft | `Changed` (no published version on the target) |
| any | NeverPublished | as if absent on the target: `New`, or left out |

`"Archived"` counts as unpublished (see below), and a missing (`null`)
`VersionStatus` counts as published.

`Unpublished` is its own status because it's the riskiest gap: content taken
down here is still live on the target. A page published here and unpublished
on the target is `Changed`, since the editor does the same thing as for a
newer edit; the admin page's tooltip says a sync publishes it there.

**Mixed versions.** A target running an older toolkit version doesn't send
unpublished items, so an item unpublished on that target is reported as it was
before: `New`. That's no worse than before the change.

This changed `ContentSyncStatusComparer`'s classification but not any public
signature — a minor-version change under this repository's release policy.

### Verification results (live two-instance rig, 31.7.2)

- **Unpublishing keeps the publish timestamp.** Unpublishing a page changes
  its `ContentItemCommonDataVersionStatus` to `Unpublished` (3) on the same
  row and leaves `ContentItemCommonDataLastPublishedWhen` unchanged. Timestamps
  alone can never detect an unpublish, so the state rules above are required.
  The both-unpublished case can still use the timestamp rule.
- **The query works.** A `Where` on `ContentItemCommonDataVersionStatus =
  Unpublished` inside `ContentItemQueryBuilder` with `ForPreview = true`
  returns exactly the unpublished items. With the default
  `ForPreview = false`, it returns nothing.
- **Before the change, the gap reproduced:** an unpublished source page that
  the target still had published showed as `ExtraOnTarget`.
- **After the change:**
  - unpublishing `/Articles/Donate_with_us` on the source (published on the
    target) shows it as `OutOfDateOnTarget`, with the tooltip "Unpublished
    here, still published on the target", and its row still links to the page;
  - unpublishing a content-hub item that's missing on the target removes it
    from the list;
  - unpublishing `/Articles/Origins_of_Arabica_Bourbon` on the **target**
    (published on the source) shows it on the source as `OutOfDateOnTarget`,
    with the tooltip "Published here, unpublished on the target", after
    Refresh — previously it would have been `MissingOnTarget`;
  - the secured page `/Articles/Coffee_Beverages_Explained` appears in both
    inventories and shows as `InSync`.

  All three items were published again afterwards.
- **`VersionStatus` naming differs by version.** Values are `InitialDraft=0`,
  `Draft=1`, `Published=2`, `Unpublished=3` on both 30.8.0 and 31.x, but
  30.8.0 also declares `Archived = 3`. For a duplicated value, .NET doesn't
  guarantee which name `ToString()` returns, so an older instance may report
  an unpublished item as `"Archived"`. The comparer treats `"Archived"` and
  `"Unpublished"` as the same state.
- **Draft (Initial) doesn't always mean never published.** Creating a new
  version of an *unpublished* page moves that row to `InitialDraft` (0) while
  keeping its original `LastPublishedWhen`. Such an item matches neither query
  above; `LastPublishedWhen` is what distinguishes "never published" from
  "unpublished, then re-drafted". Such an item was first left out; since
  1.0.0-beta.2 the unpublished query also returns it, as `"UnpublishedDraft"`
  (see the table above).
- **Content Sync of an unpublished page absent on the target creates it
  there, unpublished.** Verified with Xperience's own Content Sync between the
  two rig instances (target on HTTPS with a trusted development certificate;
  see [Contributing-Setup](../Contributing-Setup.md#connecting-xperiences-own-content-sync)).
  `/Articles/Clone_On_Roasts`, unpublished on the source and absent on the
  target, showed as `MissingOnTarget` ("Unpublished here, and not on the
  target yet"); **Sync this page** created it on the target as `Unpublished`
  within about 10 seconds, after which it showed as `InSync` ("Unpublished on
  both instances"). Publishing it on the source then showed `OutOfDateOnTarget`
  ("Published here, unpublished on the target"), and syncing again made it
  published on the target and `InSync`.

## Administration integration

This foundation has no administration UI of its own. It is consumed by the two
editor-facing features, each registered through the same public
`AddContentSyncToolkit()` startup extension this specification defines.
Register via `services.AddContentSyncToolkit()`. Source and target come from
Content Sync's configuration (see Configuration); the only options tune the
source's requests:

```csharp
services.AddContentSyncToolkit(options =>
{
    options.RequestTimeout = TimeSpan.FromSeconds(30);
    options.InventoryCacheDuration = TimeSpan.FromSeconds(90);
});
```

Everything the extension registers — the controller's application part, the
secret validator, and the typed HTTP client — is registered unconditionally,
regardless of whether the current instance is configured as a source, a
target, both, or neither. Runtime behavior is gated entirely by
`ContentSyncTargetSecretValidator` on the target side and by
`ContentInventoryClient` failing fast with a clear error when no target URL is
resolved on the source side.

## Server workflow and consistency

For each source-side status request:

1. Query local inventory for the requested scope (channel or workspace),
   always fresh — no caching of the local half.
2. Check the remote-fetch cache (`{kind}|{scopeName}|{languageName}`, default
   90-second TTL from `Source.InventoryCacheDuration`); on a miss, call the
   target's endpoint. Each status method also has an overload taking
   `forceRefresh`: when `true` it skips the cache lookup, fetches fresh, and
   stores the fresh result for later calls. The admin page's **Refresh** uses
   it; it doesn't change the TTL.
3. On any fetch failure, return `ContentSyncStatusResult(TargetAvailable: false, Items: [])`
   without running the comparer.
4. On success, run `ContentSyncStatusComparer` over the local and (cached or
   fresh) remote inventory and return the classified result.

For each target-side inventory request: validate the shared secret
(constant-time comparison), then query local inventory for the requested scope
and return it. No caching on the target side — a target only ever answers about
its own local state, which is a single cheap database read per request.

## Security and privacy

- The target endpoint is service-to-service, not an authenticated Xperience
  administration user — it does not use the
  `[Authorize(AuthenticationSchemes = ...)]` admin-identity pattern used
  elsewhere in the Xperience ecosystem. Authentication is a shared secret
  transmitted over HTTPS, matching Content Sync's own connection model.
- Secret comparison must use `CryptographicOperations.FixedTimeEquals`, not a
  standard string comparison, to avoid a timing side channel.
- Content Sync's `Target.Enabled == false`, a missing configured secret, and a wrong or
  missing provided secret must all produce the identical response (`404`, no
  distinguishing body) — a caller must not be able to distinguish "this
  instance isn't a configured target" from "the secret is wrong" from "the
  route doesn't exist." The rejection is therefore a `404` with **no body**, not
  `NotFoundResult`: `[ApiController]` gives a client error result a
  ProblemDetails body even when an authorization filter short-circuits, and an
  unknown URL never has one. Without a body, the host's own 404 handling (for
  example `UseStatusCodePagesWithReExecute`) renders it like any unknown URL.
  Verified live on 31.7.2: a rejection and an unknown URL return the same
  Dancing Goat 404 page, differing only in per-request form IDs, which also
  differ between two requests to the same unknown URL.
- The response body must contain only the fields defined in the data contract:
  GUID, kind, content type name, scope name, language, tree path, publish
  timestamp, version status. No field values, no user information, no other
  content metadata.
- Treat the requested `channelName`/`workspaceName` and `languageName` as
  untrusted input; an unknown scope or language name returns an empty
  inventory, not an error that could confirm or deny the existence of a
  channel/workspace/language by its message content. Verified live on 31.7.2
  for an unknown channel, workspace, and language on both actions.

## Compatibility and API gate

Verified directly against the shipped XML documentation for
`kentico.xperience.core` at both the minimum supported version (`30.8.0`) and
the latest build-verified version (`31.7.2`) — present and identically shaped
at both:

- `CMS.Websites.ContentTypesQueryParametersExtensions.ForWebsite(ContentTypesQueryParameters, string websiteChannelName, PathMatch, bool)`
  — explicit-channel-name scoping, not the ambient `IWebsiteChannelContext`
  that Dancing Goat's own examples rely on;
- `CMS.ContentEngine.ContentItemQueryBuilder.InWorkspaces(string[])` — explicit
  workspace-name scoping;
- `CMS.Websites.ContentQueryExecutorExtensions.GetWebPageResult<T>(IContentQueryExecutor, ContentItemQueryBuilder, Func<IWebPageContentQueryDataContainer, T>, ContentQueryExecutionOptions, CancellationToken)`
  — raw per-row mapping with no dependency on `RegisterContentTypeMappingAttribute`,
  so the foundation works across whatever content types a consuming
  application defines, not just ones it registers a model for;
- `CMS.Websites.IWebPageContentQueryDataContainer : CMS.ContentEngine.IContentQueryDataContainer`
  (confirmed via assembly reflection, not just doc inference) — a web page row
  carries both `WebPageItem*` fields and the inherited `ContentItem*` fields
  (`ContentItemGUID`, `ContentTypeName`, `ContentItemCommonDataLastPublishedWhen`,
  `ContentItemCommonDataVersionStatus`) in one object;
- `CMS.Websites.PathMatch.Children(string path, int nestingLevel = -1)` — the
  default `-1` means "all levels," confirmed via reflection;
- `CMS.ContentEngine.WhereParameters.WhereGreater(...)` with `.OrderBy(...)` and
  `.TopN(...)` on the query-level parameters — the batches of [Large
  inventories](#large-inventories) — and `.Columns(...)` to read only the
  columns the inventory maps. `Offset` is documented for paging, but its
  cost grows with the offset; `TopN` cannot be combined with it in the same
  query scope;
- `CMS.ContentEngine.ContentItemQueryBuilder.InLanguage(string languageName, bool useLanguageFallbacks)`
  — fallbacks off, so only the language's own variants are listed (see
  [Inventory queries](#inventory-queries)).

Production code must not reference namespaces or types marked `.Internal` or
use reflection to access non-public members at runtime (the reflection above
was a one-time API-surface verification during specification, not a runtime
dependency). If any required behavior cannot be implemented using supported
APIs, revise this specification's scope explicitly before implementation
continues.

## Error behavior

- Unknown channel, workspace, or language name (local or remote): empty
  inventory result, not an error. On the source this means a channel or
  language the target doesn't have yet shows every item as `New`,
  not "target unavailable."
- Remote target unreachable, TLS/connection failure, or timeout:
  `ContentInventoryFetchStatus.Unreachable`; surfaced by the orchestrating
  service as `TargetAvailable = false`.
- Remote target reachable but rejects the request (missing/wrong secret,
  disabled): `ContentInventoryFetchStatus.Rejected`; surfaced the same way as
  `Unreachable` — a caller of `IContentSyncStatusService` does not need to
  distinguish "misconfigured" from "unreachable" to render a safe "target
  status unavailable" state.
- Unexpected error deserializing or processing a response:
  `ContentInventoryFetchStatus.Error`; also surfaced as `TargetAvailable = false`.
- Local query failure (for example, a database error): let the exception
  propagate; this is an operational failure of the instance itself, not a
  sync-status condition to model.

## Suggested component boundaries

- `ContentSyncToolkitOptions`: the toolkit's own settings (request timeout,
  inventory cache duration).
- `IContentSyncToolkitSettings` / `ContentSyncToolkitSettings`: the source and
  target settings, read from Xperience's Content Sync configuration (see
  Configuration).
- `ILocalContentInventoryService` / `LocalContentInventoryService`: local
  content querying, present on every installation regardless of role.
- `IContentScopeLookup` / `ContentScopeLookup`: checks a requested website
  channel and language exist before querying, so the guard is testable
  without a database.
- `ContentInventoryController`: target-side wire endpoint.
- `ContentSyncTargetSecretValidator`: isolated, independently testable secret
  validation, shared by the controller's authorization filter.
- `IContentInventoryClient` / `ContentInventoryClient`: source-side HTTP call
  to a configured target.
- `IContentInventoryCache` / `ContentInventoryCache`: short-TTL cache scoped to
  the remote fetch only.
- `ContentSyncStatusComparer`: pure diff logic, no dependencies.
- `ILocalRequiredObjectsService` / `LocalRequiredObjectsService`: an
  instance's content types, languages, website channels and workspaces, served
  by the target and compared on the source.
- `RequiredObjectsComparer`: pure required-objects comparison, no dependencies.
- `IContentSyncStatusService` / `ContentSyncStatusService`: orchestrates the
  above; the only component the two editor-facing features depend on directly.

Keep Xperience-specific query construction inside `LocalContentInventoryService`
so the comparer, cache, and orchestrator stay testable without a live database,
matching this repository's established testing convention (see
[Contributing-Setup](../Contributing-Setup.md)).

## Test strategy

### Unit tests

Full coverage, hand-rolled fakes, no mocking framework (matching this
repository's established convention):

- secret validator: disabled-regardless-of-secret, empty configured secret,
  missing/null/wrong/differing-length provided secret, exact match with
  `Enabled = true`, case sensitivity;
- controller authorization: missing secret, wrong secret, and disabled target
  all short-circuit before the local inventory service is touched, for both
  actions — covered by the filter's own tests (bodiless 404, identical for
  every rejection) plus a test that the filter is applied at controller level
  with no action opting out;
- local inventory guard: an unknown channel or language returns an empty
  inventory without running a query;
- comparer: both empty; local-only (`New`); remote-only
  (`OnlyOnTarget`); equal timestamps; newer local; newer remote; both null;
  local-null/remote-present; local-present/remote-null; duplicate GUIDs within
  one side (defined behavior, not an unhandled exception); a mixed batch;
  pass-through of `ContentTypeName`/`ScopeName`/`TreePath`/`LanguageName`;
- cache: hit within TTL returns without invoking the fetch; expiry via a fake
  `TimeProvider`; distinct keys (kind, scope name) don't collide; zero/negative
  TTL always misses;
- orchestrating service: local is re-queried every call even on a remote
  cache-hit; remote fetch is skipped within TTL; cache keys don't
  cross-contaminate web-page and content-hub scopes; an unreachable/rejected
  target produces `TargetAvailable = false` and is never silently diffed as an
  empty inventory;
- client: correct route and query string, secret header attached, successful
  envelope deserialization, non-2xx status maps to `Rejected` rather than
  throwing, an unreadable 2xx body (HTML, truncated JSON, JSON `null`) maps to
  `Error`, simulated network failure maps to `Unreachable`; schema 3 display
  names; the required-objects route, and a target without it as `Rejected`;
- required objects: missing, different GUID and different definition per kind;
  languages by code name; no hash on either side skips the definition; objects
  of another kind don't match; an item's issues are its type, language and
  scope only; the definition hash is stable; the orchestrating service attaches
  issues only to items that need a push, never asks the target when nothing
  does, keeps comparing when the check fails, and caches the target's list;
- DI registration: resolves every registered interface without error; calling
  `AddContentSyncToolkit` twice remains idempotent.

### Integration and runtime tests

Run against both the minimum supported and latest verified Xperience versions,
using the Dancing Goat integration host:

- registering the toolkit as a target, calling the endpoint with a correct
  secret, and verifying the returned inventory matches Dancing Goat's actual
  published pages/content-hub items for a real channel and workspace;
- calling the endpoint with a missing or wrong secret, and with
  Content Sync's `Target.Enabled = false`, verifying an identical `404` response in all three
  cases;
- configuring one Dancing Goat instance as source and a second as target,
  publishing/unpublishing content on the source, and verifying the diffed
  result updates accordingly within the configured cache TTL.

## Acceptance criteria

- `AddContentSyncToolkit()` registers a working target endpoint and source
  client from a single call, following this repository's established DI
  registration pattern.
- A target instance with Content Sync's `Target.Enabled = true` and a configured secret
  answers inventory requests for a given channel or workspace with accurate
  local content data.
- A target instance with Content Sync's `Target.Enabled = false`, or any caller presenting a
  missing or incorrect secret, receives an identical rejection response.
- A source instance correctly classifies local content against a live target's
  inventory into the statuses in Comparison rules.
- A target that is unreachable or rejects the request never causes local
  content to be misreported as missing.
- The implementation passes compatibility validation on `30.8.0` and `31.7.2`
  without depending on internal Xperience APIs.

## Out of scope

- Any administration UI — covered by
  [sync-status-admin-page](sync-status-admin-page.md) and
  [content-tree-sync-indicators](content-tree-sync-indicators.md).
- Content fingerprints (content-hash-based staleness detection); publish
  timestamps, publication state, tree path, and sibling order only. Deferred,
  not rejected: Kentico provides no content hash, so the toolkit would compute
  one per item on each side (sending only the hash, never field values), with
  the open questions of query cost and of values that legitimately differ
  between instances (IDs, asset URLs). Lower priority because Kentico says to
  edit only on the source.
- Detecting deletions as such. Content Sync can't delete on the target
  (Kentico's documentation: "Content synchronization cannot be used to delete
  items on the target instance"), so an item deleted on the source is simply
  `OnlyOnTarget`; consumers explain that it has to be deleted on the target by
  hand.
- Wire-level pagination or continuation tokens; internal looping produces one
  complete in-memory response.
- Multi-target support; one source diffs against exactly one configured target
  URL.
- Secret rotation tooling beyond a configuration change and restart.
- A "discover all channels/workspaces" convenience method; callers always pass
  an explicit scope name.
- Checking everything Content Sync needs on the target: the languages, channels
  and workspaces of linked items, reusable field schemas, image variants, member
  roles and project code aren't checked (see Required objects).
- Triggering an actual Content Sync operation from the diff result — this
  foundation is read-only visibility. Initiating a sync remains Xperience's
  own **Sync this page**/**Sync with all subpages**/Content hub **Sync**
  actions. Checked against the `30.8.0` API: the services that create a
  synchronization (`ISynchronizationManager`, `ISynchronizationService`,
  `ISynchronizationCommandManager`) are all in `.Internal` namespaces, which
  Compatibility and API gate rules out, so this isn't possible with public APIs.

## References

- [Content sync](https://docs.kentico.com/documentation/business-users/content-sync)
- [Content sync configuration](https://docs.kentico.com/documentation/developers-and-admins/configuration/content-sync-configuration)
- [Architecture overview](../Architecture.md)
- [.NET API compatibility rules](https://learn.microsoft.com/en-us/dotnet/core/compatibility/library-change-rules)
