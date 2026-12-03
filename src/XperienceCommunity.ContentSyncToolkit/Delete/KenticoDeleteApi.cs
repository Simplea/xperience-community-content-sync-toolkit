using System.Reflection;

using CMS.ContentEngine;
using CMS.Websites;

namespace XperienceCommunity.ContentSyncToolkit.Delete;

/// <summary>
/// Kentico's delete API with the recycle bin, bound at run time: <c>DeleteWebPageParameters</c> and
/// <c>DeleteContentItemParameters</c>, with <c>Permanently</c>, arrived with the recycle bin in 30.12.0,
/// and the toolkit builds against 30.8.0, where <c>Delete</c> is permanent. Without them, Delete on target
/// isn't offered (see docs/specs/delete-on-target.md, Principles). Public types and members only.
/// </summary>
internal static class KenticoDeleteApi
{
    private static readonly Type? pageParameters = Type.GetType("CMS.Websites.DeleteWebPageParameters, CMS.Websites");
    private static readonly Type? itemParameters = Type.GetType("CMS.ContentEngine.DeleteContentItemParameters, CMS.ContentEngine");

    private static readonly MethodInfo? pageDelete = pageParameters is null
        ? null
        : typeof(IWebPageManager).GetMethod("Delete", [pageParameters, typeof(CancellationToken)]);

    private static readonly MethodInfo? itemDelete = itemParameters is null
        ? null
        : typeof(IContentItemManager).GetMethod("Delete", [itemParameters, typeof(CancellationToken)]);

    /// <summary>Whether this Xperience version deletes into the recycle bin through the API.</summary>
    public static bool HasRecycleBin =>
        pageDelete is not null && itemDelete is not null
        && pageParameters!.GetProperty("Permanently") is not null
        && itemParameters!.GetProperty("Permanently") is not null;

    /// <summary>Moves a page's language version to the recycle bin, redirecting visitors to another page if given.</summary>
    public static Task DeletePageAsync(IWebPageManager manager, int webPageItemId, string languageName, int? redirectToWebPageItemId, CancellationToken cancellationToken)
    {
        object parameters = Activator.CreateInstance(Required(pageParameters), webPageItemId, languageName)!;
        pageParameters!.GetProperty("Permanently")!.SetValue(parameters, false);
        if (redirectToWebPageItemId is int redirect)
        {
            (pageParameters.GetProperty("RedirectToWebPageID")
                ?? throw new InvalidOperationException("This Xperience version can't redirect from a deleted page."))
                .SetValue(parameters, redirect);
        }

        return (Task)Required(pageDelete).Invoke(manager, [parameters, cancellationToken])!;
    }

    /// <summary>Moves a content item's language version to the recycle bin.</summary>
    public static Task DeleteContentItemAsync(IContentItemManager manager, int contentItemId, string languageName, CancellationToken cancellationToken)
    {
        object parameters = Activator.CreateInstance(Required(itemParameters), contentItemId, languageName)!;
        itemParameters!.GetProperty("Permanently")!.SetValue(parameters, false);

        return (Task)Required(itemDelete).Invoke(manager, [parameters, cancellationToken])!;
    }

    private static T Required<T>(T? value) where T : class =>
        value ?? throw new InvalidOperationException("This Xperience version has no recycle bin, so Delete on target isn't available (30.12.0 and later).");
}
