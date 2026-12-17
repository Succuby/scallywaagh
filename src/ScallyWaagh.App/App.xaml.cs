using System.Windows;
using System.Windows.Threading;
using ScallyWaagh.Core;

namespace ScallyWaagh.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var services = new Services();
        Log.Init(services.Paths);
        Log.Info("ScallyWaagh! started");

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled UI error", args.Exception);
            MessageBox.Show($"Something went wrong: {args.Exception.Message}\n\nNo game settings were changed by this error.", "ScallyWaagh!",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        window.Show();
        _ = StartAsync(vm, e.Args);
    }

    /// <summary>Optional start page for diagnostics and screenshots: --page settings | system | history | about, or --game "Name".</summary>
    static async Task StartAsync(MainViewModel vm, string[] args)
    {
        await vm.InitializeAsync(allowOnboarding: !args.Contains("--screenshot"));
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--page") vm.NavigateCommand.Execute(args[i + 1]);
            if (args[i] == "--game" && vm.Games.FirstOrDefault(g => g.Game.Name.Equals(args[i + 1], StringComparison.OrdinalIgnoreCase)) is { } row)
                vm.OpenGame(row);
            if (args[i] == "--tab" && vm.CurrentGame is { } page && int.TryParse(args[i + 1], out var tab))
                page.SelectedTab = tab;
        }
        var shot = Array.IndexOf(args, "--screenshot");
        if (shot >= 0 && shot + 1 < args.Length)
        {
            await Task.Delay(args.Contains("background") ? 6000 : 2500);
            SaveWindowImage(Current.MainWindow, args[shot + 1]);
            Current.Shutdown();
        }
    }

    static void SaveWindowImage(Window w, string path)
    {
        var content = (FrameworkElement)w.Content;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(w);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
            System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(content);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = System.IO.File.Create(path);
        enc.Save(fs);
    }
}
