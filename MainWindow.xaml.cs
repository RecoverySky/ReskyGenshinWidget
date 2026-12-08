using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using ReskyGenshinWidget.Models;
using ReskyGenshinWidget.Services;
using ReskyGenshinWidget.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace ReskyGenshinWidget;

public sealed partial class MainWindow : Window
{
    private const int SwShowNoActivate = 4;

    private bool _isDragging;
    private bool _dragMoved;
    private PointInt32 _dragStartWindow;
    private NativePoint _dragStartCursor;
    private DispatcherQueueTimer? _dragTimer;
    private const int DwmwaUseImmersiveDarkMode = 20;

    private static readonly int[] RefreshMinutesOptions = { 30, 60, 1440, 0 };

    private readonly GenshinApiClient _api = new();
    private readonly SettingsStore _store = new();
    private readonly DispatcherQueueTimer _ticker;
    private readonly DispatcherQueueTimer _qrTimer;
    private readonly DispatcherQueueTimer _desktopKeeper;
    private WidgetSettings _settings = new();
    private AppWindow? _appWindow;
    private MiHoYoQrLoginService? _qrLogin;
    private CancellationTokenSource? _qrCts;
    private string? _qrTicket;
    private DateTimeOffset _qrStartedAt;
    private DateTimeOffset _nextRefreshAt = DateTimeOffset.MaxValue;
    private DateTimeOffset _riskCooldownUntil = DateTimeOffset.MinValue;
    private bool _hasRealData;
    private bool _demoMode;
    private bool _loading;
    private bool _qrBusy;
    private bool _initialLoadDone;
    private TaskCompletionSource<GeetestResult?>? _captchaTcs;
    private bool _captchaBusy;
    private bool _appearanceSync;
    private bool _glassColorSync;
    private string _appearanceSnapshotMode = "liquid";
    private string _appearanceSnapshotTint = "#12000000";
    private double _appearanceSnapshotOpacity = 0.82;
    private List<string> _componentSnapshotOrder = new();
    private List<string> _componentSnapshotHidden = new();
    private double _componentsHeight = 300;

    public MainWindow()
    {
        InitializeComponent();

        _settings = _store.Load();
        if (!string.IsNullOrWhiteSpace(DeviceFingerprintService.DeviceId)
            && !string.Equals(_settings.DeviceId, DeviceFingerprintService.DeviceId, StringComparison.Ordinal))
        {
            // 设备号必须与生成 device_fp 时使用的 device_id 完全一致，否则会被风控判为异常。
            _settings.DeviceId = DeviceFingerprintService.DeviceId;
            _store.TrySave(_settings, out _);
        }
        StartupService.Apply(_settings.StartWithWindows);
        _componentSnapshotOrder = new List<string>(_settings.ComponentOrder);
        _componentSnapshotHidden = new List<string>(_settings.HiddenComponents);
        _appWindow = GetAppWindowForCurrentWindow();
        ConfigureWindow();
        ApplyComponentLayout();
        ApplyAppearance();

        _ticker = DispatcherQueue.CreateTimer();
        _ticker.Interval = TimeSpan.FromSeconds(1);
        _ticker.Tick += Ticker_Tick;
        _ticker.Start();

        _qrTimer = DispatcherQueue.CreateTimer();
        _qrTimer.Interval = TimeSpan.FromSeconds(1.5);
        _qrTimer.Tick += QrTimer_Tick;

        _desktopKeeper = DispatcherQueue.CreateTimer();
        _desktopKeeper.Interval = TimeSpan.FromMilliseconds(500);
        _desktopKeeper.Tick += DesktopKeeper_Tick;
        _desktopKeeper.Start();

        _dragTimer = DispatcherQueue.CreateTimer();
        _dragTimer.Interval = TimeSpan.FromMilliseconds(16);
        _dragTimer.Tick += (_, _) => UpdateDrag();

        Closed += MainWindow_Closed;
        Activated += MainWindow_Activated;
        RootGrid.Loaded += MainWindow_Loaded;

        ViewModel.SetRefreshMinutes(_settings.RefreshMinutes);
        if (_settings.IsConfigured)
        {
            ViewModel.SetAccount(_settings.Nickname, _settings.Uid, _settings.Server);
            ViewModel.ShowLoadingState();
        }
        else
        {
            ShowDemo();
        }
    }

    public WidgetViewModel ViewModel { get; } = new();

    public IReadOnlyList<ServerOption> Servers { get; } = ServerCatalog.Options;

    public IReadOnlyList<string> RefreshOptions { get; } = new[]
    {
        "30 分钟", "1 小时", "1 天", "不刷新",
    };

