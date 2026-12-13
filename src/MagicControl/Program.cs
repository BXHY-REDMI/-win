using MagicControl.Services;

namespace MagicControl;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 &&
            args[0] is "--apply-apple-keymap" or "--restore-apple-keymap")
        {
            Environment.ExitCode = AppleKeyboardLayoutService.RunElevatedWorker(args[0]);
            return;
        }

        if (args.Length == 2 && args[0] == "--install-trackpad-driver")
        {
            Environment.ExitCode = TrackpadDriverInstaller.RunElevatedInstall(args[1]);
            return;
        }

        ApplicationConfiguration.Initialize();
        var startHidden = args.Any(arg =>
            string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(startHidden));
    }
}
