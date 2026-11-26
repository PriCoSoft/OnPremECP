using System;
using System.Collections.Generic;
using System.Linq;

public sealed class RecipientSort
{
    public string Key, Attribute;
    public bool Descending, Computed;
    public static RecipientSort Parse(string key, string direction)
    {
        key = String.IsNullOrEmpty(key) ? "name" : key;
        direction = String.IsNullOrEmpty(direction) ? "asc" : direction;
        if (direction != "asc" && direction != "desc") throw new UserError("Invalid sort direction.");
        string attribute = key == "name" ? "displayName" : key == "email" ? "mail" : key == "upn" ? "userPrincipalName" : null;
        bool computed = key == "type" || key == "gal";
        if (key.StartsWith("profile-", StringComparison.Ordinal))
        {
            var field = ProfileConfiguration.Enabled(System.Configuration.ConfigurationManager.AppSettings["VisibleProfileAttributes"]).FirstOrDefault(f => "profile-" + f.Attribute == key);
            if (field != null) attribute = field.Attribute;
        }
        if (attribute == null && !computed) throw new UserError("Invalid or disabled sort column.");
        return new RecipientSort { Key = key, Attribute = attribute ?? "displayName", Descending = direction == "desc", Computed = computed };
    }
    public string Value(Recipient r)
    {
        if (Key == "name") return r.Name ?? "";
        if (Key == "email") return r.Primary ?? "";
        if (Key == "upn") return r.Upn ?? "";
        if (Key == "type") return r.MailboxType == "Shared" ? "Shared mailbox" : "User mailbox";
        if (Key == "gal") return r.Hidden ? "No" : "Yes";
        string value; return r.Profile.TryGetValue(Attribute, out value) ? value ?? "" : "";
    }
    public IEnumerable<Recipient> Apply(IEnumerable<Recipient> rows)
    {
        IOrderedEnumerable<Recipient> sorted = Descending ? rows.OrderByDescending(Value, StringComparer.OrdinalIgnoreCase) : rows.OrderBy(Value, StringComparer.OrdinalIgnoreCase);
        return sorted.ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Id, StringComparer.Ordinal);
    }
    public string[] Groups()
    {
        string[] groups = Key == "type"
            ? new string[] { "(|(msExchRecipientTypeDetails=4)(msExchRecipientTypeDetails=34359738368))", "(|(msExchRecipientTypeDetails=1)(msExchRecipientTypeDetails=2147483648))" }
            : new string[] { "(msExchHideFromAddressLists=TRUE)", "(!(msExchHideFromAddressLists=TRUE))" };
        return Descending ? groups.Reverse().ToArray() : groups;
    }
}