    public IReadOnlyList<string> AppearanceOptions { get; } = new[]
    {
        "液态玻璃", "高斯模糊",
    };

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialLoadDone)
        {
            return;
        }

        _initialLoadDone = true;
        ApplyAppearance();
        ApplyWindowLayer();
        ScheduleAutoSize();
        await Task.Delay(120);
        ScheduleAutoSize();
        if (_settings.IsConfigured)
        {
            await RefreshAsync(silent: false);
        }
    }

    private async void Ticker_Tick(DispatcherQueueTimer sender, object args)
    {
        ViewModel.Tick(DateTimeOffset.Now);
        if (!_demoMode
            && _settings.IsConfigured
            && !_loading
            && DateTimeOffset.Now >= _nextRefreshAt)
        {
            await RefreshAsync(silent: true);
        }
    }

    private async Task RefreshAsync(bool silent, bool allowCaptcha = false)
    {
        if (_loading)
        {
            return;
        }

        if (!_settings.IsConfigured)
        {
            ShowDemo();
            OpenSettings();
            return;
        }

        if (DateTimeOffset.Now < _riskCooldownUntil && !allowCaptcha)
        {
            if (!_hasRealData)
            {
                ShowDemo();
            }

            ViewModel.SetError($"米游社风控冷却中，请在 {_riskCooldownUntil:HH:mm} 后再试。请勿反复刷新。");
            _nextRefreshAt = _riskCooldownUntil;
            return;
        }

        if (allowCaptcha)
        {
            _riskCooldownUntil = DateTimeOffset.MinValue;
        }

        _loading = true;
        ViewModel.IsLoading = true;
        if (!silent)
        {
            ViewModel.SetError(null);
        }

        try
        {
            var cookie = _store.GetCookie(_settings);
            if (string.IsNullOrWhiteSpace(cookie))
            {
                _settings.CookieEncrypted = string.Empty;
                ShowDemo();
                ViewModel.SetError("Cookie 已失效，请重新设置");
                return;
            }

            var note = await FetchNoteWithCaptchaAsync(cookie, allowCaptcha: true);

            ViewModel.SetAccount(_settings.Nickname, _settings.Uid, _settings.Server);
            ViewModel.Apply(note, DateTimeOffset.Now);
            ApplyComponentLayout();
            _hasRealData = true;
            _demoMode = false;
            ScheduleNextRefresh();
        }
        catch (Exception ex)
        {
            if (!_hasRealData)
            {
                ShowDemo();
            }

            ViewModel.SetError(FriendlyError(ex));
            try
            {
                var logDir = Path.Combine(AppContext.BaseDirectory, "data");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "refresh.log"),
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} configured={_settings.IsConfigured} " +
                    $"uid={_settings.Uid} server={_settings.Server} " +
                    $"type={ex.GetType().Name} retcode={(ex as GenshinApiException)?.Retcode} msg={ex.Message}\n");
            }
            catch
            {
                // 诊断日志失败不影响主流程。
            }
            _nextRefreshAt = ex is GenshinApiException risk && IsCaptchaRetcode(risk.Retcode) && _riskCooldownUntil > DateTimeOffset.Now
                ? _riskCooldownUntil
                : _settings.RefreshMinutes > 0
                    ? DateTimeOffset.Now.AddMinutes(_settings.RefreshMinutes)
                    : DateTimeOffset.MaxValue;
        }
        finally
        {
            _loading = false;
            ViewModel.IsLoading = false;
        }
    }

    private void ScheduleNextRefresh()
    {
        _nextRefreshAt = _settings.RefreshMinutes > 0
            ? DateTimeOffset.Now.AddMinutes(_settings.RefreshMinutes)
            : DateTimeOffset.MaxValue;
    }

    private static void LogCaptcha(string message)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "captcha-debug.log"),
                $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private async Task<DailyNote> FetchNoteWithCaptchaAsync(string cookie, string? uid = null, string? server = null, bool allowCaptcha = false)
    {
        uid = string.IsNullOrWhiteSpace(uid) ? _settings.Uid : uid;
        server = string.IsNullOrWhiteSpace(server) ? _settings.Server : server;
        try
        {
            return await _api.GetDailyNoteAsync(
                cookie,
                uid,
                server,
                _settings.DeviceId);
        }
        catch (GenshinApiException ex) when (IsCaptchaRetcode(ex.Retcode))
        {
            if (!allowCaptcha)
            {
                _riskCooldownUntil = DateTimeOffset.Now.AddMinutes(30);
                _nextRefreshAt = _riskCooldownUntil;
                throw new GenshinApiException(
                    ex.Retcode,
                    $"米游社触发了安全验证，已暂停自动刷新到 {_riskCooldownUntil:HH:mm}。请勿反复尝试。");
            }

            _riskCooldownUntil = DateTimeOffset.Now.AddMinutes(30);
            var challenge = await _api.CreateVerificationAsync(cookie, _settings.DeviceId);
            var retryCookie = challenge.Cookie ?? cookie;
            _store.SetCookie(_settings, retryCookie);
            var solved = await ShowCaptchaAsync(challenge);
            if (solved is null)
            {
                throw new GenshinApiException(5003, "已取消安全验证");
            }

            // 先提交 Geetest 结果换取记录接口的验证状态；直接拿 challenge 去请求
            // dailyNote 可能消耗掉一次性验证码，导致后续 verifyVerification 返回 10306。
            try
            {
                LogCaptcha("verify begin");
                var verified = await _api.VerifyVerificationAsync(
                    challenge,
                    solved,
                    _settings.DeviceId).WaitAsync(TimeSpan.FromSeconds(15));
                LogCaptcha($"verify end challenge={(string.IsNullOrWhiteSpace(verified.Challenge) ? "null" : "yes")}");
                retryCookie = verified.Cookie;
                _store.SetCookie(_settings, retryCookie);

                try
                {
                    LogCaptcha("daily retry begin");
                    var note = await _api.GetDailyNoteAsync(
                        retryCookie,
                        uid,
                        server,
                        _settings.DeviceId);
                    LogCaptcha($"daily retry ok resin={note.CurrentResin}");
                    _riskCooldownUntil = DateTimeOffset.MinValue;
                    return note;
                }
                catch (GenshinApiException verifiedError) when (IsCaptchaRetcode(verifiedError.Retcode) && !string.IsNullOrWhiteSpace(verified.Challenge))
                {
                    return await _api.GetDailyNoteAsync(
                        retryCookie,
                        uid,
                        server,
                        _settings.DeviceId,
                        verification: new GeetestResult(verified.Challenge, string.Empty, string.Empty));
                }
            }
            catch (GenshinApiException retryError)
            {
                LogCaptcha($"retry failed retcode={retryError.Retcode} message={retryError.Message}");
                throw;
            }
        }
    }

    /// <summary>
    /// 在 WebView2 中加载 Geetest v3；页面验证成功后通过 postMessage 回传
    /// geetest_challenge / geetest_validate / geetest_seccode。
    /// </summary>
    private async Task<GeetestResult?> ShowCaptchaAsync(GeetestChallenge challenge)
    {
        if (_captchaBusy || _captchaTcs is not null)
        {
            return null;
        }

        _captchaBusy = true;
        _captchaTcs = new TaskCompletionSource<GeetestResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wasOnDesktop = SettingsOverlay.Visibility != Visibility.Visible
            && QrOverlay.Visibility != Visibility.Visible;
        if (wasOnDesktop)
        {
            RaiseAboveDesktop();
        }
        ExpandForCaptcha();
        CaptchaStatusText.Text = "正在加载安全验证…";
        CaptchaOverlay.Visibility = Visibility.Visible;

        void OnMessage(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
        {
            try
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(AppContext.BaseDirectory, "captcha-debug.log"),
                        $"{DateTime.Now:HH:mm:ss} webmessage {args.WebMessageAsJson}{Environment.NewLine}");
                }
                catch
                {
                }

                var text = args.TryGetWebMessageAsString();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                if (root.TryGetProperty("type", out var type) && type.GetString() == "ready")
                {
                    CaptchaStatusText.Text = "请按提示完成验证";
                    return;
                }

                var challengeToken = root.GetProperty("geetest_challenge").GetString();
                var validate = root.GetProperty("geetest_validate").GetString();
                var seccode = root.GetProperty("geetest_seccode").GetString();
                if (string.IsNullOrWhiteSpace(challengeToken) ||
                    string.IsNullOrWhiteSpace(validate) ||
                    string.IsNullOrWhiteSpace(seccode))
                {
                    CaptchaStatusText.Text = "验证结果不完整，请重新完成拼图。";
                    return;
                }

                _captchaTcs?.TrySetResult(new GeetestResult(challengeToken, validate, seccode));
            }
            catch (Exception)
            {
                CaptchaStatusText.Text = "验证结果解析失败，请重新完成拼图。";
            }
        }

        try
        {
            await CaptchaWebView.EnsureCoreWebView2Async();
            var core = CaptchaWebView.CoreWebView2;
            if (core is null)
            {
                CaptchaStatusText.Text = "WebView2 初始化失败。请安装 Microsoft Edge WebView2 Runtime 后重试。";
                await Task.Delay(2200);
                return null;
            }

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            var debugLog = Path.Combine(AppContext.BaseDirectory, "captcha-debug.log");
            void Log(string message)
            {
                try
                {
                    File.AppendAllText(debugLog, $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
                }
                catch
                {
                }
            }
            core.NavigationCompleted += (_, args) => Log($"nav success={args.IsSuccess} error={args.WebErrorStatus} source={core.Source}");
            core.WebResourceResponseReceived += (_, args) =>
            {
                if (args.Response.StatusCode >= 400)
                {
                    Log($"http {args.Response.StatusCode} {args.Request.Uri}");
                }
            };
            Log("captcha page start");
            core.WebMessageReceived += OnMessage;
            try
            {
                // NavigateToString 的源是 about:blank，Geetest 会拒绝初始化；
                // 用虚拟 HTTPS 主机映射本地文件，给验证页一个正常的安全源。
                var captchaDirectory = Path.Combine(AppContext.BaseDirectory, "captcha");
                Directory.CreateDirectory(captchaDirectory);
                var captchaFile = Path.Combine(captchaDirectory, "index.html");
                await File.WriteAllTextAsync(captchaFile, BuildCaptchaHtml(challenge));
                core.SetVirtualHostNameToFolderMapping(
                    "genshin-widget.local",
                    captchaDirectory,
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                core.Navigate("https://genshin-widget.local/index.html");
                _ = ProbeCaptchaAsync(core, Log);
                var result = await _captchaTcs.Task;
                if (result is null)
                {
                    CaptchaStatusText.Text = "已取消安全验证。";
                }

                return result;
            }
            finally
            {
                core.WebMessageReceived -= OnMessage;
            }
        }
        catch (Exception ex)
        {
            CaptchaStatusText.Text = "加载安全验证失败：" + ex.Message;
            await Task.Delay(2200);
            return null;
        }
        finally
        {
            CaptchaOverlay.Visibility = Visibility.Collapsed;
            RestoreAfterCaptcha();
            if (wasOnDesktop)
            {
                ApplyWindowLayer();
            }
            _captchaTcs = null;
            _captchaBusy = false;
        }
    }

    private RectInt32? _captchaRestoreBounds;

    private void ExpandForCaptcha()
    {
        if (_captchaRestoreBounds is not null || _appWindow is null)
        {
            return;
        }

        var scale = GetWindowScale();
        var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var restore = _appWindow.Position;
        var oldSize = _appWindow.Size;
        _captchaRestoreBounds = new RectInt32(restore.X, restore.Y, oldSize.Width, oldSize.Height);

        var width = Math.Min((int)(430 * scale), area.Width);
        var height = Math.Min((int)(760 * scale), area.Height);
        var x = Math.Clamp(restore.X + oldSize.Width - width, area.X, area.X + area.Width - width);
        var y = Math.Clamp(restore.Y, area.Y, area.Y + area.Height - height);
        _appWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private void RestoreAfterCaptcha()
    {
        if (_captchaRestoreBounds is not RectInt32 bounds || _appWindow is null)
        {
            return;
        }

        _appWindow.MoveAndResize(bounds);
        _captchaRestoreBounds = null;
    }

    private void CaptchaCloseButton_Click(object sender, RoutedEventArgs e)
    {
        _captchaTcs?.TrySetResult(null);
        CaptchaOverlay.Visibility = Visibility.Collapsed;
    }

    private static string BuildCaptchaHtml(GeetestChallenge challenge)
    {
        var gtJson = JsonSerializer.Serialize(challenge.Gt);
        var challengeJson = JsonSerializer.Serialize(challenge.Challenge);
        return $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<style>
  html, body { margin: 0; padding: 0; background: #0F1624; color: #C8D3E8; }
  body { font-family: "Microsoft YaHei UI", sans-serif; display: flex; align-items: center; justify-content: center; min-height: 400px; }
  #captcha { width: 100%; padding: 4px 0; }
  #hint { margin-top: 12px; text-align: center; font-size: 11px; color: #8B97AD; }
</style>
</head>
<body>
<div style="width:100%">
  <div id="captcha"></div>
  <div id="hint">拖动滑块完成拼图，验证通过后会自动继续</div>
</div>
<script src="https://static.geetest.com/static/js/gt.0.5.0.js"></script>
<script>
  (function () {
    const gt = {{gtJson}};
    const challenge = {{challengeJson}};
    const hint = document.getElementById('hint');
    if (typeof initGeetest !== 'function') {
      hint.textContent = '验证脚本加载失败，请检查网络后重试';
      return;
    }
    hint.textContent = '正在加载验证组件…';
    initGeetest({
      gt: gt,
      challenge: challenge,
      offline: false,
      new_captcha: 1,
      api_server: 'api.geetest.com',
      https: true,
      product: 'bind',
      lang: 'zh-cn'
    }, function (captcha) {
      if (typeof captcha.onReady === 'function') {
        captcha.onReady(function () {
          hint.textContent = '请按提示完成验证';
          window.chrome.webview.postMessage(JSON.stringify({ type: 'ready' }));
          captcha.verify();
        });
      } else {
        captcha.verify();
      }
      captcha.onSuccess(function () {
        const result = captcha.getValidate();
        if (!result) {
          hint.textContent = '未取得验证结果，请重试';
          return;
        }
        hint.textContent = '验证成功，正在读取便笺…';
        window.chrome.webview.postMessage(JSON.stringify(result));
      });
      captcha.onError(function () {
        hint.textContent = '验证出错，请关闭后重试';
      });
    });
  })();
</script>
</body>
</html>
""";
    }

    private static async Task ProbeCaptchaAsync(
        Microsoft.Web.WebView2.Core.CoreWebView2 core,
        Action<string> log)
    {
        await Task.Delay(3500);
        try
        {
            var probe = await core.ExecuteScriptAsync(
                "JSON.stringify({hint:document.getElementById('hint')?.textContent," +
                "imgs:[...document.images].map(i=>({src:i.src,complete:i.complete,w:i.naturalWidth}))," +
                "scripts:[...document.scripts].map(s=>s.src)})");
            log("probe " + probe);
        }
        catch (Exception ex)
        {
            log("probe failed " + ex.Message);
        }
    }

    private void ShowDemo()
    {
        _demoMode = true;
        _nextRefreshAt = DateTimeOffset.MaxValue;
        ViewModel.LoadDemo();
        ViewModel.SetRefreshMinutes(_settings.RefreshMinutes);
        ApplyComponentLayout();
    }

    private static bool IsCaptchaRetcode(int retcode) => retcode is 5003 or 1034;

    private static string FriendlyError(Exception ex) => ex switch
    {
        GenshinApiException risk when IsCaptchaRetcode(risk.Retcode) => string.IsNullOrWhiteSpace(risk.Message)
            ? "米游社触发了安全验证，请完成拼图验证后重试。"
            : risk.Message,
        GenshinApiException api => api.Message,
        TaskCanceledException => "请求超时，请检查网络后重试",
        HttpRequestException => "无法连接米游社，请检查网络或代理",
        _ => string.IsNullOrWhiteSpace(ex.Message) ? "同步失败，请稍后重试" : ex.Message,
    };

    private void ConfigureWindow()
    {
        if (_appWindow is null)
        {
            return;
        }

        _appWindow.Title = "原神实时便笺";
        var scale = GetWindowScale();
        _appWindow.Resize(new SizeInt32(
            (int)Math.Round(360 * scale),
            (int)Math.Round(520 * scale)));

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = true;
            presenter.IsAlwaysOnTop = false;
        }

        ApplyDarkTitleBar();
        RestoreWindowPosition();
        ApplyWindowLayer();
    }

    private void ApplyAppearance()
    {
        if (GlassLayer is null)
        {
            return;
        }

        var liquid = !string.Equals(_settings.BackdropMode, "blur", StringComparison.OrdinalIgnoreCase);
        var opacity = Math.Clamp(_settings.BackdropOpacity, 0.1, 0.92);
        var tint = ParseGlassTint(_settings.GlassTint);
        LiquidHighlights.Visibility = liquid ? Visibility.Visible : Visibility.Collapsed;

        GlassLayer.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        GlassLayer.Opacity = 1;
        var alpha = (byte)Math.Clamp((int)Math.Round(tint.A * opacity), 0, 255);
        GlassScrim.Background = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
        GlassScrim.Opacity = 1;
        TrySetBackdrop(liquid, opacity);
    }

    private void ApplyComponentLayout()
    {
        if (ComponentsPanel is null)
        {
            return;
        }

        var hidden = new HashSet<string>(_settings.HiddenComponents, StringComparer.Ordinal);
        ComponentsPanel.Children.Clear();
        ComponentsPanel.RowDefinitions.Clear();

        var row = 0;
        var col = 0;
        var rowHeights = new List<double>();
        foreach (var key in _settings.ComponentOrder)
        {
            var element = key switch
            {
                WidgetComponents.Resin => ResinCard,
                WidgetComponents.Commissions => CommissionsCard,
                WidgetComponents.Weekly => WeeklyCard,
                WidgetComponents.Expeditions => ExpeditionsCard,
                WidgetComponents.HomeCoin => HomeCoinCard,
                WidgetComponents.Transformer => TransformerCard,
                _ => null,
            };

            if (element is null || hidden.Contains(key))
            {
                continue;
            }

            element.Visibility = Visibility.Visible;
            var isWide = key is WidgetComponents.Resin or WidgetComponents.Expeditions;
            if (isWide)
            {
                if (col != 0)
                {
                    row++;
                    col = 0;
                }

                if (rowHeights.Count <= row)
                {
                    rowHeights.Add(0);
                    ComponentsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }

                Grid.SetRow(element, row);
                Grid.SetColumn(element, 0);
                Grid.SetColumnSpan(element, 2);
                rowHeights[row] = key == WidgetComponents.Resin
                    ? 104
                    : 30 + Math.Max(1, ViewModel.Expeditions.Count) * 22;
                ComponentsPanel.Children.Add(element);
                row++;
                col = 0;
                continue;
            }

            if (rowHeights.Count <= row)
            {
                rowHeights.Add(0);
                ComponentsPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Grid.SetRow(element, row);
            Grid.SetColumn(element, col);
            Grid.SetColumnSpan(element, 1);
            rowHeights[row] = Math.Max(rowHeights[row], 32);
            ComponentsPanel.Children.Add(element);
            if (col == 0)
            {
                col = 1;
            }
            else
            {
                row++;
                col = 0;
            }
        }

        _componentsHeight = rowHeights.Sum() + Math.Max(0, rowHeights.Count - 1) * 6;
        ScheduleAutoSize();
    }

    private void ScheduleAutoSize()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, AutoSizeWindow);
    }

    private void AutoSizeWindow()
    {
        if (_appWindow is null || MainScroll is null || SettingsOverlay is null
            || SettingsOverlay.Visibility == Visibility.Visible)
        {
            return;
        }

        var content = _componentsHeight + 18;
        if (DemoBanner.Visibility == Visibility.Visible)
        {
            content += DemoBanner.ActualHeight + 6;
        }

        if (ErrorBanner.Visibility == Visibility.Visible)
        {
            content += ErrorBanner.ActualHeight + 6;
        }

        var chrome = 64;
        var desired = Math.Clamp(chrome + content, 220, 560);
        var targetHeight = (int)Math.Round(desired * GetWindowScale());
        if (Math.Abs(_appWindow.Size.Height - targetHeight) <= 8)
        {
            return;
        }

        _appWindow.Resize(new SizeInt32(_appWindow.Size.Width, targetHeight));
    }

    private void RebuildComponentSettings()
    {
        if (ComponentSettingsPanel is null)
        {
            return;
        }

        ComponentSettingsPanel.Children.Clear();
        var hidden = new HashSet<string>(_settings.HiddenComponents, StringComparer.Ordinal);
        for (var i = 0; i < _settings.ComponentOrder.Count; i++)
        {
            var key = _settings.ComponentOrder[i];
            var row = new Grid
            {
                Height = 30,
                ColumnSpacing = 4,
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var check = new CheckBox
            {
                Content = WidgetComponents.DisplayName(key),
                IsChecked = !hidden.Contains(key),
                MinWidth = 0,
                Height = 28,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = key,
            };
            check.Checked += ComponentVisibility_Changed;
            check.Unchecked += ComponentVisibility_Changed;

            var movePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var up = new Button
            {
                Content = "↑",
                Width = 27,
                Height = 25,
                Padding = new Thickness(0),
                FontSize = 11,
                IsEnabled = i > 0,
                Tag = key,
            };
            up.Click += ComponentMoveUp_Click;
            ToolTipService.SetToolTip(up, "上移");

            var down = new Button
            {
                Content = "↓",
                Width = 27,
                Height = 25,
                Padding = new Thickness(0),
                FontSize = 11,
                IsEnabled = i < _settings.ComponentOrder.Count - 1,
                Tag = key,
            };
            down.Click += ComponentMoveDown_Click;
            ToolTipService.SetToolTip(down, "下移");

            movePanel.Children.Add(up);
            movePanel.Children.Add(down);
            Grid.SetColumn(movePanel, 1);
            row.Children.Add(check);
            row.Children.Add(movePanel);
            ComponentSettingsPanel.Children.Add(row);
        }
    }

    private void ComponentVisibility_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string key } check)
        {
            return;
        }

        var hidden = new HashSet<string>(_settings.HiddenComponents, StringComparer.Ordinal);
        if (check.IsChecked == true)
        {
            hidden.Remove(key);
        }
        else
        {
            hidden.Add(key);
        }

        _settings.HiddenComponents = hidden.ToList();
        ApplyComponentLayout();
    }

    private void ComponentMoveUp_Click(object sender, RoutedEventArgs e) => MoveComponent(sender, -1);

    private void ComponentMoveDown_Click(object sender, RoutedEventArgs e) => MoveComponent(sender, 1);

    private void MoveComponent(object sender, int delta)
    {
        if (sender is not Button { Tag: string key })
        {
            return;
        }

        var index = _settings.ComponentOrder.IndexOf(key);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _settings.ComponentOrder.Count)
        {
            return;
        }

        (_settings.ComponentOrder[index], _settings.ComponentOrder[target]) =
            (_settings.ComponentOrder[target], _settings.ComponentOrder[index]);
        ApplyComponentLayout();
        RebuildComponentSettings();
    }

    private static Color ParseGlassTint(string? value)
    {
        var hex = (value ?? string.Empty).Trim().TrimStart('#');
        if (hex.Length == 6)
        {
            hex = "FF" + hex;
        }

        if (hex.Length != 8 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var argb))
        {
            return Color.FromArgb(0x12, 0, 0, 0);
        }

        return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    private static string ToHex(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private void UpdateGlassColorUi()
    {
        if (GlassColorPicker is null)
        {
            return;
        }

        var tint = ParseGlassTint(_settings.GlassTint);
        _glassColorSync = true;
        try
        {
            GlassColorPicker.Color = tint;
            GlassColorSwatch.Background = new SolidColorBrush(Color.FromArgb(255, tint.R, tint.G, tint.B));
            GlassColorValueText.Text = ToHex(tint);
            GlassColorLabel.Text = tint.A == 0
                ? "全透明"
                : $"#{tint.R:X2}{tint.G:X2}{tint.B:X2} · {Math.Round(tint.A / 255.0 * 100)}%";
        }
        finally
        {
            _glassColorSync = false;
        }
    }

    private void GlassColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_glassColorSync)
        {
            return;
        }

        _settings.GlassTint = ToHex(sender.Color);
        UpdateGlassColorUi();
        ApplyAppearance();
    }

    private void TrySetBackdrop(bool liquid, double opacity)
    {
        SystemBackdrop ??= new TransparentBackdrop();
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var alpha = (byte)Math.Clamp((int)Math.Round(opacity * 150), 8, 220);
            DesktopWindowService.TryEnableBlur(hwnd, alpha, liquid);
        }
        catch
        {
            // 透明效果失败不影响布局与数据。
        }
    }

    private void AppearanceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_appearanceSync || AppearanceBox.SelectedIndex < 0)
        {
            return;
        }

        _settings.BackdropMode = AppearanceBox.SelectedIndex == 1 ? "blur" : "liquid";
        ApplyAppearance();
    }

    private void OpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_appearanceSync)
        {
            return;
        }

        _settings.BackdropOpacity = Math.Clamp(e.NewValue / 100.0, 0.1, 1.0);
        if (OpacityValueText is not null)
        {
            OpacityValueText.Text = $"{Math.Round(e.NewValue)}%";
        }

        ApplyAppearance();
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var enabled = 1;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
        }
        catch
        {
            // 非关键视觉效果，失败不影响功能。
        }
    }

    private void RestoreWindowPosition()
    {
        if (_appWindow is null)
        {
            return;
        }

        try
        {
            var scale = GetWindowScale();
            var size = _appWindow.Size;
            var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
            if (display is null)
            {
                return;
            }

            var work = display.WorkArea;
            var margin = (int)Math.Round(20 * scale);
            var x = _settings.WindowX != int.MinValue
                ? _settings.WindowX
                : work.X + work.Width - size.Width - margin;
            var y = _settings.WindowY != int.MinValue
                ? _settings.WindowY
                : work.Y + (int)Math.Round(72 * scale);

            x = Math.Clamp(x, work.X, Math.Max(work.X, work.X + work.Width - size.Width));
            y = Math.Clamp(y, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));
            _appWindow.Move(new PointInt32(x, y));
        }
        catch
        {
            // 屏幕布局变化时位置可能失效，交由系统放置。
        }
    }

    private double GetWindowScale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    private void SaveWindowState()
    {
        if (_appWindow is null)
        {
            return;
        }

        try
        {
            if (_appWindow.Presenter is OverlappedPresenter presenter
                && presenter.State != OverlappedPresenterState.Minimized)
            {
                var position = _appWindow.Position;
                _settings.WindowX = position.X;
                _settings.WindowY = position.Y;
            }

            _store.Save(_settings);
        }
        catch
        {
            // 关闭阶段不向用户抛错。
        }
    }

    private void ApplyWindowLayer()
    {
        if (_appWindow is null)
        {
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = false;
        }

        _appWindow.IsShownInSwitchers = false;
        if (!DesktopWindowService.AttachToDesktop(hwnd))
        {
            // Explorer 的 DefView owner 在跨进程时会被 SetWindowLong 拒绝。
            // 退化为桌面底部 + 不抢焦点，Show Desktop 时再由 keeper 临时置顶。
            DesktopWindowService.SetNoActivate(hwnd, true);
            DesktopWindowService.SendToDesktopBottom(hwnd);
        }
    }

    private void RaiseAboveDesktop()
    {
        if (_appWindow is null)
        {
            return;
        }

        DesktopWindowService.DetachFromDesktop(WindowNative.GetWindowHandle(this));
        DesktopWindowService.SetNoActivate(WindowNative.GetWindowHandle(this), false);
        _appWindow.IsShownInSwitchers = true;
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
        }
    }

    private void DragRegion_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(DragRegion).Properties.IsLeftButtonPressed
            || IsInsideButton(e.OriginalSource)
            || _appWindow is null
            || !GetCursorPos(out var cursor))
        {
            return;
        }

        _isDragging = true;
        _dragMoved = false;
        _dragStartWindow = _appWindow.Position;
        _dragStartCursor = cursor;
        _ = DragRegion.CapturePointer(e.Pointer);
        _dragTimer?.Start();
        e.Handled = true;
    }

    private void DragRegion_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            UpdateDrag();
            e.Handled = true;
        }
    }

    private void DragRegion_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        UpdateDrag();
        EndDrag();
        e.Handled = true;
    }

    private void DragRegion_PointerCanceled(object sender, PointerRoutedEventArgs e) => EndDrag();

    private void DragRegion_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // 移动窗口时 WinUI 可能短暂丢失指针捕获；拖动由 _dragTimer 轮询光标继续。
    }

    private void UpdateDrag()
    {
        if (!_isDragging || _appWindow is null)
        {
            return;
        }

        if ((GetKeyState(0x01) & 0x8000) == 0)
        {
            EndDrag();
            return;
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        var dx = cursor.X - _dragStartCursor.X;
        var dy = cursor.Y - _dragStartCursor.Y;
        if (dx == 0 && dy == 0)
        {
            return;
        }

        var work = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var size = _appWindow.Size;
        var x = Math.Clamp(_dragStartWindow.X + dx, work.X - size.Width + 48, work.X + work.Width - 48);
        var y = Math.Clamp(_dragStartWindow.Y + dy, work.Y, work.Y + work.Height - 48);

        _appWindow.Move(new PointInt32(x, y));
        _dragMoved = true;
    }

    private void EndDrag()
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        _dragTimer?.Stop();
        DragRegion.ReleasePointerCaptures();
        if (_dragMoved)
        {
            _dragMoved = false;
            SaveWindowState();
        }
    }

    private static bool IsInsideButton(object? source)
    {
        var current = source as DependencyObject;
        while (current is not null)
        {
            if (current is Button)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.IsConfigured)
        {
            OpenSettings();
            return;
        }

        await RefreshAsync(silent: false, allowCaptcha: true);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void OpenSettings()
    {
        _appearanceSnapshotMode = _settings.BackdropMode;
        _appearanceSnapshotTint = _settings.GlassTint;
        _appearanceSnapshotOpacity = _settings.BackdropOpacity;
        _componentSnapshotOrder = new List<string>(_settings.ComponentOrder);
        _componentSnapshotHidden = new List<string>(_settings.HiddenComponents);
        PopulateSettingsForm();
        SetSettingsStatus(string.Empty);
        RaiseAboveDesktop();
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private void PopulateSettingsForm()
    {
        CookieBox.Text = string.Empty;
        CookieBox.PlaceholderText = string.IsNullOrEmpty(_settings.CookieEncrypted)
            ? "粘贴完整 Cookie…"
            : "已保存 Cookie，留空保持不变";
        UidBox.Text = _settings.Uid;
        StartWithWindowsSwitch.IsOn = _settings.StartWithWindows;

        SelectServer(_settings.Server);

        var refreshIndex = Array.IndexOf(RefreshMinutesOptions, _settings.RefreshMinutes);
        RefreshBox.SelectedIndex = refreshIndex >= 0 ? refreshIndex : 0;

        _appearanceSync = true;
        try
        {
            AppearanceBox.SelectedIndex = string.Equals(_settings.BackdropMode, "blur", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            OpacitySlider.Value = Math.Clamp(_settings.BackdropOpacity * 100, 10, 100);
            OpacityValueText.Text = $"{Math.Round(OpacitySlider.Value)}%";
            UpdateGlassColorUi();
        }
        finally
        {
            _appearanceSync = false;
        }

        RebuildComponentSettings();
        UpdateAccountPanel();
    }

    private void UpdateAccountPanel()
    {
        var cookie = _store.GetCookie(_settings);
        var loggedIn = _settings.IsConfigured && !string.IsNullOrWhiteSpace(cookie);

        LoginPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
        AccountPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        SettingsTitleText.Text = loggedIn ? "账号与设置" : "连接米游社";
        SettingsSubtitleText.Text = loggedIn ? "已登录米游社，可复制 Cookie 或注销账号" : "读取原神实时便笺";

        if (!loggedIn)
        {
            return;
        }

        AccountNameText.Text = string.IsNullOrWhiteSpace(_settings.Nickname)
            ? "米游社账号"
            : _settings.Nickname;
        var serverName = Servers.FirstOrDefault(s => string.Equals(s.Key, _settings.Server, StringComparison.Ordinal))?.DisplayName
            ?? _settings.Server;
        AccountUidText.Text = $"UID {_settings.Uid} · {serverName}";
    }

    private void CopyCookieButton_Click(object sender, RoutedEventArgs e)
    {
        var cookie = _store.GetCookie(_settings);
        if (string.IsNullOrWhiteSpace(cookie))
        {
            SetSettingsStatus("没有可复制的 Cookie，请重新登录。", true);
            return;
        }

        try
        {
            var package = new DataPackage();
            package.SetText(cookie);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            SetSettingsStatus("Cookie 已复制到剪贴板，请勿发给他人。");
        }
        catch (Exception ex)
        {
            SetSettingsStatus($"复制失败：{ex.Message}", true);
        }
    }

    private async void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "注销登录",
            Content = "注销后会删除本机保存的 Cookie 和角色信息，需要重新扫码才能读取实时便笺。",
            PrimaryButtonText = "注销",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _store.SetCookie(_settings, null);
        _settings.Uid = string.Empty;
        _settings.Server = string.Empty;
        _settings.Nickname = string.Empty;
        _settings.Level = 0;
        _store.Save(_settings);

        _riskCooldownUntil = DateTimeOffset.MinValue;
        _hasRealData = false;
        _demoMode = true;
        ViewModel.SetAccount(null, null, null);
        ShowDemo();
        PopulateSettingsForm();
        SetSettingsStatus("已注销，可重新扫码登录。");
    }

    private void SelectServer(string? key)
    {
        var server = Servers.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal))
            ?? Servers.FirstOrDefault(s => string.Equals(s.Key, ServerCatalog.FromUid(UidBox.Text), StringComparison.Ordinal))
            ?? Servers[0];
        ServerBox.SelectedItem = server;
    }

    private void CancelSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.BackdropMode = _appearanceSnapshotMode;
        _settings.GlassTint = _appearanceSnapshotTint;
        _settings.BackdropOpacity = _appearanceSnapshotOpacity;
        _settings.ComponentOrder = new List<string>(_componentSnapshotOrder);
        _settings.HiddenComponents = new List<string>(_componentSnapshotHidden);
        ApplyAppearance();
        ApplyComponentLayout();
        SettingsOverlay.Visibility = Visibility.Collapsed;
        ApplyWindowLayer();
    }

    private async void QrLoginButton_Click(object sender, RoutedEventArgs e)
    {
        QrOverlay.Visibility = Visibility.Visible;
        await StartQrLoginAsync();
    }

    private async Task StartQrLoginAsync()
    {
        CancelQrSession();
        _qrCts = new CancellationTokenSource();
        _qrTicket = null;
        _qrBusy = false;
        QrImage.Source = null;
        QrProgress.Visibility = Visibility.Visible;
        QrProgress.IsActive = true;
        QrRefreshButton.IsEnabled = false;
        SetQrStatus("正在创建二维码…");

        try
        {
            _qrLogin?.Dispose();
            _qrLogin = new MiHoYoQrLoginService(_settings.DeviceId);
            var session = await _qrLogin.CreateAsync(_qrCts.Token);
            if (_qrCts.IsCancellationRequested)
            {
                return;
            }

            _qrTicket = session.Ticket;
            _qrStartedAt = DateTimeOffset.Now;
            QrImage.Source = await QrCodeRenderer.CreateAsync(session.Url);
            QrProgress.IsActive = false;
            QrProgress.Visibility = Visibility.Collapsed;
            QrRefreshButton.IsEnabled = true;
            SetQrStatus("打开米游社 App 扫一扫");
            _qrTimer.Start();
        }
        catch (OperationCanceledException)
        {
            // 用户关闭了扫码面板。
        }
        catch (Exception ex)
        {
            QrProgress.IsActive = false;
            QrProgress.Visibility = Visibility.Collapsed;
            QrRefreshButton.IsEnabled = true;
            SetQrStatus(FriendlyError(ex), error: true);
        }
    }

    private async void QrTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_qrBusy || _qrTicket is null || _qrLogin is null)
        {
            return;
        }

        if (DateTimeOffset.Now - _qrStartedAt > TimeSpan.FromMinutes(4))
        {
            QrTimerRestart();
            return;
        }

        _qrBusy = true;
        try
        {
            var result = await _qrLogin.PollAsync(_qrTicket, _qrCts?.Token ?? CancellationToken.None);
            switch (result.State)
            {
                case QrLoginState.Waiting:
                case QrLoginState.Scanned:
                    SetQrStatus(result.Message);
                    break;

                case QrLoginState.Expired:
                    QrTimerRestart();
                    break;

                case QrLoginState.Failed:
                    _qrTimer.Stop();
                    QrRefreshButton.IsEnabled = true;
                    SetQrStatus(result.Message, error: true);
                    break;

                case QrLoginState.Success when !string.IsNullOrWhiteSpace(result.Cookie):
                    await CompleteQrLoginAsync(result.Cookie!);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // 面板已关闭。
        }
        catch (Exception ex)
        {
            _qrTimer.Stop();
            QrRefreshButton.IsEnabled = true;
            SetQrStatus(FriendlyError(ex), error: true);
        }
        finally
        {
            _qrBusy = false;
        }
    }

    private void QrTimerRestart()
    {
        _ = StartQrLoginAsync();
    }

    private async Task CompleteQrLoginAsync(string rawCookie)
    {
        _qrTimer.Stop();
        QrProgress.Visibility = Visibility.Visible;
        QrProgress.IsActive = true;
        QrRefreshButton.IsEnabled = false;
        SetQrStatus("登录成功，正在读取游戏角色…");

        try
        {
            var cookie = GenshinApiClient.NormalizeCookie(rawCookie);
            if (!GenshinApiClient.LooksLikeCookie(cookie))
            {
                throw new GenshinApiException(-100, "登录成功，但获得的 Cookie 不完整，请刷新二维码重试");
            }

            _store.SetCookie(_settings, cookie);

            GameRole? role = null;
            string? roleError = null;
            try
            {
                var roles = await _api.DetectRolesAsync(cookie, _settings.DeviceId);
                role = roles.FirstOrDefault();
            }
            catch (Exception ex)
            {
                // 登录本身已成功，角色识别失败时让用户手动填写 UID；错误留给状态栏。
                roleError = FriendlyError(ex);
            }

            if (role is not null)
            {
                _settings.Uid = role.Uid;
                _settings.Server = string.IsNullOrWhiteSpace(role.Region)
                    ? ServerCatalog.FromUid(role.Uid) ?? _settings.Server
                    : role.Region;
                _settings.Nickname = role.Nickname;
            }

            if (!_store.TrySave(_settings, out var saveError))
            {
                throw new IOException("Cookie 已获取，但设置写入失败：" + saveError);
            }

            ViewModel.SetAccount(_settings.Nickname, _settings.Uid, _settings.Server);
            ViewModel.SetRefreshMinutes(_settings.RefreshMinutes);

            if (role is null)
            {
                QrOverlay.Visibility = Visibility.Collapsed;
                SettingsOverlay.Visibility = Visibility.Visible;
                PopulateSettingsForm();
                SetSettingsStatus(
                    roleError is null
                        ? "登录成功，已保存 Cookie；请填写 UID 或点“自动识别角色”。"
                        : "登录成功，但角色识别失败：" + roleError,
                    error: roleError is not null);
                return;
            }

            QrOverlay.Visibility = Visibility.Collapsed;
            SettingsOverlay.Visibility = Visibility.Collapsed;
            await RefreshAsync(silent: false, allowCaptcha: true);
        }
        catch (Exception ex)
        {
            QrProgress.IsActive = false;
            QrProgress.Visibility = Visibility.Collapsed;
            QrRefreshButton.IsEnabled = true;
            SetQrStatus(FriendlyError(ex), error: true);
        }
    }

    private void QrRefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _ = StartQrLoginAsync();
    }

    private void QrCloseButton_Click(object sender, RoutedEventArgs e)
    {
        CancelQrSession();
        QrOverlay.Visibility = Visibility.Collapsed;
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private void CancelQrSession()
    {
        _qrTimer.Stop();
        _qrTicket = null;
        try
        {
            _qrCts?.Cancel();
        }
        catch
        {
            // 已释放。
        }

        _qrCts?.Dispose();
        _qrCts = null;
    }

    private void SetQrStatus(string text, bool error = false)
    {
        QrStatusText.Text = text;
        QrStatusText.Foreground = new SolidColorBrush(
            error ? Color.FromArgb(255, 255, 139, 139) : Color.FromArgb(255, 235, 241, 255));
    }

    private async void DetectButton_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsBusy(true);
        SetSettingsStatus("正在识别角色…");

        try
        {
            var cookie = GetCookieFromForm();
            if (!GenshinApiClient.LooksLikeCookie(cookie))
            {
                SetSettingsStatus("Cookie 缺少 ltuid / ltoken，请重新复制完整 Cookie", error: true);
                return;
            }

            var roles = await _api.DetectRolesAsync(cookie, _settings.DeviceId);
            if (roles.Count == 0)
            {
                SetSettingsStatus("没有找到原神角色，请确认 Cookie 属于米游社/HoyoLab 账号", error: true);
                return;
            }

            var role = roles[0];
            UidBox.Text = role.Uid;
            _settings.Nickname = role.Nickname;
            SelectServer(role.Region);
            SetSettingsStatus(
                $"已识别 {role.Nickname}（UID {role.Uid}）{(string.IsNullOrWhiteSpace(role.Region) ? string.Empty : " · " + role.Region)}");
        }
        catch (Exception ex)
        {
            SetSettingsStatus(FriendlyError(ex), error: true);
        }
        finally
        {
            SetSettingsBusy(false);
        }
    }

    private async void TestButton_Click(object sender, RoutedEventArgs e)
    {
        SetSettingsBusy(true);
        SetSettingsStatus("正在测试连接…");

        try
        {
            var cookie = GetCookieFromForm();
            var uid = ServerCatalog.NormalizeUid(UidBox.Text);
            if (!GenshinApiClient.LooksLikeCookie(cookie))
            {
                SetSettingsStatus("Cookie 缺少 ltuid / ltoken，请重新复制完整 Cookie", error: true);
                return;
            }

            if (!ServerCatalog.IsValidUid(uid))
            {
                SetSettingsStatus("UID 格式不正确，通常为 8-10 位数字", error: true);
                return;
            }

            var server = (ServerBox.SelectedItem as ServerOption)?.Key
                ?? ServerCatalog.FromUid(uid)
                ?? string.Empty;
            if (string.IsNullOrWhiteSpace(server))
            {
                SetSettingsStatus("请选择区服", error: true);
                return;
            }

            var note = await FetchNoteWithCaptchaAsync(cookie, uid, server, allowCaptcha: true);
            SetSettingsStatus(
                $"连接成功：树脂 {note.CurrentResin}/{note.MaxResin}，派遣 {note.CurrentExpeditionNum}/{note.MaxExpeditionNum}");
        }
        catch (Exception ex)
        {
            SetSettingsStatus(FriendlyError(ex), error: true);
        }
        finally
        {
            SetSettingsBusy(false);
        }
    }

    private async void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var rawCookie = CookieBox.Text.Trim();

        // 未登录时仍然允许保存外观、刷新间隔、开机启动和组件布局。
        if (rawCookie.Length == 0 && string.IsNullOrEmpty(_settings.CookieEncrypted))
        {
            try
            {
                _settings.RefreshMinutes = RefreshMinutesOptions[Math.Clamp(RefreshBox.SelectedIndex, 0, RefreshMinutesOptions.Length - 1)];
                _settings.StartWithWindows = StartWithWindowsSwitch.IsOn;
                var startupError = StartupService.Apply(_settings.StartWithWindows);
                _settings.BackdropMode = AppearanceBox.SelectedIndex == 1 ? "blur" : "liquid";
                _settings.BackdropOpacity = Math.Clamp(OpacitySlider.Value / 100.0, 0.1, 1.0);
                _store.Save(_settings);

                ApplyComponentLayout();
                ApplyAppearance();
                ViewModel.SetRefreshMinutes(_settings.RefreshMinutes);
                ScheduleNextRefresh();

                if (startupError is not null)
                {
                    ViewModel.SetError("设置已保存。开机启动写入失败，请检查系统权限后重新开启开机启动。");
                }

                SettingsOverlay.Visibility = Visibility.Collapsed;
                ApplyWindowLayer();
            }
            catch (Exception ex)
            {
                SetSettingsStatus("保存失败：" + FriendlyError(ex), error: true);
            }

            return;
        }

        var cookie = rawCookie.Length > 0
            ? GenshinApiClient.NormalizeCookie(rawCookie)
            : _store.GetCookie(_settings);

        if (!GenshinApiClient.LooksLikeCookie(cookie))
        {
            SetSettingsStatus("Cookie 缺少 ltuid / ltoken，请重新复制完整 Cookie", error: true);
            return;
        }

        var uid = ServerCatalog.NormalizeUid(UidBox.Text);
        if (!ServerCatalog.IsValidUid(uid))
        {
            SetSettingsStatus("UID 格式不正确，通常为 8-10 位数字", error: true);
            return;
        }

        var server = (ServerBox.SelectedItem as ServerOption)?.Key
            ?? ServerCatalog.FromUid(uid)
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(server))
        {
            SetSettingsStatus("请选择区服", error: true);
            return;
        }

        try
        {
            _settings.Uid = uid;
            _settings.Server = server;
            _settings.RefreshMinutes = RefreshMinutesOptions[Math.Clamp(RefreshBox.SelectedIndex, 0, RefreshMinutesOptions.Length - 1)];
            _settings.StartWithWindows = StartWithWindowsSwitch.IsOn;
            var startupError = StartupService.Apply(_settings.StartWithWindows);
            _settings.BackdropMode = AppearanceBox.SelectedIndex == 1 ? "blur" : "liquid";
            _settings.BackdropOpacity = Math.Clamp(OpacitySlider.Value / 100.0, 0.1, 1.0);

            if (rawCookie.Length > 0)
            {
                _store.SetCookie(_settings, cookie);
            }

            _store.Save(_settings);

            if (startupError is not null)
            {
                SetSettingsStatus("设置已保存，但开机启动写入失败：" + startupError, error: true);
                return;
            }

            ApplyComponentLayout();
            ApplyAppearance();
            ViewModel.SetRefreshMinutes(_settings.RefreshMinutes);
            ScheduleNextRefresh();
            ViewModel.SetAccount(_settings.Nickname, _settings.Uid, _settings.Server);
            SettingsOverlay.Visibility = Visibility.Collapsed;
            ApplyWindowLayer();
        }
        catch (Exception ex)
        {
            SetSettingsStatus("保存失败：" + FriendlyError(ex), error: true);
            return;
        }

        await RefreshAsync(silent: false, allowCaptcha: true);
    }

    private string GetCookieFromForm()
    {
        var raw = CookieBox.Text.Trim();
        if (raw.Length > 0)
        {
            return GenshinApiClient.NormalizeCookie(raw);
        }

        try
        {
            return _store.GetCookie(_settings) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private void SetSettingsBusy(bool busy)
    {
        QrLoginButton.IsEnabled = !busy;
        DetectButton.IsEnabled = !busy;
        TestButton.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
    }

    private void SetSettingsStatus(string text, bool error = false)
    {
        SettingsStatusText.Text = text;
        SettingsStatusText.Foreground = new SolidColorBrush(
            error ? Color.FromArgb(255, 255, 139, 139) : Color.FromArgb(255, 158, 170, 196));
    }

    private void DesktopKeeper_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_appWindow is null)
        {
            return;
        }

        // 设置、扫码、验证码浮层打开时保持正常前台，交给 RaiseAboveDesktop。
        if (SettingsOverlay.Visibility == Visibility.Visible ||
            QrOverlay.Visibility == Visibility.Visible ||
            CaptchaOverlay.Visibility == Visibility.Visible)
        {
            return;
        }

        DesktopWindowService.KeepOnDesktop(WindowNative.GetWindowHandle(this));
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            return;
        }

        // 设置/扫码/验证码需要正常焦点，不能被桌面模式压回底部。
        if (SettingsOverlay.Visibility == Visibility.Visible ||
            QrOverlay.Visibility == Visibility.Visible ||
            CaptchaOverlay.Visibility == Visibility.Visible)
        {
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        DesktopWindowService.SetNoActivate(hwnd, true);
        DesktopWindowService.SendToDesktopBottom(hwnd);
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _ticker.Stop();
        _desktopKeeper.Stop();
        CancelQrSession();
        _qrLogin?.Dispose();
        SaveWindowState();
        _api.Dispose();
    }

    private AppWindow GetAppWindowForCurrentWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
