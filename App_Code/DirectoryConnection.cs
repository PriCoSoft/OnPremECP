using System;
using System.Configuration;
using System.DirectoryServices.ActiveDirectory;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

public sealed class DirectoryTransportSettings
{
    public string Transport;
    public int Port, TimeoutSeconds;
    public bool VerifyCertificate;
    public static DirectoryTransportSettings Parse(string transport, string port, string verification, string timeout)
    {
        transport = String.IsNullOrWhiteSpace(transport) ? "LDAPS" : transport.Trim().ToUpperInvariant();
        if (transport != "LDAP" && transport != "LDAPS") throw new UserError("LdapTransport must be LDAP or LDAPS.");
        int number, seconds; bool verify;
        if (String.IsNullOrWhiteSpace(port)) number = transport == "LDAPS" ? 636 : 389;
        else if (!Int32.TryParse(port, out number) || number < 1 || number > 65535) throw new UserError("LdapPort must be empty or between 1 and 65535.");
        if (String.IsNullOrWhiteSpace(verification)) verify = true;
        else if (!Boolean.TryParse(verification, out verify)) throw new UserError("LdapVerifyCertificate must be true or false.");
        if (String.IsNullOrWhiteSpace(timeout)) seconds = 30;
        else if (!Int32.TryParse(timeout, out seconds) || seconds < 5 || seconds > 120) throw new UserError("LdapTimeoutSeconds must be between 5 and 120.");
        return new DirectoryTransportSettings { Transport = transport, Port = number, VerifyCertificate = verify, TimeoutSeconds = seconds };
    }
    public static DirectoryTransportSettings Load()
    {
        return Parse(ConfigurationManager.AppSettings["LdapTransport"], ConfigurationManager.AppSettings["LdapPort"], ConfigurationManager.AppSettings["LdapVerifyCertificate"], ConfigurationManager.AppSettings["LdapTimeoutSeconds"]);
    }
}
public class DirectoryConnectionInfo
{
    public string Transport = "", Port = "", ProcessIdentity = "", WebIdentity = "";
    public string Domain = "", DomainSource = "", Server = "", Scope = "", NamingContext = "", Message = "";
    public bool Connected, CertificateVerification;
}
public static class DirectoryConnection
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ControllerInfo
    {
        public IntPtr ControllerName, ControllerAddress;
        public UInt32 AddressType;
        public Guid DomainGuid;
        public IntPtr DomainName, ForestName;
        public UInt32 Flags;
        public IntPtr ControllerSite, ClientSite;
    }
    [DllImport("Netapi32.dll", CharSet = CharSet.Unicode)]
    static extern int DsGetDcName(string computer, string domain, IntPtr domainGuid, string site, UInt32 flags, out IntPtr info);
    [DllImport("Netapi32.dll")]
    static extern int NetApiBufferFree(IntPtr buffer);
    public static string ResolveDomain(string configured, Func<string> getComputerDomain)
    {
        string domain = (configured ?? "").Trim();
        if (domain.Length == 0) domain = (getComputerDomain() ?? "").Trim();
        if (domain.Length == 0 || domain.Length > 253 || !Regex.IsMatch(domain, @"^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?$") || !domain.Contains(".") || domain.Contains(".."))
            throw new UserError("Configure Domain as an AD DNS domain, for example local.example.com.");
        return domain.ToLowerInvariant();
    }
    static string ComputerDomain()
    {
        try { using (Domain domain = Domain.GetComputerDomain()) return domain.Name; }
        catch (ActiveDirectoryObjectNotFoundException) { throw new UserError("This computer has no discoverable AD domain. Entra join is not an AD domain join. Set Domain in web.config explicitly."); }
        catch (ActiveDirectoryOperationException) { throw new UserError("The computer's AD domain could not be determined. Check domain connectivity or configure Domain explicitly."); }
    }
    public static string DiscoverController(string domain)
    {
        IntPtr buffer;
        int result = DsGetDcName(null, domain, IntPtr.Zero, null, 0x10 | 0x1000 | 0x40000000, out buffer);
        if (result != 0) throw new UserError("No writable domain controller could be discovered for " + domain + " (Windows error " + result + "). Check DNS/VPN or configure LdapServer explicitly.");
        try { ControllerInfo info = (ControllerInfo)Marshal.PtrToStructure(buffer, typeof(ControllerInfo)); return Marshal.PtrToStringUni(info.ControllerName).TrimStart('\\'); }
        finally { NetApiBufferFree(buffer); }
    }
    public static LdapConnection Open(string server, DirectoryTransportSettings settings)
    {
        if (String.IsNullOrWhiteSpace(server) || !Regex.IsMatch(server, @"^[a-zA-Z0-9.-]+$") || server.Contains("..")) throw new UserError("LdapServer must be a DNS hostname without a URL, port or LDAP path.");
        LdapConnection ldap = new LdapConnection(new LdapDirectoryIdentifier(server, settings.Port));
        try
        {
            ldap.AuthType = AuthType.Negotiate;
            ldap.SessionOptions.ProtocolVersion = 3;
            ldap.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            ldap.SessionOptions.SecureSocketLayer = settings.Transport == "LDAPS";
            if (settings.Transport == "LDAP") { ldap.SessionOptions.Signing = true; ldap.SessionOptions.Sealing = true; }
            else if (!settings.VerifyCertificate) ldap.SessionOptions.VerifyServerCertificate = delegate { return true; };
            ldap.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
            ldap.Bind(); return ldap;
        }
        catch { ldap.Dispose(); throw; }
    }
    public static string Value(SearchResultEntry entry, string name)
    {
        DirectoryAttribute attribute = entry.Attributes[name];
        return attribute == null || attribute.Count == 0 ? "" : Convert.ToString(attribute[0], CultureInfo.InvariantCulture);
    }
    public static DirectoryConnectionInfo Test(string configuredDomain, string configuredServer, string configuredScope, string pinnedServer)
    {
        DirectoryConnectionInfo info = new DirectoryConnectionInfo();
        info.DomainSource = String.IsNullOrWhiteSpace(configuredDomain) ? "Computer AD domain" : "web.config";
        try
        {
            DirectoryTransportSettings settings = DirectoryTransportSettings.Load();
            info.Transport = settings.Transport; info.Port = settings.Port.ToString(CultureInfo.InvariantCulture); info.CertificateVerification = settings.Transport == "LDAPS" && settings.VerifyCertificate;
            info.Domain = ResolveDomain(configuredDomain, ComputerDomain);
            string server = (configuredServer ?? "").Trim();
            if (server.Length == 0) server = String.IsNullOrEmpty(pinnedServer) ? DiscoverController(info.Domain) : pinnedServer;
            info.Server = server;
            using (LdapConnection ldap = Open(server, settings))
            {
                SearchResponse root = (SearchResponse)ldap.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base, new string[] { "defaultNamingContext" }));
                info.NamingContext = root.Entries.Count == 1 ? Value(root.Entries[0], "defaultNamingContext") : "";
                string expected = "DC=" + info.Domain.Replace(".", ",DC=");
                if (!String.Equals(expected, info.NamingContext, StringComparison.OrdinalIgnoreCase)) throw new UserError("The selected controller does not serve the configured AD domain.");
                info.Scope = (configuredScope ?? "").Trim();
                if (info.Scope.Length == 0) info.Scope = info.NamingContext;
                if (!info.Scope.Equals(info.NamingContext, StringComparison.OrdinalIgnoreCase) && !info.Scope.EndsWith("," + info.NamingContext, StringComparison.OrdinalIgnoreCase)) throw new UserError("SearchBase must be within the selected AD domain.");
                SearchResponse scope = (SearchResponse)ldap.SendRequest(new SearchRequest(info.Scope, "(objectClass=*)", SearchScope.Base, new string[] { "objectGUID" }));
                if (scope.Entries.Count != 1 || scope.Entries[0].Attributes["objectGUID"] == null) throw new UserError("Directory scope was not found.");
            }
            info.Connected = true;
            info.Message = "Authenticated " + settings.Transport + " connection on port " + settings.Port + " successful. " + (settings.Transport == "LDAP" ? "Windows signing and sealing are required. " : settings.VerifyCertificate ? "Certificate validation is enabled. " : "Certificate validation is explicitly disabled by configuration. ") + "No directory attributes were changed.";
        }
        catch (UserError ex) { info.Message = ex.Message; }
        catch (LdapException) { info.Message = "Directory bind failed. Check transport/port, DC certificate trust/name/expiry for LDAPS, DNS, AD machine/service credentials and directory permissions."; }
        catch (DirectoryOperationException) { info.Message = "Directory scope read failed. Check SearchBase, domain, directory permissions and controller availability."; }
        catch (Exception) { info.Message = "Directory discovery failed. Check Domain, DNS and the process's AD network credentials."; }
        return info;
    }
}
