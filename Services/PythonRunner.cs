using System.Diagnostics;
using System.IO;
using System.Text;

namespace TodayPanel.Services;

internal static class PythonRunner
{
    static string? Locate()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(p => p.Trim().Trim('"'))
            .Where(p => Path.IsPathFullyQualified(p) && !p.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase));
        foreach (string path in paths)
            if (File.Exists(Path.Combine(path, "python.exe"))) return Path.Combine(path, "python.exe");
        foreach (string root in new[] { Path.Combine(local, "Python"), Path.Combine(local, "Programs", "Python"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string path in Directory.GetDirectories(root, "python*").OrderDescending())
                if (File.Exists(Path.Combine(path, "python.exe"))) return Path.Combine(path, "python.exe");
        }
        return null;
    }

    static async Task<string> Read(StreamReader reader, CancellationToken token)
    {
        var buffer = new char[2048];
        var result = new StringBuilder();
        bool clipped = false;
        int n;
        while ((n = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            int keep = Math.Min(32000 - result.Length, n);
            result.Append(buffer, 0, keep);
            clipped |= keep < n;
        }
        return result + (clipped ? "\n…输出已截断" : "");
    }

    public static async Task<string> Run(string code, CancellationToken token)
    {
        var python = Locate();
        if (python == null) return "未找到本机 Python 3，请检查 Python 安装位置和 PATH。";
        var workingDir = Directory.CreateDirectory(Path.Combine(AppPaths.DataDir, "Python")).FullName;
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(python, "-I -B -X utf8 -u -")
            {
                WorkingDirectory = workingDir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
        token.ThrowIfCancellationRequested();
        process.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var registration = timeout.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        try
        {
            var output = Read(process.StandardOutput, timeout.Token);
            var error = Read(process.StandardError, timeout.Token);
            await process.StandardInput.WriteAsync(code.AsMemory(), timeout.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            string text = (await output + "\n" + await error).TrimEnd();
            return text.Length == 0 ? $"运行结束，退出码 {process.ExitCode}" : text;
        }
        catch (Exception) when (timeout.IsCancellationRequested)
        {
            return token.IsCancellationRequested ? "已停止" : "运行超过 30 秒，已停止。";
        }
    }
}
