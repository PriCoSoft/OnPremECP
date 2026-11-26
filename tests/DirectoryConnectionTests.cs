using System;
using System.DirectoryServices;

public class DirectoryConnectionTests
{
    static int assertions;
    static void Check(bool result, string message)
    { if (!result) throw new Exception(message); assertions++; Console.WriteLine("PASS: " + message); }
    public static void Run()
    {
        bool invoked = false;
        string domain = DirectoryConnection.ResolveDomain(" Local.Example.COM ", delegate { invoked = true; return "wrong.example"; });
        Check(domain == "local.example.com" && !invoked, "Explicit domain overrides the computer domain");
        domain = DirectoryConnection.ResolveDomain(" ", delegate { invoked = true; return "computer.example.com"; });
        Check(domain == "computer.example.com" && invoked, "Blank domain uses the computer AD domain");
        bool rejected = false;
        try { DirectoryConnection.ResolveDomain("", delegate { return ""; }); } catch (UserError) { rejected = true; }
        Check(rejected, "Missing computer AD domain is rejected rather than using a workgroup or Entra tenant");
        rejected = false;
        try { DirectoryConnection.ResolveDomain("LDAP://dc.example.com/path", delegate { return "valid.example"; }); } catch (UserError) { rejected = true; }
        Check(rejected, "Domain cannot contain an LDAP URL or path");
        DirectoryTransportSettings settings = DirectoryTransportSettings.Parse(null, null, null, null);
        Check(settings.Transport == "LDAPS" && settings.Port == 636 && settings.VerifyCertificate, "Default transport is LDAPS 636 with certificate validation");
        settings = DirectoryTransportSettings.Parse("LDAP", "", "true", "20");
        Check(settings.Transport == "LDAP" && settings.Port == 389 && settings.TimeoutSeconds == 20, "LDAP selects port 389 and configured timeout");
        settings = DirectoryTransportSettings.Parse("LDAPS", "1636", "false", "45");
        Check(settings.Port == 1636 && !settings.VerifyCertificate, "Explicit port and certificate verification override are parsed");
        foreach (string[] invalid in new string[][] { new string[] { "HTTP", "", "true", "30" }, new string[] { "LDAPS", "0", "true", "30" }, new string[] { "LDAPS", "636", "maybe", "30" }, new string[] { "LDAPS", "636", "true", "999" } })
        {
            rejected = false; try { DirectoryTransportSettings.Parse(invalid[0], invalid[1], invalid[2], invalid[3]); } catch (UserError) { rejected = true; }
            Check(rejected, "Invalid directory transport setting is rejected");
        }
        Console.WriteLine(assertions + " connection tests passed. No network connection was opened.");
    }
}
