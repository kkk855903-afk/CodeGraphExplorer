using System.Security.Cryptography;
using System.Text;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Api;

public sealed class DesktopSessionSecurityState(string token)
{
    private readonly byte[] _token = Encoding.UTF8.GetBytes(token);

    public string? ExpectedHost { get; private set; }

    public string? ApprovedOrigin { get; private set; }

    public void Configure(string expectedHost, string approvedOrigin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedOrigin);
        ExpectedHost = expectedHost;
        ApprovedOrigin = approvedOrigin.TrimEnd('/');
    }

    public bool MatchesToken(string candidate)
    {
        var bytes = Encoding.UTF8.GetBytes(candidate);
        return bytes.Length == _token.Length
            && CryptographicOperations.FixedTimeEquals(bytes, _token);
    }
}

internal static class DesktopSessionSecurityExtensions
{
    private const string SessionHeader = "X-SourceGraph-Session";

    public static IServiceCollection AddDesktopSessionSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        if (configuration["Desktop:Session:Token"] is { Length: > 0 } token)
        {
            services.AddSingleton(new DesktopSessionSecurityState(token));
        }
        return services;
    }

    public static IApplicationBuilder UseDesktopSessionSecurity(
        this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api/v1")
                || context.RequestServices
                    .GetService<DesktopSessionSecurityState>() is not
                    { } security)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            if (security.ExpectedHost is null
                || security.ApprovedOrigin is null)
            {
                await WriteProblemAsync(
                    context,
                    StatusCodes.Status503ServiceUnavailable,
                    "desktop.session_not_ready",
                    "The desktop session is not ready.")
                    .ConfigureAwait(false);
                return;
            }
            if (!string.Equals(
                    context.Request.Host.Value,
                    security.ExpectedHost,
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteProblemAsync(
                    context,
                    StatusCodes.Status400BadRequest,
                    "desktop.invalid_host",
                    "The request Host is not the desktop listener.")
                    .ConfigureAwait(false);
                return;
            }

            var origin = context.Request.Headers.Origin.ToString()
                .TrimEnd('/');
            if (origin.Length == 0
                && string.Equals(
                    context.Request.Headers["Sec-Fetch-Site"].ToString(),
                    "same-origin",
                    StringComparison.OrdinalIgnoreCase))
            {
                origin = security.ApprovedOrigin;
            }
            if (!string.Equals(
                    origin,
                    security.ApprovedOrigin,
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteProblemAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "desktop.invalid_origin",
                    "The request Origin is not approved.")
                    .ConfigureAwait(false);
                return;
            }

            context.Response.Headers["Access-Control-Allow-Origin"] =
                security.ApprovedOrigin;
            context.Response.Headers["Vary"] = "Origin";
            if (HttpMethods.IsOptions(context.Request.Method))
            {
                context.Response.Headers["Access-Control-Allow-Methods"] =
                    "GET, POST, OPTIONS";
                context.Response.Headers["Access-Control-Allow-Headers"] =
                    "Content-Type, X-SourceGraph-Session";
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            var token = context.Request.Headers[SessionHeader].ToString();
            if (!security.MatchesToken(token))
            {
                await WriteProblemAsync(
                    context,
                    StatusCodes.Status401Unauthorized,
                    "desktop.invalid_session",
                    "A valid desktop session token is required.")
                    .ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
        });

    private static Task WriteProblemAsync(
        HttpContext context,
        int status,
        string code,
        string detail)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        return context.Response.WriteAsJsonAsync(
            new ProblemDetailsDto(
                $"https://code-graph-explorer.local/problems/{code}",
                "Desktop request rejected.",
                status,
                detail,
                context.Request.Path,
                code,
                context.TraceIdentifier,
                null,
                null),
            ContractJsonContext.Default.ProblemDetailsDto,
            contentType: "application/problem+json");
    }
}
