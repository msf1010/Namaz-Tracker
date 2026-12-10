using Velopack;

namespace Namaz.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: handles the installer's hooks (install, update, uninstall) and exits
        // for them. In a normal launch, or when run from a build folder, it does nothing.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => Services.WatchdogManager.ApplyBlocking(false))
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
