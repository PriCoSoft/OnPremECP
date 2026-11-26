using System;
using System.Collections.Generic;
using System.Configuration;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Script.Serialization;
using System.Web.SessionState;

public class Recipient
{
    public string Id, Name, Upn, Account, Dn, Version, Alias, Primary, Target;
    public string RemoteType, TypeDetails, DisplayType;
    public bool Hidden, Authenticated, LocalMailbox, CriticalSystem;
    public List<string> Proxies = new List<string>();
    public string[] Custom = new string[15];
    public Dictionary<string, string> Profile = new Dictionary<string, string>();
    public bool Remote { get { long n; return Int64.TryParse(TypeDetails, out n) && (n & 62277025792L) != 0 || !String.IsNullOrEmpty(RemoteType) && RemoteType != "0"; } }
    public string MailboxType { get { return TypeDetails == "34359738368" || TypeDetails == "4" ? "Shared" : TypeDetails == "2147483648" || TypeDetails == "1" ? "Regular" : "Other"; } }
    public bool SystemObject { get { return CriticalSystem || RecipientRules.IsSystemAccount(Account); } }
    public bool IsMailbox { get { return !SystemObject && MailboxType != "Other"; } }
    public bool CanConvert { get { long flags; return !SystemObject && !LocalMailbox && (TypeDetails == "2147483648" || TypeDetails == "34359738368") && Int64.TryParse(RemoteType, out flags) && (flags & 5) != 0 && (flags & ~(1L | 2L | 4L | 16L | 96L)) == 0 && ((flags & 96) == 0 || (flags & 96) == 96); } }
    public bool CanEnable { get { return !SystemObject && !LocalMailbox && !Remote && (String.IsNullOrEmpty(TypeDetails) || TypeDetails == "0") && (String.IsNullOrEmpty(DisplayType) || DisplayType == "0") && String.IsNullOrEmpty(Target); } }
}
public class Change { public string Attribute; public string Before; public string After; }
public class EditRequest
{
    public string Id, Version, Alias, Primary, Target, MailboxType, Upn;
    public bool Hidden, Authenticated, Provision;
    public List<string> Proxies;
    public string[] Custom;
    public Dictionary<string, string> Profile;
}
public class UserError : Exception { public UserError(string message) : base(message) {} }

