using System;
using System.Collections.Generic;
using System.Linq;

public static class RecipientSortTests
{
    static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    public static void Run()
    {
        var rows=new List<Recipient>{new Recipient{Id="1",Name="Zed",Primary="z@example.com",TypeDetails="1",Hidden=false},new Recipient{Id="2",Name="Amy",Primary="a@example.com",TypeDetails="34359738368",Hidden=true},new Recipient{Id="3",Name="Bob",Primary="b@example.com",TypeDetails="4",Hidden=false}};
        Check(RecipientSort.Parse("email","desc").Apply(rows).First().Primary=="z@example.com","Email sorting supports descending order");
        Check(RecipientSort.Parse("type","asc").Apply(rows).First().MailboxType=="Shared","Type sorting groups local and remote shared mailboxes together");
        Check(RecipientSort.Parse("gal","asc").Apply(rows).First().Hidden,"GAL sorting uses visible No/Yes semantics");
        bool rejected=false;try{RecipientSort.Parse("userAccountControl","asc");}catch(UserError){rejected=true;}Check(rejected,"Arbitrary LDAP sort attributes are rejected");
    }
}
