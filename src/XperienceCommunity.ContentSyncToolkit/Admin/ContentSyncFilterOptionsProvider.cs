using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.ContentSyncToolkit.Inventory;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

internal sealed class ContentSyncFilterOptionsProvider(
    IInfoProvider<ContentLanguageInfo> contentLanguageInfoProvider,
    IProgressiveCache progressiveCache) : IContentSyncFilterOptionsProvider
{
    // Both lists are kept in Xperience's data cache, which drops them as soon as a language or content
    // type changes.
    public Task<IReadOnlyList<ContentSyncLanguage>> GetContentLanguagesAsync(CancellationToken cancellationToken) =>
        progressiveCache.LoadAsync(
            async (settings, ct) =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{ContentLanguageInfo.OBJECT_TYPE}|all");
                return await ReadContentLanguagesAsync(ct);
            },
            new CacheSettings(60, "XperienceCommunity.ContentSyncToolkit", "ContentLanguages"),
            cancellationToken);

    public Task<IReadOnlyList<ContentSyncContentType>> GetContentTypesAsync(ContentInventoryItemKind kind, CancellationToken cancellationToken) =>
        progressiveCache.LoadAsync(
            async (settings, ct) =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{DataClassInfo.OBJECT_TYPE}|all");
                return await ReadContentTypesAsync(kind, ct);
            },
            new CacheSettings(60, "XperienceCommunity.ContentSyncToolkit", "ContentTypes", kind.ToString()),
            cancellationToken);

    private async Task<IReadOnlyList<ContentSyncLanguage>> ReadContentLanguagesAsync(CancellationToken cancellationToken)
    {
        var languages = await contentLanguageInfoProvider.Get()
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. languages
            .Select(language => new ContentSyncLanguage(language.ContentLanguageName, language.ContentLanguageDisplayName, language.ContentLanguageIsDefault))
            .OrderBy(language => language.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    private static async Task<IReadOnlyList<ContentSyncContentType>> ReadContentTypesAsync(ContentInventoryItemKind kind, CancellationToken cancellationToken)
    {
        string contentTypeType = kind == ContentInventoryItemKind.WebPage
            ? ClassContentTypeType.WEBSITE
            : ClassContentTypeType.REUSABLE;

        // DataClassInfoProvider is deliberately excluded from DI by Kentico; see
        // LocalContentInventoryService.GetReusableContentTypeNamesAsync.
        var classes = await new DataClassInfoProvider().Get()
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. classes
            .Where(dataClass => dataClass.ClassContentTypeType == contentTypeType)
            .Select(dataClass => new ContentSyncContentType(dataClass.ClassName, dataClass.ClassDisplayName))
            .OrderBy(contentType => contentType.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }
}
