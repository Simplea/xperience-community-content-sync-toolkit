# Content Sync Toolkit for Xperience by Kentico

[![CI: Build and Test](https://github.com/Simplea/xperience-community-content-sync-toolkit/actions/workflows/ci.yml/badge.svg)](https://github.com/Simplea/xperience-community-content-sync-toolkit/actions/workflows/ci.yml)

## Description

Xperience Community Content Sync Toolkit is an open-source toolkit that helps
content editors work with Xperience by Kentico's Content Sync feature. Content
Sync lets editors push pages and content hub items to a target instance, but it
gives no visibility into what is still missing there. This toolkit adds that
visibility with **sync status** pages in Xperience's own **Content
synchronization** application (under **Configuration**), which compare this
instance with its Content Sync target, with what's still pending listed first:

- **Pages** and **Content hub** tabs with one status per item: Incompatible,
  Unpublished, New, Changed, Moved, Not published, Only on target, or In sync
  (plus Reordered, if you turn on the page order check),
  with a multi-select status filter, search and a link to each item's editor.
  Items only on the target link to their editor on the target.
- Kentico's own channel or workspace and language dropdowns in the top bar, as
  in Content hub and Pages. Each tab opens on what's still pending, in the
  channel or workspace and language you last chose.
- Explanations of what to sync, including pages moved without being republished.
- **Incompatible** items, which a sync would fail for because the target is missing
  a content type, language, channel or workspace this instance has, with what
  a developer needs to deploy.
- Kentico's own permissions: editors only see the channels, workspaces and
  pages they can see in Xperience.
- Sync from the list: one row or a selection, through Xperience's own Content
  Sync dialog, with Xperience's Synchronize permission. Reordered pages take
  their level along, and each sync is followed and logged.
- A **Forms** tab (from Xperience 30.9.0): New, Changed, Only on target or In
  sync per form, with the fields a sync would remove, and Sync as on the other
  tabs. Pages can take their forms along with **Include forms**.
- **Move to recycle bin on target**, if the target turns it on: items only on
  the target (deleted here, or created there) are moved to the target's recycle
  bin from a row or a selection, after a review of what will be moved. The
  target checks the same user's permissions there. Targets from Xperience 30.12.0.
- The instances being compared at the top of each tab, with a dot for whether
  the target answered, and a **Feedback** link to GitHub Discussions with your
  toolkit and Xperience versions filled in. When the target doesn't answer or
  rejects the request, the Event log says why.
- Built for large sites: a tab of 20,000 pages opens in about a third of a
  second.

![Pages tab in Content synchronization: the language dropdown in the top bar, the instances compared (Staging → Production, with a green dot) and a Feedback link above the list, Hide items in sync applied, and pages listed as Incompatible, Unpublished, New, Changed, Moved and Reordered, with Modified by and a Sync button on each row](https://raw.githubusercontent.com/Simplea/xperience-community-content-sync-toolkit/main/docs/images/pages-statuses.jpg)

Hover a status to see what it's based on and what to do. An incompatible item
names what the target is missing, in the same words as Kentico's Content Sync
dialog:

![Tooltip on an Incompatible tag: Content type Home page has different field definitions on the source and target instance; a developer needs to deploy it to the target first](https://raw.githubusercontent.com/Simplea/xperience-community-content-sync-toolkit/main/docs/images/incompatible-tooltip.png)

With the optional page order check, a reordered page says what's out of place and how to fix it:

![Tooltip on a Reordered tag: page order on this level differs on the target, Brewers is in a different position; use Sync with all subpages on Store](https://raw.githubusercontent.com/Simplea/xperience-community-content-sync-toolkit/main/docs/images/reordered-tooltip.png)

It uses Xperience's own Content Sync settings, so there's nothing extra to set
up. Inline indicators in Xperience's page tree and Content
hub are planned.

This is a **beta**: APIs and behavior may change before `1.0.0`.

The project is developed and maintained by Andres Villenas at SimpleA.

## Requirements

### Library Version Matrix

| Xperience Version | Library Version |
| ----------------- | --------------- |
| 30.8.0 or newer   | 1.0.0-beta.6    |

Runtime-verified on 30.8.0, 30.9.0, 30.12.0, 31.9.1 and 31.11.0.

See the [compatibility policy](https://github.com/Simplea/xperience-community-content-sync-toolkit/blob/main/docs/Compatibility.md) for the supported range.

### Dependencies

- [ASP.NET Core 8.0](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
- [Xperience by Kentico](https://docs.kentico.com)

## Package Installation

Add the package to the Xperience application on **both** instances, the
Content Sync source and target:

```powershell
dotnet add package XperienceCommunity.ContentSyncToolkit --prerelease
```

Then register it in `Program.cs`:

```csharp
using XperienceCommunity.ContentSyncToolkit;

builder.Services.AddContentSyncToolkit();
```

Both instances must run the same Xperience version (a Content Sync
requirement) and the same toolkit version.

## Full Instructions

View the [Usage Guide](https://github.com/Simplea/xperience-community-content-sync-toolkit/blob/main/docs/Usage-Guide.md) for setup, configuration, and
how to use the sync status pages.

## Contributing

Instructions for contributing to this project are available in
[CONTRIBUTING.md](https://github.com/Simplea/xperience-community-content-sync-toolkit/blob/main/CONTRIBUTING.md).

Maintainers can find the versioning and publishing procedure in the
[Release Process](https://github.com/Simplea/xperience-community-content-sync-toolkit/blob/main/docs/Release-Process.md).

## License

Distributed under the MIT License. See [`LICENSE.md`](https://github.com/Simplea/xperience-community-content-sync-toolkit/blob/main/LICENSE.md) and
[`THIRD-PARTY-NOTICES.md`](https://github.com/Simplea/xperience-community-content-sync-toolkit/blob/main/THIRD-PARTY-NOTICES.md) for more information.

## Support

This project is maintained by Andres Villenas and SimpleA. It is not an official
Kentico product and is not covered by Kentico product support.

Report problems through the repository's [GitHub issues](https://github.com/Simplea/xperience-community-content-sync-toolkit/issues).
