using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;
using TodayPanel.Services;

namespace TodayPanelSetup;

static class Program
{
    public static readonly string AppVersion = typeof(Program).Assembly.GetName().Version!.ToString(3);
    public const string AppName = "今日日程";
    public const string ExeName = "TodayPanel.exe";
    const string PayloadResource = "payload.zip";

    public static string DefaultInstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TodayPanel");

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
                Install(sandbox);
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

    public static void Install(string installDir, IProgress<int>? progress = null)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource)
            ?? throw new InvalidOperationException("安装包缺少程序载荷");
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        if (archive.GetEntry(ExeName) == null) throw new InvalidOperationException("安装包缺少主程序");
        Directory.CreateDirectory(installDir);
        int done = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Length != 0)
            {
                string path = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                if (Path.GetRelativePath(installDir, path).StartsWith("..") || Path.IsPathRooted(entry.FullName))
                    throw new InvalidDataException("安装包路径无效");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, overwrite: true);
            }
            progress?.Report(++done * 100 / archive.Entries.Count);
        }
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

    public static bool IsSafeInstallDir(string dir, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir))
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
    readonly Button _browse = Wizard.Action("浏览…", 698, 126, 86);
    readonly CheckBox _desktop = new();
    readonly CheckBox _startMenu = new();
    readonly CheckBox _start = new();
    readonly CheckBox _autoStart = new();
    readonly bool _wasAutoStart = AutoStart.IsEnabled();
    readonly Label _status = Wizard.Caption("日程和笔记保存在本机，升级时会保留。", 280, 69, 9.5f);
    readonly Button _install = Wizard.Action("安装", 658, 352, 126, true);
    readonly Button _cancel = Wizard.Action("取消", 550, 352, 96);
    readonly ProgressBar _progress = new() { Bounds = new Rectangle(284, 327, 500, 5), Visible = false };
    readonly Label _heading = Wizard.Caption("安装今日日程", 277, 26, 18, true);
    bool _busy;

    public SetupForm()
    {
        Wizard.Prepare(this, Program.AppName + "  ·  安装向导", 822, 420);
        _dir.Text = Program.DefaultInstallDir;
        _dir.AccessibleName = "安装位置";
        _dir.BorderStyle = BorderStyle.None;
        _dir.Font = new Font("Segoe UI", 9f);
        _dir.SetBounds(8, 9, 386, 22);
        _dir.TabIndex = 0;
        var field = new Panel { Bounds = new Rectangle(284, 126, 404, 36), BorderStyle = BorderStyle.FixedSingle };
        field.Controls.Add(_dir);
        _browse.Click += (_, _) => BrowseFolder();
        void Option(CheckBox box, string title, int y)
        {
            box.Text = title;
            box.Checked = true;
            box.AutoSize = true;
            box.Location = new Point(285, y);
        }
        Option(_desktop, "创建桌面快捷方式", 219);
        Option(_startMenu, "添加到开始菜单", 252);
        Option(_autoStart, "开机自动启动", 219);
        _autoStart.Left = 535;
        _autoStart.Checked = _wasAutoStart;
        Option(_start, "安装完成后立即运行", 252);
        _start.Left = 535;
        var copyright = typeof(Program).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()!.Copyright;
        var notice = Wizard.Caption(copyright, 281, 294, 9);
        var details = new LinkLabel
        {
            Text = "版权说明", Location = new Point(694, 293), AutoSize = true,
            LinkColor = Wizard.Teal, ActiveLinkColor = Wizard.Ink, LinkBehavior = LinkBehavior.HoverUnderline
        };
        details.LinkClicked += (_, _) =>
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream("COPYRIGHT.txt")!;
            using var reader = new StreamReader(stream);
            MessageBox.Show(this, reader.ReadToEnd(), "版权与第三方组件", MessageBoxButtons.OK);
        };
        Controls.AddRange([notice, details, new Landscape(246, 420), _heading, _status,
            Wizard.Caption("安装位置", 280, 101, 10, true), field, _browse,
            Wizard.Caption("安装选项", 280, 185, 10, true), _desktop, _startMenu, _autoStart, _start,
            new Panel { Bounds = new Rectangle(284, 329, 500, 1), BackColor = Color.FromArgb(224, 234, 236) },
            _progress, _install, _cancel]);
        _progress.BringToFront();
        _install.Click += StartInstall;
        _cancel.Click += (_, _) => Close();
        ActiveControl = _install;
        AcceptButton = _install;
        CancelButton = _cancel;
        FormClosing += (_, e) => e.Cancel = _busy;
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

    async void StartInstall(object? sender, EventArgs e)
    {
        if (_busy) return;
        try
        {
            string raw = _dir.Text.Trim();
            if (!Program.IsSafeInstallDir(raw, out var error))
            {
                MessageBox.Show(this, error, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _dir.Focus();
                return;
            }
            string dir = Path.GetFullPath(raw);
            if (Process.GetProcessesByName("TodayPanel").Any(p =>
                _start.Checked || string.Equals(p.MainModule?.FileName, Path.Combine(dir, Program.ExeName), StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "请先从托盘退出正在运行的今日日程，再点击安装。", Program.AppName);
                return;
            }
            _busy = true;
            _install.Enabled = _cancel.Enabled = _dir.Enabled = _browse.Enabled = false;
            _desktop.Enabled = _startMenu.Enabled = _autoStart.Enabled = _start.Enabled = false;
            _status.Text = "正在写入程序文件…";
            _progress.Value = 0;
            _progress.Visible = true;
            var progress = new Progress<int>(value => { if (_busy) _progress.Value = value; });
            await Task.Run(() => Program.Install(dir, progress));
            string exe = Path.Combine(dir, Program.ExeName);
            try
            {
                foreach (var (option, folder) in new[] {
                    (_desktop, Environment.SpecialFolder.DesktopDirectory),
                    (_startMenu, Environment.SpecialFolder.Programs) })
                {
                    if (option.Checked)
                        Program.CreateShortcut(Path.Combine(Environment.GetFolderPath(folder), Program.AppName + ".lnk"), exe, dir);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "已安装，但快捷方式创建失败");
            }
            if ((_autoStart.Checked || _wasAutoStart) && !AutoStart.Set(_autoStart.Checked, exe))
                MessageBox.Show(this, "程序已安装，开机自启设置未保存。可在托盘菜单重试。", Program.AppName);
            _busy = false;
            foreach (Control c in Controls)
                c.Visible = c is Landscape || c == _heading || c == _status || c == _install || c == _cancel;
            _heading.Text = "安装完成";
            _status.Text = "今日日程已准备就绪。";
            var tips = Wizard.Caption("在主屏左上角停留两秒，或快速点击三次，打开面板。\n\n在面板下方记录备忘，点击“固定”保持展开。", 0, 0, 10);
            tips.Location = _dir.Parent!.Location;
            Controls.Add(tips);
            _install.Enabled = _cancel.Enabled = true;
            _cancel.Text = "关闭";
            _install.Text = "立即运行";
            _install.Click -= StartInstall;
            void Launch()
            {
                try
                {
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir });
                    _status.Text = "今日日程已启动，可从系统托盘打开。";
                    _install.Visible = false;
                    AcceptButton = _cancel;
                    _cancel.Focus();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "启动失败"); }
            }
            _install.Click += (_, _) => { Launch(); if (!_install.Visible) Close(); };
            _install.Focus();
            if (_start.Checked) Launch();
        }
        catch (Exception ex)
        {
            _busy = false;
            _progress.Visible = false;
            _status.Text = "请检查安装位置，退出旧版后重试。";
            _install.Enabled = _cancel.Enabled = _dir.Enabled = _browse.Enabled = true;
            _desktop.Enabled = _startMenu.Enabled = _autoStart.Enabled = _start.Enabled = true;
            MessageBox.Show(this, ex.Message, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
