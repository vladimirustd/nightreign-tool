using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NightreignTool.Mods;
using NightreignTool.Utilities;

namespace NightreignTool;

public partial class App
{
    private const string AgainArgument = "again";
    private const int OldOneTakes = 15000; // milliseconds that the program before this one has for leaving the game

    private static Mutex? _single;
    private Toolbox? _toolbox;
    private bool _startsAgain;

    /// <summary>The theme's second part needs the first one to be there already. Numbers read and look the same on every
    /// computer: a point, no thousands separator.</summary>
    public void LoadTheme()
    {
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Nightreign Tool;component/Views/FeatureTemplates.xaml") });
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Assembly.GetEntryAssembly() != typeof(App).Assembly) return; // the tests use the theme only
        var isAgain = e.Args.Contains(AgainArgument);
        _single = new Mutex(false, "NightreignTool");
        if (!IsOnlyOne(isAgain ? OldOneTakes : 0))
        {
            Shutdown();
            return;
        }

        // the computer belongs to the game: this window is drawn by the processor, and only with time that nothing else wants
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        using (var me = Process.GetCurrentProcess()) me.PriorityClass = ProcessPriorityClass.BelowNormal;
        DispatcherUnhandledException += OnFault;
        TaskScheduler.UnobservedTaskException += (_, f) => { Log(f.Exception); f.SetObserved(); };
        LoadTheme();
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var mods = new ModFollower();
        mods.Start(isAgain);
        _toolbox = new Toolbox(mods);
        MainWindow = new MainWindow(_toolbox) { StartsAgain = StartAgain, ShowActivated = !isAgain }; // the game keeps the keyboard
        MainWindow.Show();
        _toolbox.Start();
        if (isAgain) _toolbox.TakeUp();
    }

    private static bool IsOnlyOne(int wait)
    {
        try
        {
            return _single!.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // the one before ended without a word
        }
    }

    /// <summary>For another mod: the window and everything behind it are made for one. What is on goes on again.</summary>
    private void StartAgain()
    {
        if (_startsAgain) return;
        _startsAgain = true;
        _toolbox?.KeepForNextStart();
        MainWindow?.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _toolbox?.Dispose();
        GameData.Pack.OpenNone(); // the next one puts a new pack in its place
        if (_startsAgain && Environment.ProcessPath is { } program) Process.Start(new ProcessStartInfo(program, AgainArgument) { UseShellExecute = false })?.Dispose();
        base.OnExit(e);
    }

    /// <summary>A fault in one function must not take the tool down in the middle of a run: it is written down and shown.</summary>
    private void OnFault(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        e.Handled = true;
        (MainWindow as MainWindow)?.Say("Something went wrong: " + e.Exception.Message + " (written to data\\errors.log)");
    }

    private static void Log(Exception? fault)
    {
        try
        {
            File.AppendAllText(AppPaths.PathOf("errors.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {fault}\n\n");
        }
        catch (IOException)
        {
            // nowhere to write it
        }
    }
}
