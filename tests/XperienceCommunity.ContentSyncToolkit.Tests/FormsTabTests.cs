using System.Reflection;

using CMS.DataEngine;

using XperienceCommunity.ContentSyncToolkit.Admin;
using XperienceCommunity.ContentSyncToolkit.Inventory;
using XperienceCommunity.ContentSyncToolkit.Sync;
using XperienceCommunity.ContentSyncToolkit.SyncStatus;

namespace XperienceCommunity.ContentSyncToolkit.Tests;

// The Forms tab: how forms are compared, listed and synced. See docs/specs/forms-tab.md.
public class FormsTabTests
{
    private const string Definition = """
        <form>
          <field column="FormID" columntype="integer" guid="cb462b70-df56-4128-b325-82775472a590" isPK="true" />
          <field column="FormInserted" columntype="datetime" guid="822a0bb6-aeda-4b88-8fc7-a2aa867ae364" system="true">
            <properties><fieldcaption>Form inserted</fieldcaption></properties>
          </field>
          <field column="UserFirstName" columntype="text" guid="dc5fd062-5601-4ba5-a4bd-75bc722f69c2">
            <properties>
              <fieldcaption>First name</fieldcaption>
            </properties>
          </field>
          <field column="Phone" columntype="text" guid="a4b3216b-0b12-4c36-9147-0ea02477b40b" />
        </form>
        """;

    private static readonly Guid firstNameGuid = Guid.Parse("dc5fd062-5601-4ba5-a4bd-75bc722f69c2");
    private static readonly Guid phoneGuid = Guid.Parse("a4b3216b-0b12-4c36-9147-0ea02477b40b");

    // ---- Fingerprint -----------------------------------------------------------------------------

    // The target writes the definition back with other indentation (seen in the spike): not a change.
    [Test]
    public void Fingerprint_IgnoresWhitespaceInTheDefinition()
    {
        string compact = string.Join(string.Empty, Definition.Split('\n').Select(line => line.Trim()));

        Assert.That(FormFingerprint.Compute("Contact us", compact, "{}"), Is.EqualTo(FormFingerprint.Compute("Contact us", Definition, "{}")));
    }

    [TestCase("Contact us (new)", Definition, "{}")]
    [TestCase("Contact us", Definition + " ", "{\"widgets\":[]}")]
    public void Fingerprint_ChangesWithTheNameOrLayout(string displayName, string definition, string layout) =>
        Assert.That(FormFingerprint.Compute(displayName, definition, layout), Is.Not.EqualTo(FormFingerprint.Compute("Contact us", Definition, "{}")));

    [Test]
    public void Fingerprint_ChangesWithAField() =>
        Assert.That(
            FormFingerprint.Compute("Contact us", Definition.Replace("First name", "Given name", StringComparison.Ordinal), "{}"),
            Is.Not.EqualTo(FormFingerprint.Compute("Contact us", Definition, "{}")));

    // The other settings Content Sync transfers, including the workspace it moves the form to.
    [Test]
    public void Fingerprint_ChangesWithTheTransferredSettings_AndAnEmptyOneCountsAsMissing()
    {
        string before = FormFingerprint.Compute("Contact us", Definition, "{}", "Submit", "True", "0", null, "DancingGoat.Ltd");

        Assert.That(FormFingerprint.Compute("Contact us", Definition, "{}", "Send", "True", "0", null, "DancingGoat.Ltd"), Is.Not.EqualTo(before));
        Assert.That(FormFingerprint.Compute("Contact us", Definition, "{}", "Submit", "True", "0", null, "DancingGoat.Commerce"), Is.Not.EqualTo(before));
        Assert.That(FormFingerprint.Compute("Contact us", Definition, "{}", "Submit", "True", "0", "", "DancingGoat.Ltd"), Is.EqualTo(before));
    }

    [Test]
    public void Fingerprint_OfAnUnreadableDefinition_UsesItAsWritten() =>
        Assert.That(FormFingerprint.NormalizeDefinition("  <form>  "), Is.EqualTo("<form>"));

    // The primary key and Xperience's system fields aren't the editor's fields.
    [Test]
    public void ReadFields_SkipsThePrimaryKeyAndSystemFields()
    {
        var fields = FormFingerprint.ReadFields(Definition);

        Assert.That(fields.Select(field => field.Name), Is.EqualTo(new[] { "UserFirstName", "Phone" }));
        Assert.That(fields[0].Caption, Is.EqualTo("First name"));
        Assert.That(fields[1].Caption, Is.Null);
    }

