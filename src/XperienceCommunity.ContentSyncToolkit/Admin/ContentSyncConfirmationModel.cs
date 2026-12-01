using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;

namespace XperienceCommunity.ContentSyncToolkit.Admin;

/// <summary>
/// The Sync actions' confirmation form: when the target restores what's sent, as in Xperience's own
/// Sync dialog. See docs/specs/sync-actions.md, Confirmation.
/// </summary>
[CommandConfirmationModel]
public sealed class ContentSyncConfirmationModel
{
    internal const string Now = "now";
    internal const string Later = "later";

    [RadioGroupComponent(Label = "Restore on the target", Inline = false, Order = 1,
        Options = Now + ";Immediately\r\n" + Later + ";At a scheduled time")]
    public string When { get; set; } = Now;

    // Always shown: Xperience doesn't apply visibility conditions in a confirmation (seen on 30.8.0), so
    // a field shown only for the scheduled option never appeared, and the sync went immediately.
    [DateTimeInputComponent(Label = "Scheduled time", ExplanationText = "For At a scheduled time.", Order = 2)]
    public DateTime? RestoreAt { get; set; }

    /// <summary>When to restore; <see langword="null"/> for immediately.</summary>
    internal DateTime? ScheduledRestore => When == Later ? RestoreAt : null;

    /// <summary>At a scheduled time was chosen without a time: nothing is sent.</summary>
    internal bool IsMissingTime => When == Later && RestoreAt is null;

    internal const string MissingTimeMessage = "Choose the scheduled time, or Immediately.";
}
