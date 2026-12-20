using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using WinRT.Interop;
using FormsContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using FormsNotifyIcon = System.Windows.Forms.NotifyIcon;
using FormsToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;
using FormsToolStripSeparator = System.Windows.Forms.ToolStripSeparator;
using FormsToolTipIcon = System.Windows.Forms.ToolTipIcon;

namespace OnyxBeam;

public sealed partial class MainWindow : Window
{
    private const int IdBar = 1;
    private const int IdQr = 2;
    private const int WmHotkey = 0x0312;
    private const int WmClose = 0x0010;
    private const uint SwHide = 0;
    private const uint SwRestore = 9;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly bool _demo;
    private readonly bool _startHidden;
    private readonly IntPtr _hwnd;
    private readonly SubclassProc _subclassProc;
    private readonly FormsNotifyIcon _tray;
    private readonly Icon _trayIcon;
    private readonly DispatcherQueueTimer _idleTimer;
    private QuickSearchWindow _quickSearch;
    private PairWindow _pairWindow;
    private bool _initializing = true;
    private bool _exitRequested;
    private bool _activatedBefore;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr subclassId, IntPtr referenceData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr subclassId, IntPtr referenceData);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr subclassId);
    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, uint command);

    public MainWindow(bool demo, bool startHidden)
    {
        InitializeComponent();
        _demo = demo;
        _startHidden = startHidden;
        _hwnd = WindowNative.GetWindowHandle(this);
        _subclassProc = WindowSubclass;
        SetWindowSubclass(_hwnd, _subclassProc, new UIntPtr(1), IntPtr.Zero);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1080, 800));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = true;
            presenter.IsMaximizable = true;
        }

        BarHotkeyBox.Text = Cfg.HotkeyBar;
        QrHotkeyBox.Text = Cfg.HotkeyQr;
        AutoEnterSwitch.IsOn = Cfg.AutoEnter;
        CopyModeSwitch.IsOn = Cfg.CopyMode;
        StartupSwitch.IsOn = StartupService.IsEnabled();
        if (_demo)
        {
            PairButton.IsEnabled = false;
            StartupSwitch.IsEnabled = false;
            FooterStatus.Text = "وضع العرض التجريبي — لا تُحفظ الإعدادات";
        }
        _initializing = false;

        _trayIcon = LoadTrayIcon();
        _tray = CreateTray();
        _idleTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _idleTimer.Interval = TimeSpan.FromSeconds(30);
        _idleTimer.Tick += (_, _) => Beam.CloseIfIdle(120);
        _idleTimer.Start();
        Activated += MainWindow_Activated;
        Closed += MainWindow_Closed;
        RegisterHotkeys(quiet: true);
        _quickSearch = new QuickSearchWindow();
        RefreshConnectionDisplay();
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) return;
        if (_activatedBefore) return;
        _activatedBefore = true;
        if (_startHidden)
        {
            ShowWindow(_hwnd, SwHide);
            _ = ConnectInBackgroundAsync();
            return;
        }
        if (!Cfg.IsPaired && !_demo)
            DispatcherQueue.TryEnqueue(ShowPair);
        else
            DispatcherQueue.TryEnqueue(() => Toast("Onyx Beam جاهز — اضغط " + Cfg.HotkeyBar + " لطلب كود"));
        _ = ConnectInBackgroundAsync();
    }

    private async Task ConnectInBackgroundAsync()
    {
        if (!Cfg.IsPaired) return;
        string error = "";
        bool connected = await Task.Run(() => Beam.Connected || Beam.EnsureConnected(out error));
        RefreshConnectionDisplay(connected, error);
    }

    private void RefreshConnectionDisplay(bool? connected = null, string error = "")
    {
        bool isConnected = connected ?? Beam.Connected;
        if (isConnected)
        {
            ConnectionStatus.Text = "متصل به هاتفك";
            StatusDot.Fill = Brush("Onyx.Green");
            PhoneDescription.Text = string.IsNullOrWhiteSpace(Cfg.PhoneName) ? "الاتصال المشفّر جاهز" : "متصل بـ «" + Cfg.PhoneName + "» عبر الشبكة المحلية";
            FooterStatus.Text = "الاتصال آمن — الطلبات تنتقل مشفّرة بين الهاتف والكمبيوتر.";
        }
        else if (!Cfg.IsPaired)
        {
            ConnectionStatus.Text = "غير مربوط";
            StatusDot.Fill = Brush("Onyx.Warning");
            PhoneDescription.Text = "اربط هاتفك للوصول الآمن إلى أكواد الحسابات";
        }
        else
        {
            ConnectionStatus.Text = "غير متصل";
            StatusDot.Fill = Brush("Onyx.Error");
            PhoneDescription.Text = string.IsNullOrEmpty(error) ? "سيُعاد اكتشاف الهاتف عند طلب خدمة." : Texts.Err(error);
        }
    }

    private Microsoft.UI.Xaml.Media.Brush Brush(string key) => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];

    private void RegisterHotkeys(bool quiet)
    {
        HotkeyService.Unregister(_hwnd, IdBar);
        HotkeyService.Unregister(_hwnd, IdQr);
        bool bar = HotkeyService.Register(_hwnd, IdBar, Cfg.HotkeyBar);
        bool qr = HotkeyService.Register(_hwnd, IdQr, Cfg.HotkeyQr);
        if (!quiet && (!bar || !qr))
            HotkeyMessage.Text = "تعذّر تسجيل " + string.Join(" و ", new[] { !bar ? Cfg.HotkeyBar : null, !qr ? Cfg.HotkeyQr : null }.Where(s => s != null)) + "؛ قد يكون مستخدمًا في برنامج آخر.";
    }

    private IntPtr WindowSubclass(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr subclassId, IntPtr referenceData)
    {
        if (message == WmHotkey)
        {
            int id = wParam.ToInt32();
            DispatcherQueue.TryEnqueue(() => { if (id == IdBar) OpenBeam(); else if (id == IdQr) _ = SendQrAsync(); });
            return IntPtr.Zero;
        }
        if (message == WmClose && !_exitRequested)
        {
            ShowWindow(hwnd, SwHide);
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private FormsNotifyIcon CreateTray()
    {
        var menu = new FormsContextMenuStrip { RightToLeft = System.Windows.Forms.RightToLeft.Yes, Font = new System.Drawing.Font("Segoe UI", 10f) };
        menu.Items.Add("فتح Onyx Beam", null, (_, _) => ShowDashboard());
        menu.Items.Add("فتح شريط البحث   (" + Cfg.HotkeyBar + ")", null, (_, _) => OpenBeam());
        menu.Items.Add("تحديد وإرسال QR   (" + Cfg.HotkeyQr + ")", null, async (_, _) => await SendQrAsync());
        menu.Items.Add(new FormsToolStripSeparator());
        menu.Items.Add("ربط هاتف…", null, (_, _) => ShowPair());
        menu.Items.Add("إلغاء الربط", null, async (_, _) => await UnpairAsync());
        menu.Items.Add(new FormsToolStripSeparator());
        var autoEnter = new FormsToolStripMenuItem("ضغط Enter بعد الكتابة") { Checked = Cfg.AutoEnter, CheckOnClick = true };
        autoEnter.CheckedChanged += (_, _) => { Cfg.AutoEnter = autoEnter.Checked; AutoEnterSwitch.IsOn = Cfg.AutoEnter; Cfg.Save(); };
        menu.Items.Add(autoEnter);
        var copyMode = new FormsToolStripMenuItem("نسخ الرمز مؤقتًا إلى الحافظة") { Checked = Cfg.CopyMode, CheckOnClick = true };
        copyMode.CheckedChanged += (_, _) => { Cfg.CopyMode = copyMode.Checked; CopyModeSwitch.IsOn = Cfg.CopyMode; Cfg.Save(); };
        menu.Items.Add(copyMode);
        menu.Items.Add(new FormsToolStripSeparator());
        menu.Items.Add("عن Onyx Beam", null, (_, _) => _ = ShowAboutAsync());
        menu.Items.Add("خروج", null, (_, _) => ExitApp());
        var tray = new FormsNotifyIcon
        {
            Icon = _trayIcon,
            Text = _demo ? "Onyx Beam (تجريبي)" : "Onyx Beam",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.MouseDoubleClick += (_, e) => { if (e.Button == FormsMouseButtons.Left) ShowDashboard(); };
        return tray;
    }

    private static Icon LoadTrayIcon()
    {
        try { return new Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "OnyxBeam.ico")); }
        catch { return Ui.MakeIcon(32); }
    }

    private static class FormsMouseButtons
    {
        public static readonly System.Windows.Forms.MouseButtons Left = System.Windows.Forms.MouseButtons.Left;
    }

    public void ShowDashboard()
    {
        ShowWindow(_hwnd, SwRestore);
        AppWindow.Show();
        Activate();
        Native.ForceForeground(_hwnd);
    }

    private void OpenBeam()
    {
        if (!Cfg.IsPaired) { ShowPair(); return; }
        IntPtr foreground = Native.GetForegroundWindow();
        _quickSearch.Toggle(foreground);
    }

    private void ShowPair()
    {
        if (_demo) { Toast("وضع العرض التجريبي: الربط غير مطلوب."); return; }
        if (_pairWindow != null)
        {
            try { _pairWindow.Activate(); return; } catch { _pairWindow = null; }
        }
        _pairWindow = new PairWindow(() =>
        {
            _pairWindow = null;
            RefreshConnectionDisplay(false);
            Toast("تم ربط الهاتف بنجاح.");
            _ = ConnectInBackgroundAsync();
        });
        _pairWindow.Closed += (_, _) => { _pairWindow = null; };
        _pairWindow.Activate();
    }

    private async void PairButton_Click(object sender, RoutedEventArgs e) => ShowPair();
    private void OpenBeamButton_Click(object sender, RoutedEventArgs e) => OpenBeam();
    private void HelpButton_Click(object sender, RoutedEventArgs e) => _ = ShowAboutAsync();

    private async Task ShowAboutAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "عن Onyx Beam",
            Content = "" + Cfg.HotkeyBar + " : بحث الحسابات وطلب الكود من هاتفك، ثم كتابته في النافذة السابقة.\n" +
                      Cfg.HotkeyQr + " : تحديد رمز QR على الشاشة لإرساله إلى الهاتف.\n\n" +
                      "لا يخزّن الكمبيوتر أسرار الحسابات؛ الأكواد تُولّد على الهاتف وتنتقل مشفّرة عبر الشبكة المحلية.",
            CloseButtonText = "حسنًا",
            XamlRoot = Root.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private async Task UnpairAsync()
    {
        if (!Cfg.IsPaired || _demo) return;
        var dialog = new ContentDialog
        {
            Title = "إلغاء الربط؟",
            Content = "إلغاء الربط مع «" + Cfg.PhoneName + "»؟ لن تتمكن من طلب الأكواد حتى تربط هاتفًا من جديد.",
            PrimaryButtonText = "إلغاء الربط",
            CloseButtonText = "تراجع",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root.XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Beam.Reset();
            Cfg.Unpair();
            RefreshConnectionDisplay(false);
            Toast("تم إلغاء الربط.");
        }
    }

    private void SaveHotkeys_Click(object sender, RoutedEventArgs e)
    {
        string newBar = BarHotkeyBox.Text.Trim();
        string newQr = QrHotkeyBox.Text.Trim();
        if (!HotkeyService.TryParse(newBar, out _, out _) || !HotkeyService.TryParse(newQr, out _, out _))
        {
            HotkeyMessage.Text = "صيغة غير صحيحة. استخدم مثلًا Ctrl+Alt+O أو Ctrl+Alt+Q.";
            HotkeyMessage.Foreground = Brush("Onyx.Error");
            return;
        }
        string oldBar = Cfg.HotkeyBar, oldQr = Cfg.HotkeyQr;
        HotkeyService.Unregister(_hwnd, IdBar);
        HotkeyService.Unregister(_hwnd, IdQr);
        Cfg.HotkeyBar = newBar;
        Cfg.HotkeyQr = newQr;
        bool barOk = HotkeyService.Register(_hwnd, IdBar, newBar);
        bool qrOk = barOk && HotkeyService.Register(_hwnd, IdQr, newQr);
        if (!barOk || !qrOk)
        {
            HotkeyService.Unregister(_hwnd, IdBar);
            HotkeyService.Unregister(_hwnd, IdQr);
            Cfg.HotkeyBar = oldBar;
            Cfg.HotkeyQr = oldQr;
            RegisterHotkeys(quiet: true);
            HotkeyMessage.Text = "الاختصار مستخدم بالفعل أو تعذّر تسجيله؛ أبقينا الاختصارات السابقة.";
            HotkeyMessage.Foreground = Brush("Onyx.Error");
            BarHotkeyBox.Text = oldBar;
            QrHotkeyBox.Text = oldQr;
            return;
        }
        Cfg.Save();
        HotkeyMessage.Text = "تم حفظ الاختصارات وتفعيلها فورًا.";
        HotkeyMessage.Foreground = Brush("Onyx.Green");
        Toast("تم حفظ الاختصارات.");
    }

    private void AutoEnter_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        Cfg.AutoEnter = AutoEnterSwitch.IsOn;
        Cfg.Save();
    }

    private void CopyMode_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        Cfg.CopyMode = CopyModeSwitch.IsOn;
        Cfg.Save();
    }

    private void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing || _demo) return;
        if (!StartupService.SetEnabled(StartupSwitch.IsOn))
        {
            StartupSwitch.IsOn = StartupService.IsEnabled();
            FooterStatus.Text = "تعذّر تعديل إعداد بدء التشغيل.";
        }
    }

    private void SendQrButton_Click(object sender, RoutedEventArgs e) => _ = SendQrAsync();

    private async Task SendQrAsync()
    {
        if (!Cfg.IsPaired) { ShowPair(); return; }
        FooterStatus.Text = "اسحب لتحديد منطقة QR…";
        Bitmap bitmap = await PickScreenRegionAsync();
        if (bitmap == null)
        {
            FooterStatus.Text = "تم إلغاء تحديد المنطقة.";
            return;
        }
        FooterStatus.Text = "جارٍ إرسال صورة QR المشفّرة إلى الهاتف…";
        try
        {
            string outcome = await Task.Run(() =>
            {
                if (!Beam.EnsureConnected(out string error)) throw new InvalidOperationException(error);
                byte[] png = ToPng(bitmap);
                var request = new Dictionary<string, object> { ["t"] = "qr", ["png"] = Convert.ToBase64String(png) };
                Dictionary<string, object> response = Beam.Call(request, 60000, null);
                return Json.Bool(response, "ok")
                    ? "تمت إضافة الحساب" + (Json.Str(response, "name") is string name && name.Length > 0 ? ": " + name : "") + " ✓"
                    : Texts.Qr(Json.Str(response, "err"));
            });
            FooterStatus.Text = outcome;
            Toast(outcome);
        }
        catch (TimeoutException)
        {
            FooterStatus.Text = Texts.Qr("timeout");
            Toast(Texts.Qr("timeout"));
        }
        catch (InvalidOperationException ex)
        {
            FooterStatus.Text = Texts.Err(ex.Message);
            Toast(Texts.Err(ex.Message));
        }
        catch
        {
            FooterStatus.Text = Texts.Err("net");
            Toast(Texts.Err("net"));
        }
        finally { bitmap.Dispose(); }
    }

    private static Task<Bitmap> PickScreenRegionAsync()
    {
        var completion = new TaskCompletionSource<Bitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { completion.TrySetResult(RegionSelector.Pick()); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }) { IsBackground = true, Name = "OnyxBeam.RegionSelector" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static byte[] ToPng(Bitmap original)
    {
        Bitmap current = original;
        while (true)
        {
            using var memory = new MemoryStream();
            current.Save(memory, ImageFormat.Png);
            if (memory.Length <= 2_000_000 || current.Width < 200)
            {
                byte[] result = memory.ToArray();
                if (!ReferenceEquals(current, original)) current.Dispose();
                return result;
            }
            Bitmap smaller = new(current, (int)(current.Width * 0.7), (int)(current.Height * 0.7));
            if (!ReferenceEquals(current, original)) current.Dispose();
            current = smaller;
        }
    }

    private void Toast(string message)
    {
        try { _tray.ShowBalloonTip(4000, "Onyx Beam", message, FormsToolTipIcon.Info); } catch { }
        if (FooterStatus != null) FooterStatus.Text = message;
    }

    private void ExitApp()
    {
        _exitRequested = true;
        Close();
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _idleTimer.Stop();
        try { HotkeyService.Unregister(_hwnd, IdBar); HotkeyService.Unregister(_hwnd, IdQr); } catch { }
        try { RemoveWindowSubclass(_hwnd, _subclassProc, new UIntPtr(1)); } catch { }
        try { _tray.Visible = false; _tray.Dispose(); _trayIcon.Dispose(); } catch { }
        CloseChildWindows();
        Beam.Reset();
        Application.Current.Exit();
        Environment.Exit(0);
    }

    private void CloseChildWindows()
    {
        if (_quickSearch != null)
        {
            try { _quickSearch.CloseForExit(); } catch { }
            _quickSearch = null;
        }
        if (_pairWindow != null)
        {
            try { _pairWindow.Close(); } catch { }
            _pairWindow = null;
        }
    }

    private static class StartupService
    {
        public static bool IsEnabled()
        {
            try { using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue("OnyxBeam") != null; }
            catch { return false; }
        }

        public static bool SetEnabled(bool enabled)
        {
            try
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key == null) return false;
                if (enabled)
                {
                    string path = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(path)) return false;
                    key.SetValue("OnyxBeam", "\"" + path + "\" --background");
                }
                else key.DeleteValue("OnyxBeam", throwOnMissingValue: false);
                return true;
            }
            catch { return false; }
        }
    }
}
