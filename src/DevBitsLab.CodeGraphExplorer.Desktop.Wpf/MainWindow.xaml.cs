using System.Windows;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace DevBitsLab.CodeGraphExplorer.Desktop.Wpf;

public partial class MainWindow : Window
{
    private readonly DesktopHostSession? _session;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(DesktopHostSession session) : this()
    {
        _session = session;
    }

    public async Task InitializeAsync()
    {
        if (_session is null)
        {
            throw new InvalidOperationException(
                "The desktop Host session is unavailable.");
        }
        try
        {
            await Browser.EnsureCoreWebView2Async();
            Browser.CoreWebView2.Settings.AreDevToolsEnabled =
                Environment.GetEnvironmentVariable(
                    "CODE_GRAPH_EXPLORER_DEV_ORIGIN") is not null;
            Browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled =
                false;
            Browser.CoreWebView2.NavigationStarting += OnNavigationStarting;
            Browser.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            Browser.Source = _session.NavigationUri;
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            ShowStartupError(
                "Microsoft Edge WebView2 Runtime is required.",
                $"{ex.Message} Install the Evergreen WebView2 Runtime and restart the application.");
        }
        catch (Exception ex)
        {
            ShowStartupError(
                "The desktop view could not be loaded.",
                ex.Message);
        }
    }

    public void ShowStartupError(string title, string detail)
    {
        ErrorTitle.Text = title;
        ErrorDetail.Text = detail;
        ErrorPanel.Visibility = Visibility.Visible;
        Browser.Visibility = Visibility.Collapsed;
    }

    private void OnNavigationStarting(
        object? sender,
        CoreWebView2NavigationStartingEventArgs e)
    {
        if (_session is null
            || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var target)
            || !SameOrigin(target, _session.NavigationUri))
        {
            e.Cancel = true;
        }
    }

    private async void OnWebMessageReceived(
        object? sender,
        CoreWebView2WebMessageReceivedEventArgs e)
    {
        var message = e.TryGetWebMessageAsString();
        if (message == "desktop.handshake")
        {
            Browser.CoreWebView2.PostWebMessageAsJson(
                """
                {"type":"desktop.handshake","version":"1","theme":"dark"}
                """);
            return;
        }
        if (_session is null)
        {
            return;
        }
        var response = await _session.HandleBridgeMessageAsync(message);
        Browser.CoreWebView2.PostWebMessageAsJson(
            JsonSerializer.Serialize(
                response,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase)
        && left.Host.Equals(right.Host, StringComparison.OrdinalIgnoreCase)
        && left.Port == right.Port;
}
