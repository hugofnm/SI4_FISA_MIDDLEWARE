namespace Polyveroo.FrontService;

public class FileServer
{
    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".txt"] = "text/plain; charset=utf-8"
    };

    private readonly string _root;

    public FileServer(string root)
    {
        _root = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
    }

    public async Task Serve(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, HEAD";
            return;
        }

        var path = Resolve(context.Request.Path.Value ?? "/");
        if (path is null || !File.Exists(path))
        {
            await NotFound(context);
            return;
        }

        var extension = Path.GetExtension(path);
        if (!MimeTypes.TryGetValue(extension, out var contentType))
        {
            await NotFound(context);
            return;
        }

        var file = new FileInfo(path);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = contentType;
        context.Response.ContentLength = file.Length;
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        if (HttpMethods.IsHead(context.Request.Method))
            return;

        await context.Response.SendFileAsync(path, context.RequestAborted);
    }

    private string? Resolve(string urlPath)
    {
        var relative = Uri.UnescapeDataString(urlPath).Replace('\\', '/');
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => segment is not ("." or ".." or "~") && !segment.StartsWith('~'))
            .ToList();
        if (segments.Any(segment => segment.Contains(':') || segment.Contains('\0')))
            return null;

        if (segments.Count == 0 || !Path.HasExtension(segments[^1]))
            segments.Add("index.html");

        var full = Path.GetFullPath(Path.Combine(_root, Path.Combine(segments.ToArray())));
        return full.StartsWith(_root, StringComparison.Ordinal) ? full : null;
    }

    private async Task NotFound(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        var page = Path.Combine(_root, "404.html");
        if (File.Exists(page))
        {
            context.Response.ContentType = MimeTypes[".html"];
            if (!HttpMethods.IsHead(context.Request.Method))
                await context.Response.SendFileAsync(page, context.RequestAborted);
            return;
        }
        context.Response.ContentType = MimeTypes[".txt"];
        await context.Response.WriteAsync("Page introuvable.");
    }
}
