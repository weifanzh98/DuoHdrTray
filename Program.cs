using System;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    private const string MutexName = "Local\\DuoHdrTray_SingleInstance";

    [STAThread]
    private static void Main()
    {
        bool created;
        using (Mutex mutex = new Mutex(true, MutexName, out created))
        {
            if (!created)
            {
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                System.IO.Directory.CreateDirectory(AppConfig.AppDir);
                AppConfig cfg = AppConfig.Load();
                Logger.Info("start mode=" + AppConfig.ModeToString(cfg.Mode)
                    + " AutoApply=" + (cfg.AutoApply ? "1" : "0"));
                TrayApp app = new TrayApp(cfg);
                Application.Run(app);
                Logger.Info("exit");
            }
            catch (Exception ex)
            {
                try { Logger.Error("fatal: " + ex); }
                catch { }
                MessageBox.Show(ex.Message, "DuoHdrTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
