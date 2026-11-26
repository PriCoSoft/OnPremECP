using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public class ProfileField
{
    public string Attribute, Label, Group, Input;
    public int MaxLength;
    public ProfileField(string attribute, string label, string group, int length, string input)
    { Attribute = attribute; Label = label; Group = group; MaxLength = length; Input = input; }
}
public static class ProfileConfiguration
{
    public static readonly ProfileField[] Fields = {
        new ProfileField("displayName", "Display name", "Identity", 256, "text"),
        new ProfileField("givenName", "First name", "Identity", 64, "text"),
        new ProfileField("sn", "Last name", "Identity", 64, "text"),
        new ProfileField("company", "Company", "Organization", 64, "text"),
        new ProfileField("title", "Job title / position", "Organization", 64, "text"),
        new ProfileField("department", "Department", "Organization", 64, "text"),
        new ProfileField("physicalDeliveryOfficeName", "Office", "Organization", 128, "text"),
        new ProfileField("telephoneNumber", "Business phone", "Contact", 64, "tel"),
        new ProfileField("mobile", "Mobile phone", "Contact", 64, "tel"),
        new ProfileField("facsimileTelephoneNumber", "Fax", "Contact", 64, "tel"),
        new ProfileField("wWWHomePage", "Web page", "Contact", 2048, "text"),
        new ProfileField("streetAddress", "Street address", "Address", 1024, "textarea"),
        new ProfileField("l", "City", "Address", 128, "text"),
        new ProfileField("st", "State / province", "Address", 128, "text"),
        new ProfileField("postalCode", "Postal code", "Address", 40, "text")
    };
    public static ProfileField[] Enabled(string configured)
    {
        if (configured == null || configured.Trim() == "*") return Fields;
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in configured.Split(','))
        {
            string name = raw.Trim(); if (name.Length == 0) continue;
            if (!Fields.Any(f => f.Attribute.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new UserError("Unknown attribute in VisibleProfileAttributes: " + name);
            names.Add(name);
        }
        return Fields.Where(f => names.Contains(f.Attribute)).ToArray();
    }
}
public partial class EcpApi
{
    static ProfileField[] ProfileFields() { return ProfileConfiguration.Enabled(System.Configuration.ConfigurationManager.AppSettings["VisibleProfileAttributes"]); }
    static string ProfileText(ProfileField field, string value)
    {
        value = value ?? "";
        return field.Input == "textarea" ? value.Replace("\r\n", "\n").Replace("\r", "\n") : value;
    }
    static Dictionary<string, string> ReadProfile(Func<string, string> read)
    {
        Dictionary<string, string> values = new Dictionary<string, string>();
        foreach (ProfileField field in ProfileFields()) values[field.Attribute] = ProfileText(field, read(field.Attribute));
        return values;
    }
    static string ProfileValue(Recipient recipient, string name)
    {
        string value;
        return recipient.Profile != null && recipient.Profile.TryGetValue(name, out value) ? value ?? "" : "";
    }
    void ValidateProfile(EditRequest request, Recipient old, Recipient next)
    {
        if (request.Profile == null) return; // Older clients preserve profile values.
        ProfileField[] enabled = ProfileFields();
        if (request.Profile.Count > enabled.Length) throw new UserError("The profile contains disabled or unknown attributes. Refresh the editor.");
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string> item in request.Profile)
        {
            ProfileField field = enabled.FirstOrDefault(f => f.Attribute.Equals(item.Key, StringComparison.OrdinalIgnoreCase));
            if (field == null || !seen.Add(field.Attribute)) throw new UserError("Profile attribute is disabled, unknown or duplicated: " + item.Key);
            string value = ProfileText(field, item.Value);
            // Do not normalize or revalidate unchanged legacy values during an
            // unrelated edit (for example a pre-existing web URL without a scheme).
            if (value == ProfileValue(old, field.Attribute)) continue;
            value = value.Trim();
            if (value.Length > field.MaxLength || value.Any(c => Char.IsControl(c) && !(field.Input == "textarea" && c == '\n')))
                throw new UserError(field.Label + " contains invalid characters or is too long.");
            if (field.Attribute == "wWWHomePage" && value.Length != 0 && value != ProfileValue(old, field.Attribute))
            {
                Uri uri;
                if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https") || uri.UserInfo.Length != 0)
                    throw new UserError("Web page must be an HTTP or HTTPS URL without embedded credentials.");
            }
            next.Profile[field.Attribute] = value;
            if (field.Attribute == "displayName") next.Name = value.Length == 0 ? old.Account : value;
        }
    }
    static void SampleProfiles(IEnumerable<Recipient> users)
    {
        foreach (Recipient r in users)
        {
            r.Profile = ReadProfile(name => {
                if (name == "displayName") return r.Name;
                if (name == "givenName") return (r.Name ?? "").Split(' ')[0];
                if (name == "sn") return String.Join(" ", (r.Name ?? "").Split(' ').Skip(1).ToArray());
                if (name == "company") return "Contoso";
                if (name == "department") return "Operations";
                if (name == "title") return r.MailboxType == "Shared" ? "" : "Specialist";
                if (name == "physicalDeliveryOfficeName" || name == "l") return "Berlin";
                return "";
            });
        }
    }
}
