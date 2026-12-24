using System.IO;

namespace TodayPanel.Services;

/// <summary>本地诊断日志（仅本机、几个字节一行，用于排查唤起延迟 / 状态切换）。</summary>
public static class Diag
{
    static readonly object Gate = new();

    public static string LogPath { get; } = Path.Combine(AppPaths.DataDir, "diag.log");

    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > 64 * 1024) File.Delete(LogPath);
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}\r\n");
            }
        }
        catch
        {
            // ignore
        }
    }
}

public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TodayPanel");

    public static string ExePath => Environment.ProcessPath ?? "";
}
