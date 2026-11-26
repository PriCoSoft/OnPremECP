using System.Collections.Generic;
using System.DirectoryServices.Protocols;

public static class DirectoryMutation
{
    public static ModifyRequest Build(string distinguishedName, Recipient next, List<Change> changes)
    {
        ModifyRequest request = new ModifyRequest(distinguishedName);
        foreach (Change change in changes)
        {
            DirectoryAttributeModification property = new DirectoryAttributeModification { Name = change.Attribute, Operation = DirectoryAttributeOperation.Replace };
            if (change.Attribute == "proxyAddresses") { foreach (string proxy in next.Proxies) property.Add(proxy); }
            else if (change.Attribute == "msExchHideFromAddressLists") property.Add(next.Hidden ? "TRUE" : "FALSE");
            else if (change.Attribute == "msExchRequireAuthToSendTo") property.Add(next.Authenticated ? "TRUE" : "FALSE");
            else if (change.After.Length != 0) property.Add(change.After);
            request.Modifications.Add(property);
        }
        return request;
    }
}
