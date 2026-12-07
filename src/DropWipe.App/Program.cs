using DropWipe.App.Interop;
using DropWipe.App.Theme;
using DropWipe.Core.Drives;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;

namespace DropWipe.App;

internal static class Program
{
    private const string MutexName = @"Local\DropWipe_SingleInstance_Mutex";
    private const string ActivateMsgName = "DropWipe_ActivateExistingInstance";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length >= 2 && string.Equals(args[0], "--export-icon", StringComparison.OrdinalIgnoreCase))
        {
            AppIconRenderer.SaveMultiResolutionIco(args[1], args.Length >= 3 ? args[2] : null);
            return;
        }

        uint activateMsg = NativeMethods.RegisterWindowMessageW(ActivateMsgName);
        bool isRelaunch = args.Any(a => string.Equals(a, "--relaunch", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            bool acquired = false;
            if (isRelaunch)
            {
                try { acquired = mutex.WaitOne(5000); }
                catch (AbandonedMutexException) { acquired = true; }
            }

            if (!acquired)
            {
                // FR-02: Bring existing window to the foreground
                nint existing = NativeMethods.FindWindowW(null, "DropWipe");
                if (existing != nint.Zero)
                {
                    if (NativeMethods.IsIconic(existing))
                        NativeMethods.ShowWindow(existing, NativeMethods.SW_RESTORE);
                    NativeMethods.SetForegroundWindow(existing);
                    NativeMethods.PostMessageW(existing, (int)activateMsg, 0, 0);
                }
                else if (activateMsg != 0)
                {
                    NativeMethods.PostMessageW(NativeMethods.HWND_BROADCAST, (int)activateMsg, 0, 0);
                }
                return;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

#pragma warning disable WFO5001
        Application.SetDefaultVisualStylesMode(VisualStylesMode.Net11);
        Application.SetDefaultFormRevealMode(FormRevealMode.Deferred);
#pragma warning restore WFO5001

        var store = new SettingsStore();
        AppSettings settings = store.Load();

        AppLocalizer.SetLanguage(settings.Language);
        ThemeManager.Apply(settings.Theme);

#pragma warning disable WFO5001
        Application.SystemVisualSettingsChanged += (_, _) =>
        {
            ThemeManager.Apply(settings.Theme);
        };
#pragma warning restore WFO5001

        // FR-28: Clean up any leftover ~DropWipe.tmp from previous abnormal exits
        Task.Run(FreeSpaceWiper.CleanupLeftoverTempFolders);

        using var form = new MainForm(settings, store, activateMsg);
        Application.Run(form);
    }
}

