using System.Windows;

namespace VocalB1.Setup;

public partial class App : Application
{
    internal static string[] LaunchArgs { get; private set; } = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        LaunchArgs = e.Args ?? [];
        base.OnStartup(e);
    }
}
