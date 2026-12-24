using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace TodayPanelSetup;

static class Program
{
    public const string AppVersion = "1.1.0";
    public const string AppName = "今日日程";
    public const string ExeName = "TodayPanel.exe";
    const string PayloadResource = "payload.zip";

    public static string DefaultInstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TodayPanel");

    public static string OldDesktopDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "TodayPanel-1.0.0-win-x64");

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        // 验收用：只解压到指定目录，不结束进程、不建快捷方式、不删旧版、不启动
        var sandbox = Environment.GetEnvironmentVariable("TP_SETUP_SANDBOX");
        if (!string.IsNullOrEmpty(sandbox))
        {
            try
            {
                Install(sandbox, out _);
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "tp-setup-sandbox-error.txt"), ex.ToString()); } catch { }
                return 1;
            }
        }

        Application.Run(new SetupForm());
        return 0;
    }

    public static void Install(string installDir, out string report)
    {
        var sb = new StringBuilder();
        foreach (var p in Process.GetProcessesByName("TodayPanel"))
        {
            try
            {
                p.Kill();
                p.WaitForExit(3000);
                sb.AppendLine("已关闭运行中的 TodayPanel (PID " + p.Id + ")");
            }
            catch
            {
                // 忽略关不掉的进程，后面解压会报错提示
            }
        }

        Directory.CreateDirectory(installDir);
        foreach (var f in Directory.GetFiles(installDir))
        {
            try { File.Delete(f); } catch { }
        }
        foreach (var d in Directory.GetDirectories(installDir))
        {
            try { Directory.Delete(d, true); } catch { }
        }

        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource)
            ?? throw new InvalidOperationException("安装包缺少程序载荷"))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            archive.ExtractToDirectory(installDir, overwriteFiles: true);
        }

        if (!File.Exists(Path.Combine(installDir, ExeName)))
            throw new InvalidOperationException("解压后未找到 " + ExeName);
        sb.AppendLine("已安装到 " + installDir);
        report = sb.ToString();
    }

    public static void CreateShortcut(string lnkPath, string target, string workingDir)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell 不可用");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic sc = shell.CreateShortcut(lnkPath);
        sc.TargetPath = target;
        sc.WorkingDirectory = workingDir;
        sc.IconLocation = target + ",0";
        sc.Description = AppName + " " + AppVersion;
        sc.Save();
    }

    public static string? TryRemoveOldVersion()
    {
        if (!Directory.Exists(OldDesktopDir)) return null;
        if (!File.Exists(Path.Combine(OldDesktopDir, ExeName))) return null;
        try
        {
            Directory.Delete(OldDesktopDir, true);
            return "已删除旧版文件夹：" + OldDesktopDir;
        }
        catch (Exception ex)
        {
            return "旧版文件夹删除失败（可手动删除）：" + ex.Message;
        }
    }

    public static bool IsSafeInstallDir(string dir, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathRooted(dir))
        {
            error = "请填写完整的安装路径。";
            return false;
        }
        string full;
        try { full = Path.GetFullPath(dir); }
        catch
        {
            error = "安装路径无效，请重新选择。";
            return false;
        }
        if (full.Length <= 3 && full.EndsWith(":\\", StringComparison.Ordinal))
        {
            error = "不能直接安装到磁盘根目录，请选择一个文件夹。";
            return false;
        }
        if (Directory.Exists(full))
        {
            var entries = Directory.GetFileSystemEntries(full);
            if (entries.Length > 0 && !File.Exists(Path.Combine(full, ExeName)))
            {
                error = "所选文件夹不是空的，也不是已有的今日日程安装目录。\n请选择一个空文件夹，或保持默认位置。";
                return false;
            }
        }
        return true;
    }
}

sealed class SetupForm : Form
{
    readonly TextBox _dir = new();
    readonly Button _browse = new();
    readonly CheckBox _desktop = new();
    readonly CheckBox _startMenu = new();
    readonly CheckBox _start = new();
    readonly CheckBox _removeOld = new();
    readonly Label _status = new();
    readonly Button _install = new();
    readonly Button _cancel = new();
    readonly bool _hasOld;
    bool _busy;

