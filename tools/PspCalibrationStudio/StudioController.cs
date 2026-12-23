using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

internal sealed class StudioController
{
    private const string Home = "https://studio.invalid/";
    private const string Evergreen = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    private bool _zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    private readonly StudioBridge _bridge = new();
    private WebView2? _view;
    private bool _failed;
    private string _runtime = "—";
    public Window MainWindow { get; }

    public StudioController()
    {
        using var resource = Resource("PspCalibrationStudio.UI.MainWindow.xaml");
        MainWindow = (Window)XamlReader.Load(resource);
        MainWindow.Title = _bridge.Title;
        using var png = Resource("PspCalibrationStudio.Assets.app_icon_512.png");
        MainWindow.Icon = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Require<Image>("Icon").Source = MainWindow.Icon;
        Require<TextBlock>("Brand").Text = _bridge.Title + "   v" + CalibrationConstants.StudioVersion;
        Require<Button>("Language").Click += (_, _) => { _zh = !_zh; Localize(); };
        Require<Button>("Exit").Click += (_, _) => MainWindow.Close();
        Require<Button>("Download").Click += (_, _) => TryAction(() => Open(Evergreen));
        Require<Button>("CopyLink").Click += (_, _) => TryAction(() => Clipboard.SetText(Evergreen));
        Require<Button>("Retry").Click += async (_, _) => await StartAsync();
        Require<Button>("Refresh").Click += async (_, _) => await RefreshAsync();
        Require<Expander>("Diagnostics").Expanded += async (_, _) => await RefreshAsync();
        Require<Button>("CopyReport").Click += (_, _) => TryAction(() => Clipboard.SetText(_bridge.Report()));
        MainWindow.Loaded += async (_, _) => await StartAsync();
        MainWindow.Closed += (_, _) => { _bridge.Dispose(); _view?.Dispose(); };
    }

