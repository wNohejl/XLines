using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace XLines.Desk.Hosting;

/// <summary>What the edge sends on every response.</summary>
public sealed class DeskEdgeOptions
{
    /// <summary>The Content-Security-Policy, before <see cref="ExtraImageSources"/> join it.</summary>
    public string ContentSecurityPolicy { get; set; } = DeskEdge.DefaultContentSecurityPolicy;

    /// <summary>
    /// Origins the desk may load images from beyond its own, appended to the policy's
    /// <c>img-src</c> — for an application whose windows show pictures served elsewhere.
    /// </summary>
    public IList<string> ExtraImageSources { get; } = new List<string>();
}

/// <summary>
/// What the web host does differently when something other than its own machine can reach it.
/// See ADR 0019.
///
/// <para>
/// <c>Hosting:BehindProxy</c> says TLS ends at a reverse proxy on a network nothing else can
/// reach. The host then believes the proxy's <c>X-Forwarded-For</c> and <c>-Proto</c>, so the
/// sign-in limit counts the visitor's address rather than the proxy's and a cookie marked Secure
/// is issued over what the visitor sees as HTTPS, and it leaves redirecting to HTTPS to the proxy
/// that owns port 80.
/// </para>
///
/// <para>
/// The security headers are sent in every mode: the desk is never framed, loads nothing from
/// another origin, and has no reason to tell another site where a visitor came from.
/// </para>
///
/// <para>
/// The windows' live connection is refused to a page from any other origin, in every mode: a browser
/// holds no site back from opening a WebSocket to another, so the server has to.
/// </para>
/// </summary>
public static class DeskEdge
{
    /// <summary>
    /// Everything from this origin, nothing from any other. Two allowances, both forced by the
    /// framework rather than chosen: inline styles, because MudBlazor positions and sizes with
    /// <c>style</c> attributes; and inline script, because Blazor's <c>ImportMap</c> is an inline
    /// <c>&lt;script type="importmap"&gt;</c> whose content changes with every build, so it can be
    /// neither hashed in advance nor given a nonce. No script can arrive from anywhere else, and
    /// nothing is fetched, framed or posted cross-origin.
    /// </summary>
    public const string DefaultContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; " +
        "font-src 'self' data:; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// The default policy with one more connection allowed, for a desk run from the SDK or the
    /// IDE: the browser-refresh script that <c>dotnet watch</c> injects and Browser Link both
    /// open a socket to a second port on the developer's own machine, and under the default
    /// every page load logged them blocked. Local ports only, and only for an application that
    /// chooses it in Development; a published desk keeps <see cref="DefaultContentSecurityPolicy"/>.
    /// Derived from the default rather than spelt out again, so the two cannot drift apart in any
    /// other directive.
    /// </summary>
    public static readonly string DevelopmentContentSecurityPolicy = DefaultContentSecurityPolicy.Replace(
        "connect-src 'self';",
        "connect-src 'self' http://localhost:* https://localhost:* ws://localhost:* wss://localhost:*;");

    public static bool IsBehindProxy(this IConfiguration configuration)
        => configuration.GetValue("Hosting:BehindProxy", false);

    /// <summary>
    /// The edge's options, always; and, behind a proxy, trust in its forwarded headers.
    /// </summary>
    public static IServiceCollection AddDeskEdge(
        this IServiceCollection services, IConfiguration configuration, Action<DeskEdgeOptions>? configure = null)
    {
        var edge = services.AddOptions<DeskEdgeOptions>();
        if (configure is not null)
            edge.Configure(configure);

        if (!configuration.IsBehindProxy())
            return services;

        services.Configure<ForwardedHeadersOptions>(forwarded =>
        {
            forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // The proxy's address is whatever the container network gives it, so it cannot be
            // listed in advance. Trusting any sender is safe only because the web container
            // publishes no port: the proxy is the only thing that can reach it. ADR 0019 says
            // why it must stay that way.
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            forwarded.ForwardLimit = 1;
        });

        return services;
    }

    /// <summary>First in the pipeline, so everything after it sees the visitor, not the proxy.</summary>
    public static WebApplication UseDeskEdge(this WebApplication app)
    {
        if (app.Configuration.IsBehindProxy())
            app.UseForwardedHeaders();

        var headers = Headers(app.Services.GetRequiredService<IOptions<DeskEdgeOptions>>().Value);

        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                foreach (var (name, value) in headers)
                    context.Response.Headers[name] = value;
                return Task.CompletedTask;
            });
            await next();
        });

        // After the headers, so a refusal carries them too; before the gate, which asks who somebody
        // is and not which page sent them.
        app.Use((context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(CircuitPath) || !IsFromAnotherOrigin(context.Request))
                return next(context);

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        });

        return app;
    }

    /// <summary>Where Blazor Server keeps its hub: the negotiation, the WebSocket and the fallbacks.</summary>
    private const string CircuitPath = "/_blazor";

    /// <summary>
    /// Whether the browser says another site's page sent this. No <c>Origin</c> is not another
    /// origin: a browser always names one on a WebSocket, and what is not a browser carries nobody's
    /// session. The scheme is left out, because a proxy that ends TLS may not have said so; the host
    /// and port are the ones the visitor asked for.
    /// </summary>
    public static bool IsFromAnotherOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0)
            return false;

        // "null" is what a sandboxed frame or a local file sends, and is not an absolute address.
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var from))
            return true;

        var samePort = request.Host.Port is { } port ? port == from.Port : from.IsDefaultPort;
        return !samePort || !string.Equals(from.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The seven headers every response carries, with the policy's image sources joined.</summary>
    public static IReadOnlyDictionary<string, string> Headers(DeskEdgeOptions options) => new Dictionary<string, string>
    {
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "DENY",
        ["Referrer-Policy"] = "strict-origin-when-cross-origin",
        ["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()",
        ["Cross-Origin-Opener-Policy"] = "same-origin",
        ["Content-Security-Policy"] = Compose(options),
        // A desk is somebody's workplace, not a page to be found.
        ["X-Robots-Tag"] = "noindex, nofollow",
    };

    private static string Compose(DeskEdgeOptions options)
    {
        if (options.ExtraImageSources.Count == 0)
            return options.ContentSecurityPolicy;

        var extra = string.Join(' ', options.ExtraImageSources);
        var directives = options.ContentSecurityPolicy.Split(';').Select(d => d.Trim()).Where(d => d.Length > 0).ToList();
        var image = directives.FindIndex(d => d.StartsWith("img-src", StringComparison.OrdinalIgnoreCase));

        if (image < 0)
            directives.Add("img-src " + extra);
        else
            directives[image] += " " + extra;

        return string.Join("; ", directives);
    }
}