    public SetupForm()
    {
        Text = Program.AppName + " " + Program.AppVersion + " 安装程序";
        ClientSize = new Size(540, 368);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Color.White;

        var title = new Label
        {
            Text = Program.AppName + " " + Program.AppVersion,
            Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
            Location = new Point(24, 18),
            AutoSize = true,
        };
        Controls.Add(title);

        var desc = new Label
        {
            Text = "安装位置（无需管理员权限；旧版数据会自动保留并升级）：",
            Location = new Point(24, 62),
            AutoSize = true,
            ForeColor = Color.DimGray,
        };
        Controls.Add(desc);

        _dir.Text = Program.DefaultInstallDir;
        _dir.Location = new Point(24, 86);
        _dir.Width = 400;
        Controls.Add(_dir);

        _browse.Text = "浏览…";
        _browse.Location = new Point(432, 84);
        _browse.Size = new Size(84, 27);
        _browse.Click += (_, _) => BrowseFolder();
        Controls.Add(_browse);

        _desktop.Text = "创建桌面快捷方式";
        _desktop.Checked = true;
        _desktop.Location = new Point(24, 128);
        _desktop.Width = 492;
        Controls.Add(_desktop);

        _startMenu.Text = "创建开始菜单快捷方式";
        _startMenu.Checked = true;
        _startMenu.Location = new Point(24, 156);
        _startMenu.Width = 492;
        Controls.Add(_startMenu);

        _start.Text = "安装完成后立即启动";
        _start.Checked = true;
        _start.Location = new Point(24, 184);
        _start.Width = 492;
        Controls.Add(_start);

        _hasOld = Directory.Exists(Program.OldDesktopDir) && File.Exists(Path.Combine(Program.OldDesktopDir, Program.ExeName));
        _removeOld.Text = "删除旧版文件夹（桌面\\TodayPanel-1.0.0-win-x64）";
        _removeOld.Checked = _hasOld;
        _removeOld.Location = new Point(24, 212);
        _removeOld.Width = 492;
        _removeOld.Visible = _hasOld;
        Controls.Add(_removeOld);

        _status.Location = new Point(24, 246);
        _status.Size = new Size(492, 48);
        _status.ForeColor = Color.DimGray;
        _status.Text = "将关闭正在运行的旧版进程并覆盖安装程序文件，不会删除您的任务、日记与目标数据。";
        Controls.Add(_status);

        _install.Text = "安装";
        _install.Location = new Point(318, 316);
        _install.Size = new Size(98, 34);
        _install.Click += (_, _) => StartInstall();
        Controls.Add(_install);

        _cancel.Text = "取消";
        _cancel.Location = new Point(426, 316);
        _cancel.Size = new Size(90, 34);
        _cancel.Click += (_, _) => Close();
        Controls.Add(_cancel);

        AcceptButton = _install;
        CancelButton = _cancel;
        FormClosing += (_, e) =>
        {
            if (_busy) e.Cancel = true;
        };
    }

    void BrowseFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择今日日程的安装位置（空文件夹或已有安装的文件夹）",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        string cur = _dir.Text.Trim();
        try
        {
            if (Directory.Exists(cur)) dlg.SelectedPath = cur;
            else
            {
                var parent = Path.GetDirectoryName(cur);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) dlg.SelectedPath = parent;
            }
        }
        catch
        {
            // 忽略无效初始路径
        }
        if (dlg.ShowDialog(this) == DialogResult.OK)
            _dir.Text = dlg.SelectedPath;
    }

    void StartInstall()
    {
        string raw = _dir.Text.Trim();
        if (!Program.IsSafeInstallDir(raw, out string? err))
        {
            MessageBox.Show(this, err, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string installDir;
        try { installDir = Path.GetFullPath(raw); }
        catch
        {
            MessageBox.Show(this, "安装位置无效，请重新选择。", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // 安装前的小彩蛋
        var ok = MessageBox.Show(this, "生日快乐！\n\n点击“确定”开始安装。", Program.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (ok != DialogResult.OK) return;

        _busy = true;
        _install.Enabled = false;
        _cancel.Enabled = false;
        _dir.Enabled = false;
        _browse.Enabled = false;
        _desktop.Enabled = _startMenu.Enabled = _start.Enabled = _removeOld.Enabled = false;
        _status.Text = "正在安装，请稍候…";
        bool desktop = _desktop.Checked, startMenu = _startMenu.Checked, startApp = _start.Checked, removeOld = _removeOld.Checked;

        Task.Run(() =>
        {
            try
            {
                Program.Install(installDir, out string report);
                BeginInvoke(new Action(() =>
                {
                    var sb = new StringBuilder(report);
                    string exePath = Path.Combine(installDir, Program.ExeName);
                    try
                    {
                        if (desktop)
                        {
                            Program.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Program.AppName + ".lnk"), exePath, installDir);
                            sb.AppendLine("已创建桌面快捷方式");
                        }
                        if (startMenu)
                        {
                            Program.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Program.AppName + ".lnk"), exePath, installDir);
                            sb.AppendLine("已创建开始菜单快捷方式");
                        }
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine("创建快捷方式失败：" + ex.Message);
                    }
                    if (removeOld)
                    {
                        var r = Program.TryRemoveOldVersion();
                        if (r != null) sb.AppendLine(r);
                    }
                    sb.AppendLine("安装完成。");
                    _status.Text = "安装完成";
                    _busy = false;
                    MessageBox.Show(this, sb.ToString(), Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    if (startApp)
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true, WorkingDirectory = installDir });
                        }
                        catch { }
                    }
                    Close();
                }));
            }
            catch (Exception ex)
            {
                BeginInvoke(new Action(() =>
                {
                    _busy = false;
                    _status.Text = "安装失败：" + ex.Message;
                    _install.Enabled = true;
                    _cancel.Enabled = true;
                    _dir.Enabled = true;
                    _browse.Enabled = true;
                    _desktop.Enabled = _startMenu.Enabled = _start.Enabled = _removeOld.Enabled = true;
                    MessageBox.Show(this, ex.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }));
            }
        });
    }
}