    [Test]
    public void RemovedFields_AreTheTargetsFieldsTheSourceHasnt()
    {
        var source = new[] { new FormInventoryField(firstNameGuid, "UserFirstName", "First name") };
        var target = FormFingerprint.ReadFields(Definition);

        Assert.That(FormFingerprint.RemovedFields(source, target).Select(field => field.Guid), Is.EqualTo(new[] { phoneGuid }));
    }

    // ---- Comparison ------------------------------------------------------------------------------

    private static FormInventoryItem Form(Guid guid, string fingerprint, params FormInventoryField[] fields) =>
        new(guid, 3, "ContactUs", "Contact Us", null, new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), fingerprint, fields);

    [Test]
    public void Compare_ByGuidAndFingerprint()
    {
        Guid same = Guid.NewGuid(), changed = Guid.NewGuid(), added = Guid.NewGuid(), onlyThere = Guid.NewGuid();
        var phone = new FormInventoryField(phoneGuid, "Phone", "Phone");

        var items = FormSyncStatusComparer.Compare(
            [Form(same, "A"), Form(changed, "B"), Form(added, "C")],
            [Form(same, "a"), Form(changed, "X", phone), Form(onlyThere, "D")]).ToDictionary(item => item.Guid);

        Assert.That(items[same].Status, Is.EqualTo(ContentSyncStatus.InSync), "fingerprints compare without case");
        Assert.That(items[changed].Status, Is.EqualTo(ContentSyncStatus.Changed));
        Assert.That(items[changed].RemovedFields, Is.EqualTo(new[] { phone }));
        Assert.That(items[added].Status, Is.EqualTo(ContentSyncStatus.New));
        Assert.That(items[onlyThere].Status, Is.EqualTo(ContentSyncStatus.OnlyOnTarget));
        Assert.That(items[onlyThere].Local, Is.Null);
    }

    // ---- The list --------------------------------------------------------------------------------

    private static FormSyncStatusItem Item(string name, ContentSyncStatus status)
    {
        var form = Form(Guid.NewGuid(), "A") with { DisplayName = name };
        return new FormSyncStatusItem(form.Guid, status, status == ContentSyncStatus.OnlyOnTarget ? null : form, status == ContentSyncStatus.New ? null : form);
    }

    private static ContentSyncFormsListing.Request Request(
        bool hideInSync = false, string? search = null, string? sortBy = null, params string[] statuses) =>
        new(statuses.ToHashSet(), hideInSync, search, sortBy, false, 25, 1);

    private static readonly FormSyncStatusItem[] listed =
    [
        Item("Subscription", ContentSyncStatus.InSync),
        Item("Contact Us", ContentSyncStatus.Changed),
        Item("Old survey", ContentSyncStatus.OnlyOnTarget),
        Item("Coffee samples", ContentSyncStatus.New),
    ];

    [Test]
    public void Apply_SortsByStatus_ByDefault() =>
        Assert.That(
            ContentSyncFormsListing.Apply(listed, Request()).Items.Select(item => item.DisplayName),
            Is.EqualTo(new[] { "Coffee samples", "Contact Us", "Old survey", "Subscription" }));

    [Test]
    public void Apply_HidesFormsInSync_AndFiltersByStatusAndName()
    {
        Assert.That(ContentSyncFormsListing.Apply(listed, Request(hideInSync: true)).TotalCount, Is.EqualTo(3));
        Assert.That(
            ContentSyncFormsListing.Apply(listed, Request(false, null, null, nameof(ContentSyncStatus.Changed), nameof(ContentSyncStatus.New))).Items.Select(item => item.DisplayName),
            Is.EqualTo(new[] { "Coffee samples", "Contact Us" }));
        Assert.That(ContentSyncFormsListing.Apply(listed, Request(search: "co")).TotalCount, Is.EqualTo(2));
    }

    [Test]
    public void Apply_SortsByName_WhenAsked() =>
        Assert.That(
            ContentSyncFormsListing.Apply(listed, Request(sortBy: "name")).Items.Select(item => item.DisplayName),
            Is.EqualTo(new[] { "Coffee samples", "Contact Us", "Old survey", "Subscription" }));

    // Kentico warns that a field removed here takes its submitted data with it on the target.
    [Test]
    public void StatusTooltip_OfAChangedForm_NamesTheFieldsASyncRemoves()
    {
        var item = Item("Contact Us", ContentSyncStatus.Changed) with
        {
            RemovedFields = [new FormInventoryField(phoneGuid, "Phone", null), new FormInventoryField(Guid.NewGuid(), "Company", "Company name")],
        };

        Assert.That(
            ContentSyncFormsListing.StatusTooltip(item, "Production"),
            Is.EqualTo("Production has a different version. Syncing removes these fields and the data submitted in them on Production: Phone, Company name."));
    }

    [TestCase(null, 3, "/forms/list/3")]
    [TestCase(1, 3, "/forms/1/list/3")]
    public void FormPath_IsTheFormsApplication_WithTheWorkspaceFrom31_11(int? workspaceId, int formId, string expected) =>
        Assert.That(ContentSyncFormsListing.FormPath(workspaceId, formId), Is.EqualTo(expected));

    // ---- Syncing ---------------------------------------------------------------------------------

    [Test]
    public void Evaluate_OnlyFormsHereThatNeedASync_WithThePermission()
    {
        Assert.That(FormSyncActionService.Evaluate(Item("A", ContentSyncStatus.Changed), true, true, false).CanSync, Is.True);
        Assert.That(FormSyncActionService.Evaluate(Item("A", ContentSyncStatus.New), true, true, false).CanSync, Is.True);
        Assert.That(FormSyncActionService.Evaluate(Item("A", ContentSyncStatus.InSync), true, true, false).Summary, Is.EqualTo(ContentSyncRules.InSyncSummary));
        Assert.That(FormSyncActionService.Evaluate(Item("A", ContentSyncStatus.OnlyOnTarget), false, true, false).Summary, Is.EqualTo(ContentSyncRules.OnlyOnTargetSummary));
        Assert.That(FormSyncActionService.Evaluate(Item("A", ContentSyncStatus.Changed), true, false, false).Summary, Is.EqualTo(ContentSyncRules.NoPermissionSummary));
        Assert.That(FormSyncActionService.Evaluate(Item("A", ContentSyncStatus.Changed), true, true, true).Summary, Is.EqualTo(ContentSyncRules.AlreadySyncingSummary));
    }

    [Test]
    public void DescribeStarted_ListsTheForms_AndTheFieldsTheyLose()
    {
        var item = Item("Contact Us", ContentSyncStatus.Changed) with { RemovedFields = [new FormInventoryField(phoneGuid, "Phone", "Phone")] };
        string text = FormSyncActionService.DescribeStarted(
            Guid.Empty, "editor", null, [new FormSyncPlannedRow(item.Guid, item, null, ContentSyncAvailability.Available)]);

        Assert.That(text, Does.Contain("by editor").And.Contain("Forms: 1.").And.Contain("- Contact Us (Changed,"));
        Assert.That(text, Does.Contain("Removes these fields and the data submitted in them on the target: Phone."));
    }

