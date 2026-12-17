using Velopack;

namespace ScallyWaagh.App;

public static class Program
{
    /// <summary>Velopack must run first so install, update and uninstall hooks work; then the normal WPF app starts.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
