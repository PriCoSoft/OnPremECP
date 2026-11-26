using System;
using System.Collections.Generic;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Linq;
using System.Text;

public static class RecipientRules
{
    static readonly string[] Prefixes = { "HealthMailbox", "SystemMailbox", "SM_", "FederatedEmail.", "Migration.", "DiscoverySearchMailbox", "CAS_", "MSOL_", "AAD_", "krbtgt" };
    public static bool IsSystemAccount(string account)
    {
        account = account ?? "";
        return account.EndsWith("$", StringComparison.Ordinal) || Prefixes.Any(p => account.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
    static string EscapeFilter(string value) { return value.Replace("\\", "\\5c").Replace("*", "\\2a").Replace("(", "\\28").Replace(")", "\\29").Replace("\0", "\\00"); }
    public static string Filter(string kind, string query, bool candidates)
    {
        if (kind != "all" && kind != "users" && kind != "shared") throw new UserError("Invalid mailbox view.");
        if (candidates && query.Length < 3) throw new UserError("Enter at least three characters to search existing AD users.");
        string types = kind == "users" ? "(|(msExchRecipientTypeDetails=1)(msExchRecipientTypeDetails=2147483648))" : kind == "shared" ? "(|(msExchRecipientTypeDetails=4)(msExchRecipientTypeDetails=34359738368))" : "(|(msExchRecipientTypeDetails=1)(msExchRecipientTypeDetails=4)(msExchRecipientTypeDetails=2147483648)(msExchRecipientTypeDetails=34359738368))";
        if (candidates) types = "(&(|(!(msExchRecipientTypeDetails=*))(msExchRecipientTypeDetails=0))(|(!(msExchRemoteRecipientType=*))(msExchRemoteRecipientType=0))(|(!(msExchRecipientDisplayType=*))(msExchRecipientDisplayType=0))(!(targetAddress=*))(!(homeMDB=*))(!(homeMTA=*))(!(msExchHomeServerName=*)))";
        string excluded = "(!(isCriticalSystemObject=TRUE))(!(sAMAccountName=*$))" + String.Concat(Prefixes.Select(p => "(!(sAMAccountName=" + EscapeFilter(p) + "*))"));
        IEnumerable<string> searchAttributes = new string[] { "displayName", "sAMAccountName", "mailNickname", "mail", "userPrincipalName", "proxyAddresses" }.Concat(ProfileConfiguration.Enabled(System.Configuration.ConfigurationManager.AppSettings["VisibleProfileAttributes"]).Select(f => f.Attribute)).Distinct(StringComparer.OrdinalIgnoreCase);
        string text = query.Length == 0 ? "" : "(|" + String.Concat(searchAttributes.Select(a => "(" + a + "=*" + EscapeFilter(query) + "*)")) + ")";
        return "(&(objectCategory=person)(objectClass=user)" + types + excluded + text + ")";
    }
    public static IEnumerable<Recipient> Select(IEnumerable<Recipient> rows, string kind, string query, bool candidates)
    {
        Filter(kind, query, candidates);
        return rows.Where(r => candidates ? r.CanEnable : r.IsMailbox)
            .Where(r => candidates || kind == "all" || r.MailboxType == (kind == "users" ? "Regular" : "Shared"))
            .Where(r => query.Length == 0 || new string[] { r.Name, r.Account, r.Alias, r.Primary, r.Upn }.Concat(r.Proxies).Concat(r.Profile.Values).Any(v => (v ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Account, StringComparer.OrdinalIgnoreCase);
    }
}
public class RecipientStats { public int Total, Users, Shared; }
public class RecipientPage
{
    public List<Recipient> Recipients = new List<Recipient>();
    public int Page, PageSize, Total, TotalPages;
    public string Sort, Direction;
    public RecipientStats Stats;
}
class CountCache { public DateTime Until; public Dictionary<string, RecipientStats> Values = new Dictionary<string, RecipientStats>(); }

public partial class EcpApi
{
    int QueryNumber(string name, int fallback, int min, int max)
    {
        string text = ctx.Request.QueryString[name]; int number;
        if (String.IsNullOrEmpty(text)) return fallback;
        if (!Int32.TryParse(text, out number) || number < min || number > max) throw new UserError("Invalid " + name + ".");
        return number;
    }
    LdapConnection PagedConnection()
    {
        DirectoryConnectionInfo info = Connection();
        if (!info.Connected) throw new UserError(info.Message);
        return DirectoryConnection.Open(info.Server, DirectoryTransportSettings.Load());
    }
    SearchResponse SearchPage(LdapConnection ldap, string filter, string[] attributes, int pageSize, byte[] cookie, bool sort, string sortAttribute = "displayName", bool descending = false)
    {
        SearchRequest request = new SearchRequest(Connection().Scope, filter, SearchScope.Subtree, attributes);
        request.TimeLimit = TimeSpan.FromSeconds(25);
        PageResultRequestControl paging = new PageResultRequestControl(pageSize); paging.Cookie = cookie;
        request.Controls.Add(paging);
        if (sort) request.Controls.Add(new SortRequestControl(sortAttribute, descending));
        SearchResponse response = (SearchResponse)ldap.SendRequest(request);
        SortResponseControl sorted = response.Controls.OfType<SortResponseControl>().FirstOrDefault();
        if (sort && (sorted == null || sorted.Result != ResultCode.Success)) throw new UserError("The domain controller could not sort this recipient query.");
        return response;
    }
    byte[] Cookie(SearchResponse response)
    {
        PageResultResponseControl paging = response.Controls.OfType<PageResultResponseControl>().FirstOrDefault();
        if (paging == null) throw new UserError("The domain controller did not return LDAP paging information.");
        return paging.Cookie;
    }
    RecipientStats CountDirectory(LdapConnection ldap, string filter)
    {
        CountCache cache = ctx.Session["recipient-counts"] as CountCache;
        if (cache == null || cache.Until < DateTime.UtcNow) cache = new CountCache { Until = DateTime.UtcNow.AddSeconds(60) };
        RecipientStats counts;
        if (cache.Values.TryGetValue(filter, out counts)) return counts;
        counts = new RecipientStats(); byte[] cookie = new byte[0];
        do
        {
            SearchResponse response = SearchPage(ldap, filter, new string[] { "msExchRecipientTypeDetails" }, 500, cookie, false);
            foreach (SearchResultEntry entry in response.Entries)
            {
                string type = ProtocolValue(entry, "msExchRecipientTypeDetails");
                counts.Total++;
                if (type == "1" || type == "2147483648") counts.Users++;
                if (type == "4" || type == "34359738368") counts.Shared++;
            }
            cookie = Cookie(response);
        } while (cookie.Length != 0);
        if (cache.Values.Count >= 12) cache.Values.Clear();
        cache.Values[filter] = counts; ctx.Session["recipient-counts"] = cache;
        return counts;
    }
    RecipientPage QueryPage(bool candidates)
    {
        string kind = candidates ? "all" : ctx.Request.QueryString["type"] ?? "all";
        string query = Text(ctx.Request.QueryString["q"], 120, "Search");
        string filter = RecipientRules.Filter(kind, query, candidates);
        RecipientSort sort = RecipientSort.Parse(candidates ? "name" : ctx.Request.QueryString["sort"], candidates ? "asc" : ctx.Request.QueryString["direction"]);
        int number = QueryNumber("page", 1, 1, 1000000), size = QueryNumber("pageSize", 25, 1, 100);
        RecipientPage result = new RecipientPage { PageSize = size, Sort = sort.Key, Direction = sort.Descending ? "desc" : "asc" };
        if (Demo)
        {
            List<Recipient> rows = sort.Apply(RecipientRules.Select(List(), kind, query, candidates)).ToList();
            List<Recipient> all = List().Where(r => r.IsMailbox).ToList();
            result.Stats = new RecipientStats { Total = all.Count, Users = all.Count(r => r.MailboxType == "Regular"), Shared = all.Count(r => r.MailboxType == "Shared") };
            result.Total = rows.Count; result.TotalPages = Math.Max(1, (rows.Count + size - 1) / size); result.Page = Math.Min(number, result.TotalPages);
            result.Recipients = rows.Skip((result.Page - 1) * size).Take(size).ToList(); return result;
        }
        using (LdapConnection ldap = PagedConnection())
        {
            result.Stats = candidates ? new RecipientStats() : CountDirectory(ldap, RecipientRules.Filter("all", "", false));
            result.Total = CountDirectory(ldap, filter).Total;
            result.TotalPages = Math.Max(1, (result.Total + size - 1) / size); result.Page = Math.Min(number, result.TotalPages);
            if (result.Total == 0) return result;
            int offset = (result.Page - 1) * size;
            if (!sort.Computed) result.Recipients = ReadDirectoryRange(ldap, filter, sort.Attribute, sort.Descending, offset, size);
            else foreach (string group in sort.Groups())
            {
                string groupedFilter = "(&" + filter + group + ")";
                int count = CountDirectory(ldap, groupedFilter).Total;
                if (offset >= count) { offset -= count; continue; }
                int take = Math.Min(size - result.Recipients.Count, count - offset);
                result.Recipients.AddRange(ReadDirectoryRange(ldap, groupedFilter, "displayName", false, offset, take));
                offset = 0;
                if (result.Recipients.Count == size) break;
            }
            return result;
        }
    }
    List<Recipient> ReadDirectoryRange(LdapConnection ldap, string filter, string attribute, bool descending, int offset, int take)
    {
        List<Recipient> rows = new List<Recipient>(); byte[] cookie = new byte[0];
        do
        {
            SearchResponse response = SearchPage(ldap, filter, Attributes(), 100, cookie, true, attribute, descending);
            foreach (SearchResultEntry entry in response.Entries)
            {
                if (offset > 0) { offset--; continue; }
                rows.Add(ReadProtocol(entry)); if (rows.Count == take) return rows;
            }
            cookie = Cookie(response);
        } while (cookie.Length != 0);
        return rows;
    }
    static string ProtocolValue(SearchResultEntry entry, string name)
    {
        DirectoryAttribute attribute = entry.Attributes[name];
        if (attribute == null || attribute.Count == 0) return "";
        byte[] bytes = attribute[0] as byte[];
        return bytes == null ? Convert.ToString(attribute[0], CultureInfo.InvariantCulture) : Encoding.UTF8.GetString(bytes);
    }
    Recipient ReadProtocol(SearchResultEntry entry)
    {
        Func<string, string> value = name => ProtocolValue(entry, name);
        Recipient r = new Recipient { Id = new Guid((byte[])entry.Attributes["objectGUID"][0]).ToString(), Name = value("displayName"), Upn = value("userPrincipalName"), Account = value("sAMAccountName"), Dn = entry.DistinguishedName, Version = value("uSNChanged"), Alias = value("mailNickname"), Primary = value("mail"), Target = value("targetAddress"), RemoteType = value("msExchRemoteRecipientType"), TypeDetails = value("msExchRecipientTypeDetails"), DisplayType = value("msExchRecipientDisplayType") };
        if (r.Name.Length == 0) r.Name = r.Account;
        r.Hidden = value("msExchHideFromAddressLists").Equals("TRUE", StringComparison.OrdinalIgnoreCase);
        r.Authenticated = value("msExchRequireAuthToSendTo").Equals("TRUE", StringComparison.OrdinalIgnoreCase);
        r.CriticalSystem = value("isCriticalSystemObject").Equals("TRUE", StringComparison.OrdinalIgnoreCase);
        r.LocalMailbox = value("homeMDB").Length != 0 || value("homeMTA").Length != 0 || value("msExchHomeServerName").Length != 0;
        DirectoryAttribute proxies = entry.Attributes["proxyAddresses"];
        if (proxies != null) foreach (object raw in proxies) r.Proxies.Add(raw is byte[] ? Encoding.UTF8.GetString((byte[])raw) : Convert.ToString(raw));
        for (int i = 0; i < 15; i++) r.Custom[i] = value("extensionAttribute" + (i + 1));
        r.Profile = ReadProfile(value);
        return r;
    }
}
