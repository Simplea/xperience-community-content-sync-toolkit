using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace XperienceCommunity.ContentSyncToolkit.Inventory;

/// <summary>
/// What tells two copies of a form apart: a hash of what Content Sync transfers, and the form's fields.
/// The form definition is compared as parsed XML without whitespace-only text, because the target writes
/// it back with different indentation. Timestamps can't be used: restoring a form sets its last modified
/// time to the restore time. See docs/specs/forms-tab.md, How to tell whether a form is in sync.
/// </summary>
public static class FormFingerprint
{
    /// <summary>
    /// The hash, in hexadecimal, of a form's display name, definition, Form Builder layout, and the other
    /// settings Content Sync transfers (checked on <c>31.11.0</c> by changing each and syncing: the submit
    /// button's text, activity logging, access, the report fields, and from <c>31.11.0</c> the workspace,
    /// which a sync moves the form to). An empty setting counts as missing.
    /// </summary>
    public static string Compute(string? displayName, string? formDefinition, string? formBuilderLayout, params string?[] settings)
    {
        string text = string.Join(
            '\n',
            [displayName ?? string.Empty, NormalizeDefinition(formDefinition), formBuilderLayout?.Trim() ?? string.Empty, .. settings.Select(setting => setting?.Trim() ?? string.Empty)]);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// The definition without formatting: whitespace-only text dropped, everything else as written. An
    /// unreadable definition is compared as written.
    /// </summary>
    public static string NormalizeDefinition(string? formDefinition)
    {
        if (string.IsNullOrWhiteSpace(formDefinition))
        {
            return string.Empty;
        }

        try
        {
            // Loading without PreserveWhitespace drops whitespace-only text between elements.
            return XElement.Parse(formDefinition, LoadOptions.None).ToString(SaveOptions.DisableFormatting);
        }
        catch (System.Xml.XmlException)
        {
            return formDefinition.Trim();
        }
    }

    /// <summary>
    /// The form's own fields, in order: not its primary key, nor the system fields Xperience adds (when it
    /// was inserted and updated). An unreadable definition has none.
    /// </summary>
    public static IReadOnlyList<FormInventoryField> ReadFields(string? formDefinition)
    {
        if (string.IsNullOrWhiteSpace(formDefinition))
        {
            return [];
        }

        XElement form;
        try
        {
            form = XElement.Parse(formDefinition);
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }

        return [.. form.Descendants("field")
            .Where(field => !IsTrue(field.Attribute("isPK")) && !IsTrue(field.Attribute("system")))
            .Select(field => (Guid: Guid.TryParse(field.Attribute("guid")?.Value, out var guid) ? guid : (Guid?)null, Field: field))
            .Where(field => field.Guid is not null)
            .Select(field => new FormInventoryField(
                field.Guid!.Value,
                field.Field.Attribute("column")?.Value ?? string.Empty,
                NullIfEmpty(field.Field.Element("properties")?.Element("fieldcaption")?.Value)))];
    }

    /// <summary>
    /// The target's fields that the source's copy doesn't have, by GUID: syncing the form removes them, and
    /// the data submitted in them, on the target.
    /// </summary>
    public static IReadOnlyList<FormInventoryField> RemovedFields(IReadOnlyList<FormInventoryField> source, IReadOnlyList<FormInventoryField> target)
    {
        var kept = source.Select(field => field.Guid).ToHashSet();
        return [.. target.Where(field => !kept.Contains(field.Guid))];
    }

    private static bool IsTrue(XAttribute? attribute) =>
        string.Equals(attribute?.Value, "true", StringComparison.OrdinalIgnoreCase);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
