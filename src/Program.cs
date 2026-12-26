using System.Windows.Forms;

namespace BiggerLauncher;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // Per-monitor v2 DPI awareness keeps the UI crisp and correctly sized at
        // 200% scaling (4K) without needing Windows "System (Enhanced)" override.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        ApplicationConfiguration.Initialize();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