#pragma warning disable S1172, IDE0060 // Unused parameters: these stand-ins exist for their parameter names.
    private static Task<Guid> Create30(IReadOnlyCollection<int> contentItemCommonDataIds, string userName, int userId, DateTime? scheduledRestore, CancellationToken cancellationToken) =>
        Task.FromResult(Guid.Empty);

    private static Task<Guid> Create31(
        Func<IReadOnlyCollection<BaseInfo>> retrieveFunc, string userName, int userId, int languageId, string cultureCode, bool includeLinkedForms,
        DateTime? scheduledRestore, bool withSelectedDependencies, IReadOnlyCollection<int> synchronizationIdentifiers, CancellationToken cancellationToken) =>
        Task.FromResult(Guid.Empty);
#pragma warning restore S1172, IDE0060

    private static ParameterInfo[] Parameters(string method) =>
        typeof(FormsTabTests).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.GetParameters();

    private static ContentSyncEngineRequest FormsRequest() => new([], [3, 5], 1, "editor", 53, null) { Forms = true };

    // As Kentico's Forms application: the forms, identified by their IDs, without forms "linked" to them.
    [Test]
    public void CreateArguments_ForForms_On31_SendsTheFormIds()
    {
        object?[] arguments = ContentSyncEngine.CreateArguments(Parameters(nameof(Create31)), FormsRequest(), CancellationToken.None);

        Assert.That(arguments[5], Is.False, "includeLinkedForms");
        Assert.That(arguments[8], Is.EqualTo(new[] { 3, 5 }), "synchronizationIdentifiers");
    }

    // 30.8.0's Create takes content item data IDs: form IDs there would sync the wrong items.
    [Test]
    public void CreateArguments_ForForms_On30_FailsClearly() =>
        Assert.That(
            () => ContentSyncEngine.CreateArguments(Parameters(nameof(Create30)), FormsRequest(), CancellationToken.None),
            Throws.TypeOf<NotSupportedException>().With.Message.Contains("forms"));

    [TestCase("forms", true)]
    [TestCase("/forms/", true)]
    [TestCase("list", false)]
    public void IsStatusPage_IncludesTheFormsTab(string path, bool expected) =>
        Assert.That(ContentSyncApplicationExtender.IsStatusPage(path), Is.EqualTo(expected));
}
