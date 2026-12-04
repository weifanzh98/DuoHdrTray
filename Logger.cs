using System;
using System.IO;
using System.Text;

internal static class Logger
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new object();

    public static void Info(string msg) { Write("INFO", msg); }
    public static void Warn(string msg) { Write("WARN", msg); }
    public static void Error(string msg) { Write("ERR ", msg); }

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppConfig.AppDir);
                RotateIfNeeded();
                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} {1} {2}\r\n",
                    DateTime.Now, level, msg);
                File.AppendAllText(AppConfig.LogPath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // logging must never crash the tray
        }
    }

    private static void RotateIfNeeded()
    {
        if (!File.Exists(AppConfig.LogPath))
            return;
        FileInfo fi = new FileInfo(AppConfig.LogPath);
        if (fi.Length < MaxBytes)
            return;
        string bak = AppConfig.LogPath + ".1";
        if (File.Exists(bak))
            File.Delete(bak);
        File.Move(AppConfig.LogPath, bak);
    }
}
