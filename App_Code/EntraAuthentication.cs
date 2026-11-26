using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public sealed class EntraAuthException : Exception
{
    public int Status;
    public EntraAuthException(int status, string message) : base(message) { Status = status; }
}
public sealed class EntraSettings
{
    public string TenantId, ClientId, RedirectUri;
    public string Audience { get { return ClientId; } }
    public string Scope { get { return "access_as_user"; } }
    public string Issuer { get { return "https://login.microsoftonline.com/" + TenantId + "/v2.0"; } }
    public string Authority { get { return "https://login.microsoftonline.com/" + TenantId; } }
    public string FullScope { get { return ClientId + "/" + Scope; } }
    static string Get(string key) { return ConfigurationManager.AppSettings[key] ?? ""; }
    static string Id(string key)
    {
        Guid id;
        if (!Guid.TryParse(Get(key), out id) || id == Guid.Empty) throw new EntraAuthException(503, "Configure " + key + " before enabling Entra authentication.");
        return id.ToString();
    }
    public static EntraSettings Load()
    {
        EntraSettings settings = new EntraSettings { TenantId = Id("EntraTenantId"), ClientId = Id("EntraClientId") };
        return settings;
    }
}
public sealed class EntraSigningKey
{
    public string Kid;
    public RSAParameters Parameters;
}
public interface IEntraSigningKeys { EntraSigningKey Find(string kid, bool refresh); }
public sealed class EntraIdentity
{
    public string Actor, Display;
}
public static class EntraTokenValidator
{
    public static byte[] Decode(string value, int limit)
    {
        if (String.IsNullOrEmpty(value) || value.Length > limit || !Regex.IsMatch(value, @"^[A-Za-z0-9_-]+$") || value.Length % 4 == 1) throw new EntraAuthException(401, "Invalid bearer token encoding.");
        string padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
    }
    static Dictionary<string, object> Object(byte[] bytes)
    {
        var value = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 }.DeserializeObject(new UTF8Encoding(false, true).GetString(bytes)) as Dictionary<string, object>;
        if (value == null) throw new EntraAuthException(401, "Invalid bearer token object.");
        return value;
    }
    static string StringClaim(Dictionary<string, object> claims, string name, bool required)
    {
        object raw; string value = claims.TryGetValue(name, out raw) ? raw as string : null;
        if (required && String.IsNullOrEmpty(value)) throw new EntraAuthException(401, "Bearer token is missing required claims.");
        return value ?? "";
    }
    static long NumberClaim(Dictionary<string, object> claims, string name)
    {
        object value;
        if (!claims.TryGetValue(name, out value) || !(value is int || value is long || value is decimal || value is double)) throw new EntraAuthException(401, "Invalid bearer token time claims.");
        decimal number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        if (number != Decimal.Truncate(number) || number < 0 || number > 253402300799M) throw new EntraAuthException(401, "Invalid bearer token time claims.");
        return (long)number;
    }
    public static EntraIdentity Validate(string token, EntraSettings settings, IEntraSigningKeys keys, DateTime now)
    {
        try { return ValidateCore(token, settings, keys, now); }
        catch (EntraAuthException) { throw; }
        catch (Exception ex)
        {
            if (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is DecoderFallbackException || ex is OverflowException || ex is CryptographicException)
                throw new EntraAuthException(401, "Invalid bearer token.");
            throw;
        }
    }
    static EntraIdentity ValidateCore(string token, EntraSettings settings, IEntraSigningKeys keys, DateTime now)
    {
        if (String.IsNullOrEmpty(token) || token.Length > 32768) throw new EntraAuthException(401, "A valid Entra API access token is required.");
        string[] parts = token.Split('.');
        if (parts.Length != 3) throw new EntraAuthException(401, "Invalid bearer token format.");
        var header = Object(Decode(parts[0], 4096));
        string algorithm = StringClaim(header, "alg", true), kid = StringClaim(header, "kid", true), type = StringClaim(header, "typ", true);
        if (algorithm != "RS256" || (type != "JWT" && type != "at+jwt") || kid.Length > 256 || header.ContainsKey("crit") || header.ContainsKey("jku") || header.ContainsKey("jwk") || header.ContainsKey("enc"))
            throw new EntraAuthException(401, "Unsupported bearer token header.");
        EntraSigningKey key = keys.Find(kid, false) ?? keys.Find(kid, true);
        if (key == null) throw new EntraAuthException(401, "Unknown Entra signing key. Retry authentication.");
        using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(new CspParameters { ProviderType = 24, Flags = CspProviderFlags.CreateEphemeralKey }))
        {
            rsa.PersistKeyInCsp = false; rsa.ImportParameters(key.Parameters);
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), CryptoConfig.MapNameToOID("SHA256"), Decode(parts[2], 1024))) throw new EntraAuthException(401, "Invalid bearer token signature.");
        }
        var claims = Object(Decode(parts[1], 24576));
        if (claims.ContainsKey("cnf")) throw new EntraAuthException(401, "Proof-of-possession tokens are not supported by this bearer API.");
        if (StringClaim(claims, "iss", true) != settings.Issuer || StringClaim(claims, "ver", true) != "2.0" || !String.Equals(StringClaim(claims, "tid", true), settings.TenantId, StringComparison.OrdinalIgnoreCase) || !String.Equals(StringClaim(claims, "aud", true), settings.Audience, StringComparison.OrdinalIgnoreCase) || !String.Equals(StringClaim(claims, "azp", true), settings.ClientId, StringComparison.OrdinalIgnoreCase))
            throw new EntraAuthException(401, "Token issuer, tenant, API audience or client application does not match this deployment.");
        long current = (long)(now.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        long expires = NumberClaim(claims, "exp"), starts = NumberClaim(claims, "nbf"), issued = NumberClaim(claims, "iat");
        if (expires <= current - 120 || starts > current + 120 || issued > current + 120 || expires <= starts || issued > expires) throw new EntraAuthException(401, "Bearer token is expired or not yet valid.");
        Guid objectId;
        if (!Guid.TryParse(StringClaim(claims, "oid", true), out objectId) || objectId == Guid.Empty) throw new EntraAuthException(401, "A user object identity is required.");
        if (StringClaim(claims, "idtyp", false) == "app") throw new EntraAuthException(403, "Application-only tokens are not allowed.");
        string scopes = StringClaim(claims, "scp", false);
        if (!scopes.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Contains(settings.Scope, StringComparer.Ordinal))
            throw new EntraAuthException(403, "A delegated access token for this application is required. Configure assignment required on its enterprise application.");
        string display = StringClaim(claims, "name", false);
        return new EntraIdentity { Actor = settings.TenantId + "/" + objectId.ToString(), Display = display.Length == 0 ? objectId.ToString() : display };
    }
}
public sealed class EntraMetadataKeys : IEntraSigningKeys
{
    static readonly object Gate = new object();
    static string tenant;
    static DateTime validUntil, forcedAfter;
    static List<EntraSigningKey> cached = new List<EntraSigningKey>();
    readonly EntraSettings settings;
    public EntraMetadataKeys(EntraSettings value) { settings = value; }
    static Dictionary<string, object> Fetch(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
        request.Timeout = 8000; request.ReadWriteTimeout = 8000; request.AllowAutoRedirect = false; request.Accept = "application/json";
        using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
        using (StreamReader reader = new StreamReader(response.GetResponseStream(), new UTF8Encoding(false, true)))
        {
            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 262144) throw new EntraAuthException(503, "Entra signing metadata is unavailable.");
            char[] buffer = new char[2048]; StringBuilder body = new StringBuilder(); int count;
            while ((count = reader.Read(buffer, 0, buffer.Length)) != 0) { body.Append(buffer, 0, count); if (body.Length > 262144) throw new EntraAuthException(503, "Entra signing metadata exceeded its size limit."); }
            return new JavaScriptSerializer { MaxJsonLength = 262144, RecursionLimit = 16 }.DeserializeObject(body.ToString()) as Dictionary<string, object>;
        }
    }
    void Refresh()
    {
        try
        {
            var metadata = Fetch(settings.Issuer + "/.well-known/openid-configuration");
            object rawIssuer, rawUri;
            if (metadata == null || !metadata.TryGetValue("issuer", out rawIssuer) || rawIssuer as string != settings.Issuer || !metadata.TryGetValue("jwks_uri", out rawUri)) throw new EntraAuthException(503, "Unexpected Entra discovery metadata.");
            Uri uri;
            if (!Uri.TryCreate(rawUri as string, UriKind.Absolute, out uri) || uri.Scheme != "https" || uri.Host != "login.microsoftonline.com" || uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || (uri.AbsolutePath != "/" + settings.TenantId + "/discovery/v2.0/keys" && uri.AbsolutePath != "/common/discovery/v2.0/keys")) throw new EntraAuthException(503, "Unexpected Entra signing-key endpoint.");
            var document = Fetch(uri.AbsoluteUri); object rawKeys;
            if (document == null || !document.TryGetValue("keys", out rawKeys) || !(rawKeys is object[])) throw new EntraAuthException(503, "Invalid Entra signing metadata.");
            List<EntraSigningKey> loaded = new List<EntraSigningKey>();
            foreach (var item in (object[])rawKeys)
            {
                var key = item as Dictionary<string, object>; if (key == null) continue;
                object kty, use, alg, kid, modulus, exponent, issuer;
                if (!key.TryGetValue("kty", out kty) || kty as string != "RSA" || !key.TryGetValue("kid", out kid) || !(kid is string) || !key.TryGetValue("n", out modulus) || !key.TryGetValue("e", out exponent)) continue;
                if (key.TryGetValue("use", out use) && use as string != "sig" || key.TryGetValue("alg", out alg) && alg as string != "RS256") continue;
                if (key.TryGetValue("issuer", out issuer) && (!(issuer is string) || ((string)issuer).Replace("{tenantid}", settings.TenantId) != settings.Issuer)) continue;
                byte[] n = EntraTokenValidator.Decode(modulus as string, 1024), e = EntraTokenValidator.Decode(exponent as string, 16);
                if (n.Length < 256 || n.Length > 512 || e.Length < 1 || e.Length > 8) continue;
                loaded.Add(new EntraSigningKey { Kid = (string)kid, Parameters = new RSAParameters { Modulus = n, Exponent = e } });
            }
            if (loaded.Count == 0) throw new EntraAuthException(503, "No supported Entra signing keys are available.");
            cached = loaded; tenant = settings.TenantId; validUntil = DateTime.UtcNow.AddHours(1); forcedAfter = DateTime.UtcNow.AddMinutes(5);
        }
        catch (EntraAuthException) { throw; }
        catch (Exception) { throw new EntraAuthException(503, "Entra signing metadata could not be verified. Check HTTPS connectivity and certificate trust."); }
    }
    public EntraSigningKey Find(string kid, bool refresh)
    {
        lock (Gate)
        {
            if (tenant != settings.TenantId || validUntil <= DateTime.UtcNow || refresh && forcedAfter <= DateTime.UtcNow) Refresh();
            return cached.FirstOrDefault(k => k.Kid == kid);
        }
    }
}