public partial class EcpApi : IHttpHandler, IRequiresSessionState
{
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    HttpContext ctx;
    DirectoryConnectionInfo connection;
    static readonly object AuditLock = new object();
    static string Setting(string name) { return ConfigurationManager.AppSettings[name] ?? ""; }
    bool Demo { get { return String.Equals(Setting("Mode"), "Demo", StringComparison.OrdinalIgnoreCase); } }
    bool LocalHttpReadOnly { get { return !ctx.Request.IsSecureConnection && ctx.Request.IsLocal && Setting("AllowLocalHttpReadOnly") == "true"; } }
    public bool IsReusable { get { return false; } }
    public void ProcessRequest(HttpContext context)
    {
        ctx = context;
        ctx.Response.ContentType = "application/json";
        ctx.Response.Cache.SetCacheability(HttpCacheability.NoCache);
        ctx.Response.Cache.SetNoStore();
        ctx.Response.TrySkipIisCustomErrors = true;
        try
        {
            string action = ctx.Request.QueryString["action"] ?? "list";
            if (ctx.Request.HttpMethod == "GET" && action == "auth-config") { Write(PublicAuthenticationConfiguration()); return; }
            Authorize();
            if (ctx.Session["csrf"] == null) ctx.Session["csrf"] = Guid.NewGuid().ToString("N");
            if (ctx.Request.HttpMethod == "GET" && action == "connection")
            {
                Write(Connection());
                return;
            }
            if (ctx.Request.HttpMethod == "GET" && action == "list")
            {
                RecipientPage page = QueryPage(false);
                Write(new { Recipients = page.Recipients, Page = page.Page, PageSize = page.PageSize, Total = page.Total, TotalPages = page.TotalPages, Stats = page.Stats, Sort = page.Sort, Direction = page.Direction, ProfileFields = ProfileFields(), Token = ctx.Session["csrf"], Mode = Demo ? "Demo" : "Active Directory", Identity = Demo ? "Demo administrator" : DisplayIdentity, Writable = Demo || ctx.Request.IsSecureConnection && Setting("EnableWrites") == "true", LocalReadOnly = !Demo && LocalHttpReadOnly, Transport = Demo ? "Sample directory" : Connection().Transport, Port = Demo ? "" : Connection().Port, CertificateVerification = !Demo && Connection().CertificateVerification, Domain = Demo ? Setting("Domain") : Connection().Domain, RoutingDomain = Demo ? "contoso.mail.onmicrosoft.com" : Setting("RoutingDomain"), Scope = Demo ? "Sample directory" : Connection().Scope, Server = Demo ? "Not connected to Active Directory" : Connection().Server });
                return;
            }
            if (ctx.Request.HttpMethod == "GET" && action == "candidates") { Write(QueryPage(true)); return; }
            if (ctx.Request.HttpMethod == "GET" && (action == "get" || action == "candidate"))
            {
                Recipient recipient = Find(ctx.Request.QueryString["id"]);
                if (recipient.SystemObject || (action == "get" ? !recipient.IsMailbox : !recipient.CanEnable)) throw new UserError("This object is not eligible for this recipient operation.");
                Write(new { Recipient = recipient }); return;
            }
            if (ctx.Request.HttpMethod != "POST" || (action != "preview" && action != "save")) { ctx.Response.StatusCode = 405; throw new UserError("Method not allowed."); }
            string token = ctx.Request.Headers["X-CSRF-Token"];
            if (String.IsNullOrEmpty(token) || token != (string)ctx.Session["csrf"]) { ctx.Response.StatusCode = 403; throw new UserError("Session expired. Refresh the page and try again."); }
            if (!Demo && LocalHttpReadOnly) { ctx.Response.StatusCode = 403; throw new UserError("Local HTTP preview is read-only. Changes require HTTPS."); }
            if (!Demo && Setting("EnableWrites") != "true") throw new UserError("Directory writes are disabled by the administrator.");
            if (!(ctx.Request.ContentType ?? "").StartsWith("application/json", StringComparison.OrdinalIgnoreCase)) throw new UserError("JSON is required.");
            if (ctx.Request.ContentLength > 65536) throw new UserError("Request is too large.");
            EditRequest request;
            using (StreamReader reader = new StreamReader(ctx.Request.InputStream)) request = json.Deserialize<EditRequest>(reader.ReadToEnd());
            if (request == null) throw new UserError("Invalid request.");
            Recipient old = Find(request.Id);
            if (old.Version != request.Version) { ctx.Response.StatusCode = 409; throw new UserError("This recipient has changed. Refresh and reopen it before saving."); }
            Recipient next = Validate(request, old);
            List<Change> changes = Changes(old, next);
            string cloudCommand = CloudCommand(old, next);
            if (action == "preview") { Write(new { Changes = changes, CloudCommand = cloudCommand }); return; }
            if (changes.Count == 0) { Write(new { Recipient = old, Changes = changes }); return; }
            if (Demo)
            {
                next.Version = Guid.NewGuid().ToString("N");
                List<Recipient> users = List(); users[users.FindIndex(r => r.Id == old.Id)] = next;
            }
            else SaveDirectory(old, next, changes);
            ctx.Session.Remove("recipient-counts"); ctx.Session.Remove("recipient-cursors");
            Write(new { Recipient = next, Changes = changes, CloudCommand = cloudCommand });
        }
        catch (EntraAuthException ex) { ctx.Response.StatusCode = ex.Status; if (ex.Status == 401) ctx.Response.AddHeader("WWW-Authenticate", "Bearer"); Write(new { Error = ex.Message }); }
        catch (UserError ex) { if (ctx.Response.StatusCode == 200) ctx.Response.StatusCode = 400; Write(new { Error = ex.Message }); }
        catch (Exception ex)
        {
            string reference = Guid.NewGuid().ToString("N");
            System.Diagnostics.Trace.TraceError("ECP Lite {0}: {1}", reference, ex.GetType().FullName);
            ctx.Response.StatusCode = 500;
            Write(new { Error = "The operation could not be completed. Refresh to verify the current directory state. Check authentication, delegated permissions, schema and server configuration. Reference: " + reference });
        }
    }
    void Write(object value) { ctx.Response.Write(json.Serialize(value)); }
    void Authorize()
    {
        if (AuthenticationMode == "Entra") { AuthorizeEntra(); return; }
        if (AuthenticationMode != "Windows") throw new EntraAuthException(503, "AuthenticationMode must be Windows or Entra.");
        if (Demo)
        {
            if (!ctx.Request.IsLocal) { ctx.Response.StatusCode = 403; throw new UserError("Demo mode is restricted to local requests."); }
            return;
        }
        if (Setting("Mode") != "ActiveDirectory") throw new UserError("Invalid application mode.");
        if (!ctx.Request.IsSecureConnection && !LocalHttpReadOnly) { ctx.Response.StatusCode = 403; throw new UserError("Active Directory mode requires HTTPS. A local read-only HTTP preview can be explicitly enabled by the administrator."); }
        WindowsIdentity identity = ctx.User.Identity as WindowsIdentity;
        bool permitted = false;
        if (identity != null && identity.IsAuthenticated)
        {
            permitted = !String.IsNullOrWhiteSpace(Setting("AllowedUser")) && String.Equals(identity.Name, Setting("AllowedUser").Trim(), StringComparison.OrdinalIgnoreCase);
            if (!permitted && !String.IsNullOrWhiteSpace(Setting("AllowedGroup")))
            {
                try { permitted = new WindowsPrincipal(identity).IsInRole(Setting("AllowedGroup")); }
                catch (SystemException) { permitted = false; }
            }
        }
        if (!permitted)
        { ctx.Response.StatusCode = 403; throw new UserError("Access requires Windows Authentication and membership in AllowedGroup or an exact AllowedUser match."); }
    }
    static string[] Attributes()
    {
        List<string> names = new List<string>(new string[] { "objectGUID", "displayName", "userPrincipalName", "sAMAccountName", "distinguishedName", "uSNChanged", "mailNickname", "mail", "targetAddress", "proxyAddresses", "msExchHideFromAddressLists", "msExchRequireAuthToSendTo", "msExchRemoteRecipientType", "msExchRecipientTypeDetails", "msExchRecipientDisplayType", "homeMDB", "homeMTA", "msExchHomeServerName", "isCriticalSystemObject" });
        for (int i = 1; i <= 15; i++) names.Add("extensionAttribute" + i);
        names.AddRange(ProfileFields().Select(f => f.Attribute));
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    string SearchBase { get { return String.IsNullOrWhiteSpace(Setting("SearchBase")) ? Setting("BaseDn") : Setting("SearchBase"); } }
    DirectoryConnectionInfo Connection()
    {
        if (connection != null) return connection;
        string key = "dc:" + Setting("Domain") + ":" + Setting("LdapServer");
        connection = DirectoryConnection.Test(Setting("Domain"), Setting("LdapServer"), SearchBase, ctx.Session[key] as string);
        if (Demo || ctx.Request.IsLocal)
        {
            using (WindowsIdentity process = WindowsIdentity.GetCurrent()) connection.ProcessIdentity = process.Name;
            connection.WebIdentity = ctx.User.Identity.IsAuthenticated ? ctx.User.Identity.Name : "Anonymous";
        }
        if (connection.Connected) ctx.Session[key] = connection.Server;
        return connection;
    }
    List<Recipient> List()
    {
        if (Demo)
        {
            if (ctx.Session["users"] == null) ctx.Session["users"] = Samples();
            return (List<Recipient>)ctx.Session["users"];
        }
        throw new InvalidOperationException("Live directory lists must use paged queries.");
    }
    Recipient Find(string id)
    {
        Guid guid; if (!Guid.TryParse(id, out guid)) throw new UserError("Invalid recipient identifier.");
        if (Demo) { Recipient user = List().Find(r => r.Id == id); if (user == null) throw new UserError("Recipient not found."); return user; }
        string bytes = String.Concat(guid.ToByteArray().Select(b => "\\" + b.ToString("x2")));
        using (LdapConnection ldap = PagedConnection())
        {
            SearchResponse response = (SearchResponse)ldap.SendRequest(new SearchRequest(Connection().Scope, "(&(objectCategory=person)(objectClass=user)(objectGUID=" + bytes + "))", SearchScope.Subtree, Attributes()));
            if (response.Entries.Count != 1) throw new UserError("Recipient not found in the configured scope.");
            return ReadProtocol(response.Entries[0]);
        }
    }
    string Text(string value, int limit, string label)
    {
        value = (value ?? "").Trim();
        if (value.Length > limit || value.Any(Char.IsControl)) throw new UserError(label + " contains invalid characters or is too long.");
        return value;
    }
    string Email(string value, string label)
    {
        value = Text(value, 254, label);
        try { MailAddress mail = new MailAddress(value); if (mail.Address != value || !Regex.IsMatch(value, @"^[^\s<>@]+@[^\s<>@]+\.[^\s<>@]+$")) throw new FormatException(); }
        catch { throw new UserError(label + " must be a valid email address."); }
        return value;
    }
    Recipient Validate(EditRequest request, Recipient old)
    {
        if (old.SystemObject || (!old.IsMailbox && !request.Provision)) throw new UserError("Only user/shared mailboxes or eligible AD users being added can be changed.");
        Recipient next = json.Deserialize<Recipient>(json.Serialize(old));
        ValidateProfile(request, old, next);
        if (request.Upn == null) throw new UserError("The user principal name field is required; use an empty value only to explicitly clear it.");
        next.Upn = Text(request.Upn, 254, "User principal name");
        if (next.Upn.Length != 0) next.Upn = Email(next.Upn, "User principal name");
        next.Alias = Text(request.Alias, 64, "Alias");
        if (!Regex.IsMatch(next.Alias, @"^[a-zA-Z0-9.!#$%&'*+\-/=?^_`{|}~]+$")) throw new UserError("Enter an alias using ASCII letters, numbers or Exchange alias punctuation, without spaces.");
        next.Primary = Email(request.Primary, "Primary SMTP address");
        string target = Text(request.Target, 259, "Remote routing address");
        if (target.StartsWith("SMTP:", StringComparison.OrdinalIgnoreCase)) target = target.Substring(5);
        next.Target = target.Length == 0 ? "" : "SMTP:" + Email(target, "Remote routing address");
        if ((old.Remote || request.Provision) && next.Target.Length == 0) throw new UserError("Remote mailboxes require a routing address.");
        next.Hidden = request.Hidden; next.Authenticated = request.Authenticated;
        if (request.Custom == null || request.Custom.Length != 15) throw new UserError("All 15 custom attributes are required.");
        for (int i = 0; i < 15; i++) next.Custom[i] = Text(request.Custom[i], 1024, "Custom attribute " + (i + 1));
        next.Proxies = new List<string>(); next.Proxies.Add("SMTP:" + next.Primary);
        HashSet<string> seen = new HashSet<string>(next.Proxies, StringComparer.OrdinalIgnoreCase);
        if (request.Proxies == null || request.Proxies.Count > 200) throw new UserError("Provide no more than 200 additional addresses.");
        foreach (string raw in request.Proxies)
        {
            string address = Text(raw, 2048, "Proxy address");
            if (!Regex.IsMatch(address, @"^[A-Za-z][A-Za-z0-9]*:.+$")) throw new UserError("Proxy addresses require a type prefix, for example smtp:alias@example.com.");
            string prefix = address.Substring(0, address.IndexOf(':'));
            if (prefix.Equals("smtp", StringComparison.OrdinalIgnoreCase)) address = "smtp:" + Email(address.Substring(5), "SMTP alias");
            else if (!old.Proxies.Contains(address)) throw new UserError("Non-SMTP addresses may be preserved or removed; creation requires Exchange tools.");
            if (!seen.Add(address)) throw new UserError("Duplicate proxy address: " + address);
            next.Proxies.Add(address);
        }
        if (request.Provision)
        {
            if (!old.CanEnable) throw new UserError("Only a plain AD user without existing Exchange recipient or mailbox state can be enabled. Use Exchange tools for migrations and conversions.");
            string routing = Demo ? "contoso.mail.onmicrosoft.com" : Setting("RoutingDomain").Trim();
            if (routing.Length == 0 || !target.EndsWith("@" + routing, StringComparison.OrdinalIgnoreCase)) throw new UserError("The remote routing address must use the configured tenant routing domain.");
            if (!next.Proxies.Any(p => p.Equals("smtp:" + target, StringComparison.OrdinalIgnoreCase))) next.Proxies.Add("smtp:" + target);
            next.RemoteType = "1"; next.TypeDetails = "2147483648"; next.DisplayType = "-2147483642";
        }
        if (request.MailboxType != "Regular" && request.MailboxType != "Shared" && request.MailboxType != "Other") throw new UserError("Invalid mailbox type.");
        if (request.MailboxType != old.MailboxType && !request.Provision)
        {
            if (!old.CanConvert || request.MailboxType == "Other") throw new UserError("Only remote user and remote shared mailboxes with a known recipient state can be converted. Local, room and equipment mailboxes require Exchange tools.");
            long flags = Int64.Parse(old.RemoteType, CultureInfo.InvariantCulture);
            next.RemoteType = (request.MailboxType == "Shared" ? flags | 96L : flags & ~96L).ToString(CultureInfo.InvariantCulture);
            next.TypeDetails = request.MailboxType == "Shared" ? "34359738368" : "2147483648";
            // Preserve display type, including ACLable synced mailbox state.
        }
        if (request.Provision && request.MailboxType == "Shared")
        {
            next.RemoteType = "97"; next.TypeDetails = "34359738368";
        }
        if (!Demo) CheckUnique(old, next);
        else foreach (Recipient other in List().Where(r => r.Id != old.Id))
            if (other.Proxies.Intersect(next.Proxies, StringComparer.OrdinalIgnoreCase).Any() || other.Primary.Equals(next.Primary, StringComparison.OrdinalIgnoreCase) || next.Upn.Length != 0 && other.Upn.Equals(next.Upn, StringComparison.OrdinalIgnoreCase)) throw new UserError("An email address or user principal name is already assigned to another sample recipient.");
        return next;
    }
    string CloudCommand(Recipient old, Recipient next)
    {
        if (old.MailboxType == next.MailboxType || !old.Remote) return "";
        return "Set-Mailbox -Identity '" + (old.Upn.Length > 0 ? old.Upn : old.Primary).Replace("'", "''") + "' -Type " + next.MailboxType;
    }
    static string Escape(string value) { return value.Replace("\\", "\\5c").Replace("*", "\\2a").Replace("(", "\\28").Replace(")", "\\29").Replace("\0", "\\00"); }
    void CheckUnique(Recipient old, Recipient next)
    {
        // Uniqueness includes all object classes throughout this controller's domain.
        string filter = "(|" + (next.Upn.Length == 0 ? "" : "(userPrincipalName=" + Escape(next.Upn) + ")") + "(mail=" + Escape(next.Primary) + ")" + String.Concat(next.Proxies.Select(p => "(proxyAddresses=" + Escape(p) + ")")) + ")";
        byte[] cookie = new byte[0];
        using (LdapConnection ldap = PagedConnection()) do
        {
            SearchRequest request = new SearchRequest(Connection().NamingContext, filter, SearchScope.Subtree, new string[] { "objectGUID" });
            PageResultRequestControl paging = new PageResultRequestControl(100); paging.Cookie = cookie; request.Controls.Add(paging);
            SearchResponse response = (SearchResponse)ldap.SendRequest(request);
            foreach (SearchResultEntry entry in response.Entries)
                if (new Guid((byte[])entry.Attributes["objectGUID"][0]).ToString() != old.Id) throw new UserError("An email address or user principal name is already assigned to another object in the directory domain.");
            cookie = Cookie(response);
        } while (cookie.Length != 0);
    }
    List<Change> Changes(Recipient old, Recipient next)
    {
        List<Change> changes = new List<Change>();
        Action<string, string, string> add = (name, before, after) => { if ((before ?? "") != (after ?? "")) changes.Add(new Change { Attribute = name, Before = before ?? "", After = after ?? "" }); };
        add("mailNickname", old.Alias, next.Alias); add("mail", old.Primary, next.Primary); add("targetAddress", old.Target, next.Target);
        add("userPrincipalName", old.Upn, next.Upn);
        add("proxyAddresses", String.Join("\n", old.Proxies.OrderBy(p => p, StringComparer.Ordinal).ToArray()), String.Join("\n", next.Proxies.OrderBy(p => p, StringComparer.Ordinal).ToArray()));
        add("msExchHideFromAddressLists", old.Hidden.ToString(), next.Hidden.ToString());
        add("msExchRequireAuthToSendTo", old.Authenticated.ToString(), next.Authenticated.ToString());
        add("msExchRemoteRecipientType", old.RemoteType, next.RemoteType); add("msExchRecipientTypeDetails", old.TypeDetails, next.TypeDetails); add("msExchRecipientDisplayType", old.DisplayType, next.DisplayType);
        for (int i = 0; i < 15; i++) add("extensionAttribute" + (i + 1), old.Custom[i], next.Custom[i]);
        foreach (ProfileField field in ProfileFields()) add(field.Attribute, ProfileValue(old, field.Attribute), ProfileValue(next, field.Attribute));
        return changes;
    }
    public static string ResolveAuditPath(string configured, string websiteRoot)
    {
        string path = String.IsNullOrWhiteSpace(configured) ? "~/App_Data/Logs" : Environment.ExpandEnvironmentVariables(configured.Trim());
        string web = Path.GetFullPath(websiteRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal)) path = Path.Combine(web, path.Substring(2).Replace('/', Path.DirectorySeparatorChar));
        if (!Path.IsPathRooted(path)) throw new UserError("AuditPath must be app-relative (~/App_Data/Logs) or an absolute path.");
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string data = Path.Combine(web, "App_Data") + Path.DirectorySeparatorChar;
        if (full.StartsWith(web, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(data, StringComparison.OrdinalIgnoreCase)) throw new UserError("Audit folders inside the website must be under the protected App_Data directory.");
        return full;
    }
    void Audit(string transaction, string state, Recipient recipient, List<Change> changes)
    {
        string full = ResolveAuditPath(Setting("AuditPath"), ctx.Server.MapPath("~/"));
        if (!Directory.Exists(full)) throw new UserError("Create the configured audit folder and grant the application pool write access before enabling writes.");
        string record = json.Serialize(new { Utc = DateTime.UtcNow.ToString("o"), Transaction = transaction, State = state, Actor = ctx.User.Identity.Name, Id = recipient.Id, Changes = changes });
        lock (AuditLock) using (FileStream stream = new FileStream(Path.Combine(full, "ecp-" + DateTime.UtcNow.ToString("yyyy-MM-dd") + ".jsonl"), FileMode.Append, FileAccess.Write, FileShare.Read))
        using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false))) { writer.WriteLine(record); writer.Flush(); stream.Flush(true); }
    }
    void SaveDirectory(Recipient old, Recipient next, List<Change> changes)
    {
        string transaction = Guid.NewGuid().ToString("N");
        Audit(transaction, "intent", old, changes);
        using (LdapConnection ldap = PagedConnection())
        {
            Recipient current = Find(old.Id);
            if (current.Version != old.Version) throw new UserError("The recipient changed while editing. Refresh before saving.");
            ModifyRequest request = DirectoryMutation.Build(current.Dn, next, changes);
            // LDAP Replace without values clears a property; one Modify applies the changes together.
            try { ldap.SendRequest(request); }
            catch { Audit(transaction, "failed-or-unknown", old, changes); throw; }
        }
        Audit(transaction, "committed", next, changes);
        Recipient refreshed = Find(old.Id); next.Version = refreshed.Version;
    }
    List<Recipient> Samples()
    {
        string[] names = { "Alex Morgan", "Amelia Brooks", "Benjamin Carter", "Charlotte Evans", "Daniel Foster", "Emma Wilson", "Henry Mitchell", "Isabella Parker", "James Bennett", "Olivia Reed", "Sophia Turner", "William Hayes" };
        List<Recipient> users = new List<Recipient>();
        for (int i = 0; i < names.Length; i++)
        {
            string alias = names[i].ToLowerInvariant().Replace(' ', '.'); bool remote = i != 3 && i != 8;
            Recipient r = new Recipient { Id = Guid.NewGuid().ToString(), Name = names[i], Upn = alias + "@contoso.com", Account = alias, Dn = "CN=" + names[i] + ",OU=People,DC=contoso,DC=com", Version = "1", Alias = alias, Primary = alias + "@contoso.com", Target = remote ? "SMTP:" + alias + "@contoso.mail.onmicrosoft.com" : "", RemoteType = remote ? "4" : "", TypeDetails = remote ? "2147483648" : "", DisplayType = remote ? "-2147483642" : "", Hidden = i == 6 || i == 10 };
            if (i == 6 || i == 10) { r.RemoteType = "100"; r.TypeDetails = "34359738368"; }
            if (i == 5) r.RemoteType = "6"; // Migrated + provision archive.
            if (i == 9) r.RemoteType = "20"; // Migrated + deprovision archive.
            r.Proxies.Add("SMTP:" + r.Primary); r.Proxies.Add("smtp:" + alias.Split('.')[0] + "@contoso.com");
            if (remote) r.Proxies.Add("smtp:" + alias + "@contoso.mail.onmicrosoft.com");
            r.Custom[0] = i % 2 == 0 ? "Operations" : "Finance"; r.Custom[1] = "Berlin";
            users.Add(r);
        }
        int mailboxCount;
        if (!Int32.TryParse(Setting("DemoMailboxCount"), out mailboxCount)) mailboxCount = 10;
        mailboxCount = Math.Max(10, Math.Min(5000, mailboxCount));
        for (int i = 10; i < mailboxCount; i++)
        {
            string alias = "test.recipient" + i.ToString("D5", CultureInfo.InvariantCulture); bool shared = i % 5 == 0;
            Recipient r = new Recipient { Id = Guid.NewGuid().ToString(), Name = "Test recipient " + i.ToString("D5", CultureInfo.InvariantCulture), Upn = alias + "@contoso.com", Account = alias, Dn = "CN=" + alias + ",OU=People,DC=contoso,DC=com", Version = "1", Alias = alias, Primary = alias + "@contoso.com", Target = "SMTP:" + alias + "@contoso.mail.onmicrosoft.com", RemoteType = shared ? "100" : "4", TypeDetails = shared ? "34359738368" : "2147483648", DisplayType = "-2147483642" };
            r.Proxies.Add("SMTP:" + r.Primary); users.Add(r);
        }
        users.Add(new Recipient { Id = Guid.NewGuid().ToString(), Name = "Health mailbox fixture", Account = "HealthMailbox-Test", Alias = "health", Primary = "health@contoso.com", Upn = "health@contoso.com", Version = "1", TypeDetails = "1", LocalMailbox = true });
        users.Add(new Recipient { Id = Guid.NewGuid().ToString(), Name = "Critical system fixture", Account = "critical-test", CriticalSystem = true, Version = "1", TypeDetails = "1", Primary = "critical@contoso.com", Upn = "critical@contoso.com" });
        SampleProfiles(users);
        return users;
    }
}