    internal static Stream Resource(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
    internal static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    internal static void OpenRepo(string url) => Open(GitHubReleaseService.ValidateRepoUrl(url).AbsoluteUri);
    private T Require<T>(string name) where T : class => MainWindow.FindName(name) as T ?? throw new InvalidOperationException(name);
    private string L(string en, string zh) => _zh ? zh : en;
    private void TryAction(Action action)
    {
        try { action(); }
        catch (Exception) { Require<TextBlock>("Detail").Text = L("Please use the link below.", "请使用下方链接。"); }
    }

    private void Localize()
    {
        Require<Button>("Language").Content = L("中", "EN");
        Require<TextBlock>("Heading").Text = _failed ? L("WebView2 could not start", "无法启动 WebView2") : L("Opening Studio…", "正在启动 Studio…");
        Require<TextBlock>("Detail").Text = _failed
            ? L("Studio requires the Microsoft Edge WebView2 Runtime. Install or repair it with Microsoft’s Evergreen Bootstrapper, then retry.",
                "Studio 需要 Microsoft Edge WebView2 运行时。请使用 Microsoft Evergreen 引导程序安装或修复后重试。") : "";
        Require<StackPanel>("Actions").Visibility = _failed ? Visibility.Visible : Visibility.Collapsed;
        Require<Button>("Download").Content = L("Get WebView2", "下载 WebView2");
        Require<Button>("CopyLink").Content = L("Copy link", "复制链接");
        Require<Button>("Retry").Content = L("Retry", "重试");
        Require<Button>("Exit").Content = L("Exit", "退出");
        Require<TextBlock>("Link").Text = _failed ? Evergreen : "";
        Require<Expander>("Diagnostics").Header = L("Local diagnostics", "本机诊断");
        Require<TextBlock>("SystemLabel").Text = L("Platform", "系统");
        Require<TextBlock>("SystemValue").Text = "Windows " + RuntimeInformation.OSArchitecture;
        Require<TextBlock>("FrameworkLabel").Text = L("Bundled runtime", "内置运行时");
        Require<TextBlock>("FrameworkValue").Text = RuntimeInformation.FrameworkDescription;
        Require<TextBlock>("EngineLabel").Text = "Microsoft Edge WebView2";
        Require<TextBlock>("EngineValue").Text = _runtime;
        Require<TextBlock>("HostLabel").Text = "VRCFaceTracking";
        Require<TextBlock>("ModuleLabel").Text = L("Tracking module", "追踪模块");
        Require<TextBlock>("StorageLabel").Text = L("Storage", "数据目录");
        Require<TextBlock>("ConfigLabel").Text = L("Live config", "实时配置");
        Require<TextBlock>("ConnectLabel").Text = "PICO Connect";
        Require<TextBlock>("BackupLabel").Text = L("Module backup", "模块备份");
        Require<Button>("Refresh").Content = L("Refresh", "刷新");
        Require<Button>("CopyReport").Content = L("Copy report", "复制报告");
        Require<TextBlock>("Privacy").Text = L("No paths, account names or addresses are copied.", "报告不含路径、账户或地址。");
        if (_bridge.Health != null) RenderHealth(_bridge.Health);
    }

    private void RenderHealth(HealthSnapshot status)
    {
        string Yes(bool ok) => ok ? L("Ready", "可用") : L("Check required", "待检查");
        Require<TextBlock>("HostValue").Text = status.Host.Version ?? status.Host.Tfm ?? "—";
        Require<TextBlock>("ModuleValue").Text = status.Module?.Version ?? "—";
        Require<TextBlock>("StorageValue").Text = status.Msix ? "MSIX" : "%APPDATA%";
        Require<TextBlock>("ConfigValue").Text = Yes(status.Config == "ready");
        Require<TextBlock>("ConnectValue").Text = Yes(status.Connect.Count > 0 && status.Connect.All(c => c.Ready));
        Require<TextBlock>("BackupValue").Text = Yes(status.CanRollback);
    }

    private async Task RefreshAsync()
    {
        try { RenderHealth(await _bridge.RefreshAsync()); }
        catch (Exception) { Require<TextBlock>("Privacy").Text = L("Diagnostics unavailable", "无法读取本机诊断"); }
    }

    private async Task StartAsync()
    {
        try
        {
            _failed = false;
            Localize();
            var host = Require<Grid>("WebHost");
            try
            {
                _runtime = CoreWebView2Environment.GetAvailableBrowserVersionString();
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PspCalibrationStudio", "WebView2"));
                var view = _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(16, 17, 20) };
                view.Margin = new Thickness(3);
                host.Children.Add(view);
                await view.EnsureCoreWebView2Async(env);
                view.AllowExternalDrop = false;
                var web = view.CoreWebView2;
                web.Settings.AreDevToolsEnabled = web.Settings.AreDefaultContextMenusEnabled = web.Settings.IsZoomControlEnabled = false;
                web.Settings.AreBrowserAcceleratorKeysEnabled = web.Settings.AreHostObjectsAllowed = false;
                web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Home;
                web.NewWindowRequested += (_, e) => e.Handled = true;
                web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                web.WebResourceRequested += (_, e) =>
                {
                    var asset = e.Request.Uri switch
                    {
                        Home => ("Studio.index.html", "text/html; charset=utf-8"),
                        Home + "icon.png" => ("PspCalibrationStudio.Assets.app_icon_512.png", "image/png"),
                        _ => ("", "")
                    };
                    e.Response = asset.Item1.Length == 0 ? env.CreateWebResourceResponse(null, 404, "Missing", "") :
                        env.CreateWebResourceResponse(Resource(asset.Item1), 200, "OK", "Content-Type: " + asset.Item2 +
                        "\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; frame-ancestors 'none'");
                };
                web.WebMessageReceived += (_, e) =>
                {
                    if (e.Source != Home) return;
                    // File selection and caption dragging can start nested Windows message loops.
                    // Leave WebView2's callback before dispatching either command.
                    var message = e.WebMessageAsJson;
                    MainWindow.Dispatcher.InvokeAsync(() => _bridge.Receive(message));
                };
                Require<Border>("Fallback").Visibility = Visibility.Collapsed;
                MainWindow.WindowStyle = WindowStyle.None;
                WindowChrome.SetWindowChrome(MainWindow, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(5),
                    GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0) });
                _bridge.Attach(MainWindow, web);
                web.Navigate(Home);
            }
            catch (Exception)
            {
                host.Children.Clear();
                _view?.Dispose();
                _view = null;
                _failed = true;
                Require<Border>("Fallback").Visibility = Visibility.Visible;
                Localize();
            }
        }
        catch (Exception ex)
        {
            Program.ReportAndShowCrash(ex, "window-loaded");
            Environment.ExitCode = 1;
            Application.Current?.Shutdown(1);
        }
    }
}
