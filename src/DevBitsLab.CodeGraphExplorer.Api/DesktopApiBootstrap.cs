using Microsoft.Extensions.FileProviders;

namespace DevBitsLab.CodeGraphExplorer.Api;

public static class DesktopApiBootstrap
{
    public static WebApplication Build(
        string[] args,
        Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(
                0,
                DevBitsLab.CodeGraphExplorer.Contracts
                    .ContractJsonContext.Default);
        });
        builder.Services.AddOpenApi("v1");
        builder.Services.AddDesktopMcp(builder.Configuration);
        builder.Services.AddDesktopSessionSecurity(builder.Configuration);

        var app = builder.Build();
        app.UseDesktopSessionSecurity();
        MapStaticAssets(app, builder.Configuration);
        app.MapOpenApi();
        app.MapDesktopApiV1();
        return app;
    }

    private static void MapStaticAssets(
        WebApplication app,
        IConfiguration configuration)
    {
        var root = configuration["Desktop:Web:StaticRoot"];
        if (string.IsNullOrWhiteSpace(root)
            || !File.Exists(Path.Join(root, "index.html")))
        {
            return;
        }

        var files = new PhysicalFileProvider(Path.GetFullPath(root));
        app.UseDefaultFiles(new DefaultFilesOptions
        {
            FileProvider = files,
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
        });
        app.MapFallback(async context =>
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(
                files.GetFileInfo("index.html"));
        });
    }
}
