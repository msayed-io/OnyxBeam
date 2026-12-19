using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace OnyxBeam;

public sealed partial class PairWindow : Window
{
    private readonly byte[] _key = Crypto.Random(32);
    private readonly byte[] _pcId;
    private readonly Action _paired;
    private readonly DateTime _end = DateTime.UtcNow.AddSeconds(120);
    private readonly DispatcherQueueTimer _timer;
    private volatile bool _cancel;
    private volatile bool _done;
    private volatile string _manualIp = "";
    private bool _started;

    public PairWindow(Action paired)
    {
        InitializeComponent();
        _paired = paired;
        _pcId = Cfg.PcId;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(540, 760));
        Activated += Window_Activated;
        Closed += (_, _) => { _cancel = true; _timer.Stop(); };

        string uri = "onyxbeam://pair?v=1&i=" + Crypto.ToHex(_pcId) + "&k=" + Crypto.B64Url(_key) +
                     "&n=" + Uri.EscapeDataString(Cfg.PcName);
        Bitmap qr = QrCode.Render(QrCode.Encode(uri), 300);
        _ = SetQrImageAsync(qr);
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => UpdateCountdown();
        _timer.Start();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (_started) return;
        _started = true;
        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        Native.HideFromCapture(hwnd);
        Thread worker = new(PairLoop) { IsBackground = true, Name = "OnyxBeam.Pairing" };
        worker.Start();
    }

    private async Task SetQrImageAsync(Bitmap bitmap)
    {
        try
        {
            using (bitmap)
            using (var memory = new MemoryStream())
            {
                bitmap.Save(memory, ImageFormat.Png);
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(memory.ToArray());
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);
                var image = new BitmapImage();
                await image.SetSourceAsync(stream);
                PairQr.Source = image;
            }
        }
        catch (Exception ex)
        {
            PairStatus.Text = "تعذّر تجهيز صورة QR: " + ex.Message;
            PairStatus.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Onyx.Error"];
        }
    }

    private void ManualIpBox_TextChanged(object sender, Microsoft.UI.Xaml.Controls.TextChangedEventArgs e) => _manualIp = ManualIpBox.Text.Trim();

    private void UpdateCountdown()
    {
        if (_done || _cancel) return;
        int left = (int)(_end - DateTime.UtcNow).TotalSeconds;
        if (left <= 0)
        {
            _cancel = true;
            _timer.Stop();
            PairStatus.Text = "انتهت المهلة — أغلق النافذة وأعد المحاولة";
            PairStatus.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Onyx.Error"];
            PairStatusDot.Fill = PairStatus.Foreground;
            return;
        }
        PairStatus.Text = "بانتظار الهاتف…  " + (left / 60) + ":" + (left % 60).ToString("00");
    }

    private void PairLoop()
    {
        while (!_cancel && DateTime.UtcNow < _end)
        {
            IPEndPoint endpoint = null;
            string manual = _manualIp;
            if (!string.IsNullOrWhiteSpace(manual) && IPAddress.TryParse(manual, out IPAddress address))
                endpoint = new IPEndPoint(address, Cfg.Port);
            if (endpoint == null) endpoint = PhoneLink.Discover(_key, _pcId, 1500);
            if (endpoint != null && !_cancel)
            {
                var link = new PhoneLink(_key, _pcId);
                if (link.ConnectTo(endpoint.Address.ToString(), endpoint.Port, out _))
                {
                    string name = link.PhoneName;
                    link.Close();
                    Cfg.SetPaired(_key, name, endpoint.Address.ToString(), endpoint.Port);
                    _done = true;
                    DispatcherQueue.TryEnqueue(() => OnPaired(name));
                    return;
                }
            }
            Thread.Sleep(700);
        }
    }

    private void OnPaired(string name)
    {
        if (_cancel) return;
        Beam.Reset();
        _timer.Stop();
        PairStatus.Text = "تم الربط بنجاح" + (string.IsNullOrEmpty(name) ? "" : " مع " + name) + " ✓";
        PairStatus.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Onyx.Green"];
        PairStatusDot.Fill = PairStatus.Foreground;
        _paired?.Invoke();
        var closeTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        closeTimer.Interval = TimeSpan.FromMilliseconds(1600);
        closeTimer.Tick += (_, _) => { closeTimer.Stop(); _cancel = true; Close(); };
        closeTimer.Start();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) { _cancel = true; Close(); }
}
