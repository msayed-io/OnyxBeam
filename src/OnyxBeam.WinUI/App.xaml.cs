using Microsoft.UI.Xaml;
using System.Threading;
using FormsApplication = System.Windows.Forms.Application;

namespace OnyxBeam;

public partial class App : Application
{
    private Mutex _instanceMutex;
    private MainWindow _window;
    private readonly bool _demo;
    private readonly bool _selftest;
    private readonly bool _background;

    public App()
    {
        InitializeComponent();
        _demo = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
        _selftest = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));
        _background = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        UnhandledException += (_, e) =>
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                File.AppendAllText(Path.Combine(Cfg.Dir, "error.log"), DateTime.Now + "  " + e.Exception + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool created;
        _instanceMutex = new Mutex(true, "Local\\OnyxBeam.SingleInstance" + (_selftest ? ".test" : _demo ? ".demo" : string.Empty), out created);
        if (!created)
        {
            Exit();
            return;
        }

        FormsApplication.EnableVisualStyles();
        FormsApplication.SetCompatibleTextRenderingDefault(false);
        if (_selftest)
        {
            int failures = SelfTest.Run(false);
            Environment.ExitCode = failures == 0 ? 0 : 1;
            Exit();
            return;
        }
        Cfg.Load(_demo);
        if (_demo)
        {
            try { DemoPhone.Start(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("DemoPhone failed: " + ex.Message); }
        }

        _window = new MainWindow(_demo, _background);
        _window.Activate();
    }
}
