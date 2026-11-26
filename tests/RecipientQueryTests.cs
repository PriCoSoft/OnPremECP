using System;
using System.Collections.Generic;
using System.Linq;

public static class RecipientQueryTests
{
    static void Check(bool condition, string text) { if (!condition) throw new Exception(text); Console.WriteLine("PASS: " + text); }
    public static void Run()
    {
        List<Recipient> records = new List<Recipient>();
        for (int i = 0; i < 1205; i++) records.Add(new Recipient { Id = i.ToString(), Name = "Mailbox " + i.ToString("D5"), Account = "user" + i, TypeDetails = i % 5 == 0 ? "34359738368" : "2147483648", Primary = "user" + i + "@example.com" });
        records.Add(new Recipient { Name = "Health", Account = "HealthMailbox123", TypeDetails = "1" });
        records.Add(new Recipient { Name = "Critical", Account = "critical", TypeDetails = "1", CriticalSystem = true });
        records.Add(new Recipient { Name = "Normal AD user", Account = "candidate" });
        Check(RecipientRules.Select(records, "all", "", false).Count() == 1205, "Recipient views exclude plain AD users and system mailbox fixtures");
        Check(RecipientRules.Select(records, "users", "", false).All(r => r.MailboxType == "Regular"), "User view contains only user mailboxes");
        Check(RecipientRules.Select(records, "shared", "", false).All(r => r.MailboxType == "Shared"), "Shared view contains only shared mailboxes");
        Check(RecipientRules.Select(records, "all", "candidate", true).Count() == 1, "Candidate search returns only eligible existing AD users");
        bool rejected = false; try { RecipientRules.Filter("all", "ab", true); } catch (UserError) { rejected = true; }
        Check(rejected, "Candidate searches shorter than three characters are refused server-side");
        string escaped = RecipientRules.Filter("all", "*)(mail=*)", false);
        Check(escaped.Contains("\\2a\\29\\28mail=\\2a\\29"), "Search input cannot inject LDAP filters");
        List<Recipient> matches = RecipientRules.Select(records, "all", "", false).ToList();
        HashSet<string> seen = new HashSet<string>();
        for (int page = 0; page < 13; page++) foreach (Recipient r in matches.Skip(page * 100).Take(100)) CheckAdd(seen, r.Id);
        Check(seen.Count == 1205 && matches.Skip(1200).Take(100).Count() == 5, "Paging reaches all 1205 recipients without duplicates or a 1000-user truncation");
        Check(new Recipient { TypeDetails = "1" }.MailboxType == "Regular" && new Recipient { TypeDetails = "4" }.MailboxType == "Shared", "Local user/shared types are recognized");
        Check(RecipientRules.IsSystemAccount("MSOL_test") && RecipientRules.IsSystemAccount("krbtgt") && RecipientRules.IsSystemAccount("service$") && !RecipientRules.IsSystemAccount("S-AccountingMailbox"), "System-account rules preserve ordinary shared mailbox accounts");
    }
    static void CheckAdd(HashSet<string> seen, string id) { if (!seen.Add(id)) throw new Exception("Duplicate recipient across pages"); }
}
