using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

public static class EntraTokenTests
{
    sealed class Keys : IEntraSigningKeys
    {
        public EntraSigningKey Key;
        public EntraSigningKey Find(string kid, bool refresh) { return kid == Key.Kid ? Key : null; }
    }
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static string Encode(byte[] value) { return Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_'); }
    static string Token(RSACryptoServiceProvider rsa, Dictionary<string, object> claims, string algorithm = "RS256", string kid = "test-key", bool remoteKey = false)
    {
        var header = new Dictionary<string, object> { {"alg",algorithm},{"kid",kid},{"typ","JWT"} };
        if (remoteKey) header["jku"] = "https://attacker.example/keys";
        string signed = Encode(Encoding.UTF8.GetBytes(Json.Serialize(header))) + "." + Encode(Encoding.UTF8.GetBytes(Json.Serialize(claims)));
        return signed + "." + Encode(rsa.SignData(Encoding.ASCII.GetBytes(signed), CryptoConfig.MapNameToOID("SHA256")));
    }
    static void Reject(Action action, int status, string name)
    {
        try { action(); } catch (EntraAuthException ex) { if (ex.Status != status) throw new Exception(name + ": wrong status"); Console.WriteLine("PASS: " + name); return; }
        throw new Exception("Accepted invalid token: " + name);
    }
    public static void Run()
    {
        DateTime now = new DateTime(2026,10,27,12,0,0,DateTimeKind.Utc);
        long seconds = (long)(now - new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
        var settings = new EntraSettings { TenantId="11111111-1111-4111-8111-111111111111", ClientId="22222222-2222-4222-8222-222222222222" };
        var original = new Dictionary<string, object> { {"iss",settings.Issuer},{"tid",settings.TenantId},{"aud",settings.Audience},{"azp",settings.ClientId},{"ver","2.0"},{"exp",seconds+3600},{"nbf",seconds-60},{"iat",seconds-60},{"oid","44444444-4444-4444-8444-444444444444"},{"scp","access_as_user"},{"name","Demo administrator"} };
        using (var rsa = new RSACryptoServiceProvider(2048))
        {
            rsa.PersistKeyInCsp=false;
            var keys = new Keys { Key = new EntraSigningKey { Kid="test-key",Parameters=rsa.ExportParameters(false) } };
            string valid=Token(rsa,original);
            var identity=EntraTokenValidator.Validate(valid,settings,keys,now);
            if(identity.Actor!=settings.TenantId+"/44444444-4444-4444-8444-444444444444")throw new Exception("Actor identity mismatch");
            Console.WriteLine("PASS: Signed scoped user token is accepted with immutable tenant/object actor");
            foreach (var test in new [] { new {Key="aud",Value="wrong-api"},new {Key="tid",Value="other-tenant"},new {Key="iss",Value="https://attacker.example/v2.0"},new {Key="azp",Value="another-client"},new {Key="ver",Value="1.0"},new {Key="oid",Value="not-a-guid"} })
            { var claims=new Dictionary<string,object>(original);claims[test.Key]=test.Value;Reject(()=>EntraTokenValidator.Validate(Token(rsa,claims),settings,keys,now),401,"Reject wrong "+test.Key); }
            var expired=new Dictionary<string,object>(original);expired["exp"]=seconds-600;Reject(()=>EntraTokenValidator.Validate(Token(rsa,expired),settings,keys,now),401,"Reject expired token");
            var future=new Dictionary<string,object>(original);future["nbf"]=seconds+600;Reject(()=>EntraTokenValidator.Validate(Token(rsa,future),settings,keys,now),401,"Reject future token");
            var noRole=new Dictionary<string,object>(original);noRole.Remove("roles");
            EntraTokenValidator.Validate(Token(rsa,noRole),settings,keys,now);
            Console.WriteLine("PASS: Default-access user token needs no roles claim");
            var noScope=new Dictionary<string,object>(original);noScope.Remove("scp");Reject(()=>EntraTokenValidator.Validate(Token(rsa,noScope),settings,keys,now),403,"Reject ID/application token without delegated scope");
            var wrongScope=new Dictionary<string,object>(original);wrongScope["scp"]="access_as_user.attacker";Reject(()=>EntraTokenValidator.Validate(Token(rsa,wrongScope),settings,keys,now),403,"Reject scope-prefix confusion");
            var appOnly=new Dictionary<string,object>(original);appOnly["idtyp"]="app";Reject(()=>EntraTokenValidator.Validate(Token(rsa,appOnly),settings,keys,now),403,"Reject application-only identity");
            var bound=new Dictionary<string,object>(original);bound["cnf"]=new Dictionary<string,object>{{"jkt","bound-key"}};Reject(()=>EntraTokenValidator.Validate(Token(rsa,bound),settings,keys,now),401,"Reject unsupported proof-of-possession token");
            Reject(()=>EntraTokenValidator.Validate(Token(rsa,original,"none"),settings,keys,now),401,"Reject unsigned algorithm");
            Reject(()=>EntraTokenValidator.Validate(Token(rsa,original,"HS256"),settings,keys,now),401,"Reject algorithm confusion");
            Reject(()=>EntraTokenValidator.Validate(Token(rsa,original,"RS256","unknown"),settings,keys,now),401,"Reject unknown key ID");
            Reject(()=>EntraTokenValidator.Validate(Token(rsa,original,"RS256","test-key",true),settings,keys,now),401,"Reject token-supplied remote key URL");
            string[] parts=valid.Split('.');parts[2]=(parts[2][0]=='A'?"B":"A")+parts[2].Substring(1);
            Reject(()=>EntraTokenValidator.Validate(String.Join(".",parts),settings,keys,now),401,"Reject tampered signature");
            Reject(()=>EntraTokenValidator.Validate(new string('x',32769),settings,keys,now),401,"Reject oversized bearer token");
        }
        if (EcpApi.AutomaticEntraRedirect(new Uri("https://ecp.example.com/tools/ecp/Default.aspx?q=1"), "/tools/ecp") != "https://ecp.example.com/tools/ecp/auth-redirect.html") throw new Exception("Subpath redirect mismatch");
        if (EcpApi.AutomaticEntraRedirect(new Uri("https://ecp.example.com:8443/"), "/") != "https://ecp.example.com:8443/auth-redirect.html") throw new Exception("Root redirect mismatch");
        Reject(()=>EcpApi.AutomaticEntraRedirect(new Uri("http://localhost/"), "/"),403,"Reject HTTP automatic redirect");
        Console.WriteLine("PASS: Automatic redirect preserves HTTPS origin/port/application path and drops query");
        Console.WriteLine("Entra token tests used ephemeral local keys only; no tenant connection or credentials.");
    }
}
