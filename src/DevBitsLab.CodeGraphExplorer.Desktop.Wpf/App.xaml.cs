using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace DevBitsLab.CodeGraphExplorer.Desktop.Wpf;

public partial class App : System.Windows.Application
{
    private DesktopHostSession? _session;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var checkWebView = HasArgument(e.Args, "--check-webview2");
        var smokeTest = HasArgument(e.Args, "--smoke-test");
        var mcpSmokeTest = HasArgument(e.Args, "--mcp-smoke-test");
        if (checkWebView)
        {
            try
            {
                _ = CoreWebView2Environment
                    .GetAvailableBrowserVersionString();
                Shutdown(0);
            }
            catch (WebView2RuntimeNotFoundException)
            {
                Shutdown(2);
            }
            return;
        }
        try
        {
            var startupArguments = ResolveStartupArguments(
                e.Args,
                smokeTest || mcpSmokeTest);
            if (startupArguments is null)
            {
                Shutdown(0);
                return;
            }
            _session = await DesktopHostSession.StartAsync(
                startupArguments);
            if (mcpSmokeTest)
            {
                await WaitForLoadedScopeAsync(_session);
            }
            if (smokeTest || mcpSmokeTest)
            {
                await _session.DisposeAsync();
                _session = null;
                Shutdown(0);
                return;
            }

            var window = new MainWindow(_session);
            MainWindow = window;
            window.Show();
            await window.InitializeAsync();
        }
        catch (Exception ex)
        {
            if (smokeTest || mcpSmokeTest)
            {
                if (_session is not null)
                {
                    await _session.DisposeAsync();
                }
                _session = null;
                WriteSmokeDiagnostic(ex);
                Shutdown(1);
                return;
            }
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            window.ShowStartupError(
                "Code Graph Explorer could not start.",
                ex.Message);
        }
    }

    private static void WriteSmokeDiagnostic(Exception exception)
    {
        var path = Environment.GetEnvironmentVariable(
            "Desktop__Diagnostics__SmokeErrorPath");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        try
        {
            File.WriteAllText(
                Path.GetFullPath(path),
                exception.ToString());
        }
        catch
        {
            // A diagnostic write must never replace the original probe failure.
        }
    }

    private static bool HasArgument(
        IReadOnlyList<string> arguments,
        string expected) =>
        arguments.Contains(expected, StringComparer.OrdinalIgnoreCase);

    private static string[]? ResolveStartupArguments(
        IReadOnlyList<string> arguments,
        bool headless)
    {
        if (headless
            || arguments.Contains(
                "--solution",
                StringComparer.OrdinalIgnoreCase))
        {
            return [.. arguments];
        }
        var dialog = new OpenFileDialog
        {
            Title = "Open a solution to explore",
            Filter =
                "Solution files (*.sln;*.slnx)|*.sln;*.slnx|" +
                "All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }
        return [.. arguments, "--solution", dialog.FileName];
    }

    private static async Task WaitForLoadedScopeAsync(
        DesktopHostSession session)
    {
        using var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(90),
        };
        var deadline = DateTimeOffset.UtcNow.AddMinutes(4);
        string? lastStatus = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    new Uri(session.ApiOrigin, "/api/v1/scopes"));
                request.Headers.Host = session.ApiOrigin.Authority;
                request.Headers.Add(
                    "Origin",
                    session.ApiOrigin.GetLeftPart(UriPartial.Authority));
                request.Headers.Add(
                    "X-SourceGraph-Session",
                    session.SessionToken);
                using var response = await client.SendAsync(request);
                lastStatus =
                    $"{(int)response.StatusCode} {response.ReasonPhrase}";
                if (response.IsSuccessStatusCode)
                {
                    await using var content =
                        await response.Content.ReadAsStreamAsync();
                    using var document =
                        await JsonDocument.ParseAsync(content);
                    var scopes = document.RootElement;
                    if (scopes.ValueKind == JsonValueKind.Array
                        && scopes.GetArrayLength() > 0
                        && scopes.EnumerateArray().All(scope =>
                            scope.TryGetProperty(
                                "projectCount",
                                out var count)
                            && count.GetInt32() > 0))
                    {
                        return;
                    }
                    lastStatus = scopes.GetRawText();
                }
            }
            catch (HttpRequestException exception)
            {
                lastStatus = exception.Message;
            }
            catch (TaskCanceledException exception)
            {
                lastStatus = exception.Message;
            }
            await Task.Delay(250);
        }
        throw new TimeoutException(
            "The packaged MCP did not load a project scope within four " +
            $"minutes. Last status: {lastStatus ?? "none"}.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_session is not null)
        {
            _session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        base.OnExit(e);
    }
}
