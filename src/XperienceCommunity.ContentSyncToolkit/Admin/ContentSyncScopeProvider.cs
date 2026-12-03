using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Websites;
using CMS.Workspaces;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

internal sealed class ContentSyncScopeProvider(
    IInfoProvider<WebsiteChannelInfo> websiteChannelInfoProvider,
    IInfoProvider<ChannelInfo> channelInfoProvider,
    IInfoProvider<WorkspaceInfo> workspaceInfoProvider,
    IContentSyncScopeAccess scopeAccess,
    IProgressiveCache progressiveCache) : IContentSyncScopeProvider
{
    private const string CacheName = "XperienceCommunity.ContentSyncToolkit";

    // This service lives for one request: the lists are read once per request, however many steps ask.
    private Task<IReadOnlyList<ContentSyncScope>>? websiteChannelScopes;
    private Task<IReadOnlyList<ContentSyncScope>>? workspaceScopes;

    public Task<IReadOnlyList<ContentSyncScope>> GetWebsiteChannelsAsync(CancellationToken cancellationToken) =>
        websiteChannelScopes ??= ReadWebsiteChannelsAsync(cancellationToken);

    public Task<IReadOnlyList<ContentSyncScope>> GetWorkspacesAsync(CancellationToken cancellationToken) =>
        workspaceScopes ??= ReadWorkspacesAsync(cancellationToken);

    // Only the channels the signed-in user can open in Xperience's own Pages application, checked on
    // every request; the list they're picked from is cached.
    private async Task<IReadOnlyList<ContentSyncScope>> ReadWebsiteChannelsAsync(CancellationToken cancellationToken)
    {
        var visible = new List<ContentSyncScope>();
        foreach (var (scope, websiteChannelGuid) in await GetAllWebsiteChannelsAsync(cancellationToken))
        {
            if (await scopeAccess.CanViewWebsiteChannelAsync(websiteChannelGuid, cancellationToken))
            {
                visible.Add(scope);
            }
        }

        return visible;
    }

    // Only workspaces whose Content hub items the signed-in user can view, checked on every request.
    private async Task<IReadOnlyList<ContentSyncScope>> ReadWorkspacesAsync(CancellationToken cancellationToken)
    {
        var visible = new List<ContentSyncScope>();
        foreach (var scope in await GetAllWorkspacesAsync(cancellationToken))
        {
            if (await scopeAccess.CanViewWorkspaceAsync(scope.Id, cancellationToken))
            {
                visible.Add(scope);
            }
        }

        return visible;
    }

    // Every website channel, sorted, kept in Xperience's data cache until a channel changes.
    private Task<IReadOnlyList<(ContentSyncScope Scope, Guid WebsiteChannelGuid)>> GetAllWebsiteChannelsAsync(CancellationToken cancellationToken) =>
        progressiveCache.LoadAsync(
            async (settings, ct) =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency(
                    [$"{WebsiteChannelInfo.OBJECT_TYPE}|all", $"{ChannelInfo.OBJECT_TYPE}|all"]);

                var websiteChannels = await websiteChannelInfoProvider.Get()
                    .GetEnumerableTypedResultAsync(cancellationToken: ct);

                // WebsiteChannelInfo carries no name of its own; the channel name/display name Xperience's
                // own content-query APIs expect (e.g. ForWebsite(channelName, ...)) lives on the linked
                // ChannelInfo, joined by WebsiteChannelChannelID == ChannelID.
                var channels = (await channelInfoProvider.Get()
                    .GetEnumerableTypedResultAsync(cancellationToken: ct))
                    .Where(channel => channel.ChannelType == ChannelType.Website)
                    .ToDictionary(channel => channel.ChannelID);

                IReadOnlyList<(ContentSyncScope, Guid)> all = [.. websiteChannels
                    .Where(websiteChannel => channels.ContainsKey(websiteChannel.WebsiteChannelChannelID))
                    .Select(websiteChannel =>
                    {
                        var channel = channels[websiteChannel.WebsiteChannelChannelID];
                        return (new ContentSyncScope(websiteChannel.WebsiteChannelID, channel.ChannelName, channel.ChannelDisplayName), websiteChannel.WebsiteChannelGUID);
                    })
                    .OrderBy(pair => pair.Item1.DisplayName, StringComparer.OrdinalIgnoreCase)];
                return all;
            },
            new CacheSettings(60, CacheName, "WebsiteChannels"),
            cancellationToken);

    // Every workspace, sorted, kept in Xperience's data cache until a workspace changes.
    private Task<IReadOnlyList<ContentSyncScope>> GetAllWorkspacesAsync(CancellationToken cancellationToken) =>
        progressiveCache.LoadAsync(
            async (settings, ct) =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{WorkspaceInfo.OBJECT_TYPE}|all");

                var workspaces = await workspaceInfoProvider.Get()
                    .GetEnumerableTypedResultAsync(cancellationToken: ct);

                IReadOnlyList<ContentSyncScope> all = [.. workspaces
                    .Select(workspace => new ContentSyncScope(workspace.WorkspaceID, workspace.WorkspaceName, workspace.WorkspaceDisplayName))
                    .OrderBy(scope => scope.DisplayName, StringComparer.OrdinalIgnoreCase)];
                return all;
            },
            new CacheSettings(60, CacheName, "Workspaces"),
            cancellationToken);
}
