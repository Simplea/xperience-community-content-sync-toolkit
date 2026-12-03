using Kentico.Xperience.Admin.Base;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>What the Delete on target dialog is configured with on the server.</summary>
public sealed class DeleteOnTargetProperties : IActionComponentProperties
{
    /// <summary>The target's name, as the lists show it.</summary>
    public string TargetName { get; set; } = string.Empty;
}

/// <summary>What the Delete on target dialog gets in the browser.</summary>
public sealed class DeleteOnTargetClientProperties : IActionComponentClientProperties
{
    public string ComponentName { get; init; } = string.Empty;

    public string TargetName { get; set; } = string.Empty;
}

/// <summary>
/// The Delete on target dialog: the toolkit's own React component (Kentico's documented custom action
/// component), opened from a row's action or from ticked rows. See docs/specs/delete-on-target.md.
/// </summary>
internal sealed class DeleteOnTargetComponent : ActionComponent<DeleteOnTargetProperties, DeleteOnTargetClientProperties>
{
    // Two presentations of the same plan: a side panel like Kentico's Sync dialog, with pages as a tree
    // (DeleteOnTargetPanel), and a plain dialog (DeleteOnTarget). See docs/specs/delete-on-target.md.
    internal const bool UseSidePanel = true;

    public override string ClientComponentName =>
        "@" + ContentSyncToolkitAdminModule.OrgName + "/" + ContentSyncToolkitAdminModule.ProjectName
        + (UseSidePanel ? "/DeleteOnTargetPanel" : "/DeleteOnTarget");

    protected override Task ConfigureClientProperties(DeleteOnTargetClientProperties clientProperties)
    {
        clientProperties.TargetName = Properties.TargetName;
        return base.ConfigureClientProperties(clientProperties);
    }
}
