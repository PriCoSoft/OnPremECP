using System;
using System.Security.Principal;
using System.Web;

public partial class EcpApi
{
    string actorDisplay;
    string AuthenticationMode { get { return String.IsNullOrEmpty(Setting("AuthenticationMode")) ? "Windows" : Setting("AuthenticationMode"); } }
    public static string AutomaticEntraRedirect(Uri requestUrl, string applicationPath)
    {
        if (requestUrl == null || requestUrl.Scheme != "https" || requestUrl.UserInfo.Length != 0) throw new EntraAuthException(403, "Entra authentication requires HTTPS.");
        string path = (applicationPath ?? "").TrimEnd('/');
        if (path.Length != 0 && (!path.StartsWith("/", StringComparison.Ordinal) || path.Contains("..") || path.Contains("?") || path.Contains("#") || path.Contains("\\"))) throw new EntraAuthException(503, "Invalid application path.");
        return requestUrl.GetLeftPart(UriPartial.Authority) + path + "/auth-redirect.html";
    }
    void SetEntraRedirect(EntraSettings settings) { settings.RedirectUri = AutomaticEntraRedirect(ctx.Request.Url, ctx.Request.ApplicationPath); }
    object PublicAuthenticationConfiguration()
    {
        if (AuthenticationMode == "Windows") return new { AuthenticationMode = "Windows", Configured = true };
        if (AuthenticationMode != "Entra") throw new EntraAuthException(503, "AuthenticationMode must be Windows or Entra.");
        try
        {
            EntraSettings settings = EntraSettings.Load();
            if (!ctx.Request.IsSecureConnection) throw new EntraAuthException(503, "Entra mode requires an HTTPS deployment, including the browser and API.");
            SetEntraRedirect(settings);
            return new { AuthenticationMode = "Entra", Configured = true, TenantId = settings.TenantId, ClientId = settings.ClientId, Authority = settings.Authority, Scope = settings.FullScope, RedirectUri = settings.RedirectUri };
        }
        catch (EntraAuthException ex) { return new { AuthenticationMode = "Entra", Configured = false, Error = ex.Message }; }
    }
    void AuthorizeEntra()
    {
        EntraSettings settings = EntraSettings.Load();
        if (!ctx.Request.IsSecureConnection) throw new EntraAuthException(403, "Entra authentication requires HTTPS. There is no HTTP bearer-token bypass.");
        SetEntraRedirect(settings);
        string header = ctx.Request.Headers["Authorization"] ?? "";
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) throw new EntraAuthException(401, "Sign in using the assigned Microsoft Entra application.");
        string token = header.Substring(7);
        EntraIdentity identity = EntraTokenValidator.Validate(token, settings, new EntraMetadataKeys(settings), DateTime.UtcNow);
        ctx.User = new GenericPrincipal(new GenericIdentity(identity.Actor, "EntraBearer"), new string[0]);
        actorDisplay = identity.Display;
        if ((ctx.Session["entra-actor"] as string) != identity.Actor)
        {
            ctx.Session.Clear(); ctx.Session["entra-actor"] = identity.Actor;
        }
    }
    string DisplayIdentity { get { return actorDisplay ?? ctx.User.Identity.Name; } }
}
