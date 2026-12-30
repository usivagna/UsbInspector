using Microsoft.UI.Xaml;
using UsbInspector.Core.Services;
using UsbInspector_App.Background;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace UsbInspector_App;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private static BackgroundMode? s_background;

    /// <summary>
    /// The main application window. Use <c>App.Window</c> from any class that needs
    /// the window reference (for dialogs, pickers, interop, etc.).
    /// </summary>
    public static MainWindow Window { get; private set; } = null!;

    /// <summary>
    /// The UI thread dispatcher. Use <c>App.DispatcherQueue</c> to marshal calls
    /// to the UI thread. Fully qualified to avoid CS0104 ambiguity with
    /// <see cref="Windows.System.DispatcherQueue"/>.
    /// </summary>
    public static Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; private set; } = null!;

    /// <summary>
    /// The native window handle (HWND). Use for file pickers,
    /// <c>DataTransferManager</c>, and any WinRT interop that requires
    /// <c>InitializeWithWindow</c>.
    /// </summary>
    public static nint WindowHandle =>
        WinRT.Interop.WindowNative.GetWindowHandle(Window);

    /// <summary>
    /// A snapshot named on the command line, so one can be opened by dropping it on the app or through "Open with".
    /// </summary>
    public static string? FileToOpen { get; } = Environment.GetCommandLineArgs().Skip(1)
        .FirstOrDefault(arg => arg.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Initializes the singleton application object.
    /// </summary>
    public App()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        bool staysHidden = Environment.GetCommandLineArgs().Contains(StartupEntry.BackgroundArgument);
        bool isFirst = SingleInstance.Claim();
        if (!isFirst && FileToOpen is null)
        {
            if (!staysHidden)
            {
                SingleInstance.ShowOther();
            }

            Exit();
            return;
        }

        Window = new MainWindow();
        DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (isFirst)
        {
            // Any other copy is only there to show a saved snapshot, and is gone once its window is closed.
            s_background = new BackgroundMode(Window);
            if (staysHidden)
            {
                await Window.Page.StartAsync();
                return;
            }
        }

        Window.Activate();
    }

    /// <summary>Ends the app even if closing its window wouldn't.</summary>
    public static void Quit()
    {
        s_background?.Dispose();
        Current.Exit();
    }
}
