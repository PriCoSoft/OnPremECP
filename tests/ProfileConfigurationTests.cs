using System;
using System.Linq;

public static class ProfileConfigurationTests
{
    static void Check(bool value, string text) { if (!value) throw new Exception(text); Console.WriteLine("PASS: " + text); }
    public static void Run()
    {
        Check(ProfileConfiguration.Enabled("*").Length == 15, "Default profile allowlist contains the supported identity/organization/contact/address fields");
        Check(ProfileConfiguration.Enabled("").Length == 0, "Empty profile configuration hides every profile field");
        var fields = ProfileConfiguration.Enabled(" COMPANY, title,company ");
        Check(fields.Length == 2 && fields.Any(f => f.Attribute == "company") && fields.Any(f => f.Attribute == "title"), "Profile visibility is case-insensitive and deduplicated");
        bool rejected = false; try { ProfileConfiguration.Enabled("userAccountControl"); } catch (UserError) { rejected = true; }
        Check(rejected, "Unknown or security-sensitive profile attributes cannot be enabled by this allowlist");
        Check(ProfileConfiguration.Fields.Select(f => f.Attribute).Distinct(StringComparer.OrdinalIgnoreCase).Count() == ProfileConfiguration.Fields.Length, "Profile definitions have unique attribute names");
    }
}
