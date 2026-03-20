using TestGemini.Services;

namespace TestGemini.Middleware;

public sealed class SetupCheckMiddleware(RequestDelegate next, IDatabaseConfigService dbConfig)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!dbConfig.IsConfigured && ShouldRedirect(context.Request.Path))
        {
            context.Response.Redirect("/setup");
            return;
        }
        await next(context);
    }

    private static bool ShouldRedirect(PathString path)
    {
        var p = path.Value ?? "";
        if (p.StartsWith("/setup", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/account", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/_content", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/css", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/js", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.StartsWith("/lib", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
