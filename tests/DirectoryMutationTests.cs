using System;
using System.Collections.Generic;
using System.DirectoryServices.Protocols;
public static class DirectoryMutationTests
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS: " + message); }
    public static void Run()
    {
        string web = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ecp-audit-root");
        string expected = System.IO.Path.Combine(web, "App_Data", "Logs") + System.IO.Path.DirectorySeparatorChar;
        Check(EcpApi.ResolveAuditPath("~/App_Data/Logs", web) == expected && EcpApi.ResolveAuditPath("", web) == expected, "Audit default and app-relative paths resolve to protected App_Data/Logs");
        bool rejected = false;
        try { EcpApi.ResolveAuditPath("~/App_Data/../public-logs", web); } catch (UserError) { rejected = true; }
        Check(rejected, "Audit traversal into publicly served website directories is rejected");
        string external = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ecp-external-audit");
        Check(EcpApi.ResolveAuditPath(external, web) == external + System.IO.Path.DirectorySeparatorChar, "Explicit external audit paths remain supported");
        Recipient next = new Recipient { Hidden = true, Authenticated = false };
        next.Proxies.Add("SMTP:person@example.com"); next.Proxies.Add("smtp:alias@example.com");
        var changes = new List<Change> { new Change { Attribute="proxyAddresses", After="unused" }, new Change { Attribute="company", After="" }, new Change { Attribute="msExchHideFromAddressLists", After="True" }, new Change { Attribute="msExchRequireAuthToSendTo", After="False" }, new Change { Attribute="msExchRecipientTypeDetails", After="34359738368" } };
        ModifyRequest request = DirectoryMutation.Build("CN=Test,OU=People,DC=example,DC=com", next, changes);
        Check(request.DistinguishedName.StartsWith("CN=Test,") && request.Modifications.Count == 5, "One LDAP modify targets the resolved recipient DN and contains all changes");
        Check(request.Modifications[0].Count == 2 && (string)request.Modifications[0][0] == "SMTP:person@example.com", "Proxy replacement preserves all addresses and primary casing");
        Check(request.Modifications[1].Operation == DirectoryAttributeOperation.Replace && request.Modifications[1].Count == 0, "Empty LDAP replace clears optional attributes without delete-missing errors");
        Check((string)request.Modifications[2][0] == "TRUE" && (string)request.Modifications[3][0] == "FALSE", "LDAP booleans use the directory's uppercase string representation");
        Check((string)request.Modifications[4][0] == "34359738368", "64-bit Exchange flags are sent as invariant LDAP integer strings");
    }
}
