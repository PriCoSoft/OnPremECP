using System;
using System.IO;
using System.Collections.Generic;
using System.Web;

// Serve explicitly allowlisted public assets through the application process.
// Web Forms. Do not use native TransmitFile/sendfile for cloud-backed files.
public sealed class EcpAssetHandler : IHttpHandler
{
    static readonly Dictionary<string, string> Assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        { "~/assets/app.css", "text/css" }, { "~/assets/app.js", "application/javascript" },
        { "~/assets/auth.js", "application/javascript" }, { "~/assets/redirect-bridge.js", "application/javascript" },
        { "~/assets/vendor/msal-browser.min.js", "application/javascript" }, { "~/assets/vendor/msal-redirect-bridge.min.js", "application/javascript" },
        { "~/assets/icon.svg", "image/svg+xml" }, { "~/app.webmanifest", "application/manifest+json" },
        { "~/service-worker.js", "application/javascript" }, { "~/offline.html", "text/html" }, { "~/auth-redirect.html", "text/html" }
    };
    public bool IsReusable { get { return true; } }

    public void ProcessRequest(HttpContext context)
    {
        context.Response.TrySkipIisCustomErrors = true;
        string path = VirtualPathUtility.ToAppRelative(context.Request.Path, context.Request.ApplicationPath);
        string contentType;
        if (!Assets.TryGetValue(path, out contentType)) { context.Response.StatusCode = 404; return; }
        string asset = path;

        if (context.Request.HttpMethod != "GET" && context.Request.HttpMethod != "HEAD")
        { context.Response.StatusCode = 405; context.Response.AddHeader("Allow", "GET, HEAD"); return; }

        byte[] bytes;
        try { bytes = File.ReadAllBytes(context.Server.MapPath(asset)); }
        catch (IOException) { context.Response.StatusCode = 503; return; }
        catch (UnauthorizedAccessException) { context.Response.StatusCode = 503; return; }

        context.Response.ContentType = contentType;
        context.Response.Charset = "utf-8";
        context.Response.Cache.SetCacheability(HttpCacheability.Private);
        context.Response.Cache.SetMaxAge(TimeSpan.Zero);
        context.Response.Cache.SetRevalidation(HttpCacheRevalidation.AllCaches);
        if (path == "~/auth-redirect.html") context.Response.Cache.SetNoStore();
        context.Response.AddHeader("Content-Length", bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (context.Request.HttpMethod == "GET") context.Response.OutputStream.Write(bytes, 0, bytes.Length);
    }
}
