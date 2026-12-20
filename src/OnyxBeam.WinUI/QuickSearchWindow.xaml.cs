using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using WinRT.Interop;

namespace OnyxBeam;

public sealed partial class QuickSearchWindow : Window
{
    private readonly DispatcherQueueTimer _debounce;
    private readonly ObservableCollection<AccountItem> _items = new();
    private IntPtr _previousWindow;
    private int _searchSequence;
    private const int WmClose = 0x0010;
    private readonly IntPtr _hwnd;
    private readonly SubclassProc _subclassProc;
    private bool _visible;
    private bool _waiting;
    private bool _allowClose;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr subclassId, IntPtr referenceData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr subclassId, IntPtr referenceData);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr subclassId);
    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    public QuickSearchWindow()
    {
        InitializeComponent();
        Results.ItemsSource = _items;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(720, 500));
        _debounce = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _debounce.Interval = TimeSpan.FromMilliseconds(140);
        _debounce.Tick += (_, _) => { _debounce.Stop(); Search(); };
        Activated += QuickSearchWindow_Activated;
        _hwnd = WindowNative.GetWindowHandle(this);
        _subclassProc = WindowSubclass;
        SetWindowSubclass(_hwnd, _subclassProc, new UIntPtr(1), IntPtr.Zero);
    }

    private IntPtr WindowSubclass(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr subclassId, IntPtr referenceData)
    {
        if (message == WmClose && !_allowClose)
        {
            HideSearch();
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    public void Toggle(IntPtr previousWindow)
    {
        if (_visible)
        {
            HideSearch();
            return;
        }
        _previousWindow = Native.IsOwnWindow(previousWindow) ? IntPtr.Zero : previousWindow;
        _visible = true;
        _waiting = false;
        _searchSequence++;
        _items.Clear();
        SearchBox.Text = "";
        ResultMessage.Text = "جارٍ الاتصال بحساباتك…";
        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        ShowNativeWindow(hwnd);
        Activate();
        SearchBox.Focus(FocusState.Programmatic);
        _ = BootstrapAsync();
    }

    private void QuickSearchWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && _visible)
            DispatcherQueue.TryEnqueue(() => HideSearch());
    }

    private async Task BootstrapAsync()
    {
        string error = "";
        bool connected = await Task.Run(() => Beam.Connected || Beam.EnsureConnected(out error));
        if (!_visible) return;
        SearchStatus.Text = connected ? "متصل به هاتفك" : Texts.Err(error);
        SearchStatus.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[connected ? "Onyx.Green" : "Onyx.Error"];
        SearchStatusDot.Fill = SearchStatus.Foreground;
        if (connected) Search();
        else ResultMessage.Text = Texts.Err(error);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_visible || _waiting) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private async void Search()
    {
        if (!_visible || _waiting || !Beam.Connected) return;
        int sequence = ++_searchSequence;
        string query = SearchBox.Text.Trim();
        try
        {
            List<AccountItem> found = await Task.Run(() =>
            {
                var request = new Dictionary<string, object> { ["t"] = "search", ["q"] = query };
                Dictionary<string, object> response = Beam.Call(request, 5000, null);
                var list = new List<AccountItem>();
                foreach (Dictionary<string, object> row in Json.Items(response, "items"))
                {
                    string id = Json.Str(row, "a");
                    if (id.Length == 0 || list.Count >= 5) continue;
                    string name = Json.Str(row, "n");
                    list.Add(new AccountItem { Id = id, Name = name, User = Json.Str(row, "u"), Initial = name.Length > 0 ? name.Substring(0, 1) : "?" });
                }
                return list;
            });
            if (!_visible || sequence != _searchSequence || _waiting) return;
            _items.Clear();
            foreach (AccountItem item in found) _items.Add(item);
            Results.SelectedIndex = found.Count > 0 ? 0 : -1;
            ResultMessage.Text = found.Count > 0 ? "اختر حسابًا أو استخدم ↑ ↓ ثم Enter" :
                (query.Length > 0 ? "لا توجد حسابات مطابقة" : "لا توجد حسابات في Onyx");
        }
        catch
        {
            if (!_visible || sequence != _searchSequence) return;
            _items.Clear();
            ResultMessage.Text = Texts.Err("net");
            SearchStatus.Text = "انقطع الاتصال";
            SearchStatus.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Onyx.Error"];
            SearchStatusDot.Fill = SearchStatus.Foreground;
        }
    }

    private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape) { HideSearch(); e.Handled = true; }
        else if (e.Key == Windows.System.VirtualKey.Down && _items.Count > 0)
        {
            Results.SelectedIndex = Math.Max(0, Results.SelectedIndex);
            Results.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Enter && Results.SelectedItem is AccountItem item)
        {
            _ = RequestCodeAsync(item);
            e.Handled = true;
        }
    }

    private void Results_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape) { HideSearch(); e.Handled = true; }
        else if (e.Key == Windows.System.VirtualKey.Enter && Results.SelectedItem is AccountItem item)
        {
            _ = RequestCodeAsync(item);
            e.Handled = true;
        }
    }

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
    private void Results_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AccountItem item) _ = RequestCodeAsync(item);
    }

    private async Task RequestCodeAsync(AccountItem account)
    {
        if (_waiting || account == null) return;
        _waiting = true;
        _debounce.Stop();
        _searchSequence++;
        _items.Clear();
        ResultMessage.Text = "جارٍ طلب الكود من هاتفك…";
        try
        {
            var result = await Task.Run(() =>
            {
                var request = new Dictionary<string, object> { ["t"] = "code", ["a"] = account.Id };
                string error = "net";
                string code = null;
                Dictionary<string, object> response = Beam.Call(request, 45000, status =>
                {
                    if (status == "pending") DispatcherQueue.TryEnqueue(() => ResultMessage.Text = "أكّد الطلب على هاتفك (البصمة)…");
                });
                if (Json.Bool(response, "ok")) code = Json.Str(response, "code");
                else error = Json.Str(response, "err");
                return (code, error);
            });
            if (!_visible) return;
            _waiting = false;
            if (!string.IsNullOrEmpty(result.code))
            {
                HideSearch(abort: false);
                Typer.Deliver(result.code, _previousWindow);
            }
            else
            {
                ResultMessage.Text = Texts.Err(result.error);
                _debounce.Interval = TimeSpan.FromMilliseconds(1400);
                _debounce.Start();
            }
        }
        catch (TimeoutException)
        {
            _waiting = false;
            if (_visible) ResultMessage.Text = Texts.Err("timeout");
        }
        catch
        {
            _waiting = false;
            if (_visible) ResultMessage.Text = Texts.Err("net");
        }
    }

    private void HideSearch(bool abort = true)
    {
        bool wasWaiting = _waiting;
        _waiting = false;
        _visible = false;
        _searchSequence++;
        _debounce.Stop();
        if (abort && wasWaiting) Beam.Abort();
        HideNativeWindow(WindowNative.GetWindowHandle(this));
    }

    public void CloseForExit()
    {
        _allowClose = true;
        _visible = false;
        _waiting = false;
        _debounce.Stop();
        try { RemoveWindowSubclass(_hwnd, _subclassProc, new UIntPtr(1)); } catch { }
        try { Close(); } catch { }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideSearch();

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    private static void ShowNativeWindow(IntPtr hwnd) => ShowWindow(hwnd, 5);
    private static void HideNativeWindow(IntPtr hwnd) => ShowWindow(hwnd, 0);

    private sealed class AccountItem
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public string User { get; init; }
        public string Initial { get; init; }
    }
}
