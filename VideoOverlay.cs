using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class WinOverlay
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetMenu(IntPtr hWnd, IntPtr hMenu);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;

    private const int WS_CAPTION = 0x00C00000;
    private const int WS_THICKFRAME = 0x00040000;
    private const int WS_BORDER = 0x00800000;

    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private const uint LWA_ALPHA = 0x00000002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_FRAMECHANGED = 0x0020;

    public static void Apply(IntPtr hwnd, byte alpha, bool isGhost)
    {
        SetMenu(hwnd, IntPtr.Zero);

        int style = GetWindowLong(hwnd, GWL_STYLE);
        if (isGhost)
        {
            style &= ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER);
        }
        else
        {
            style &= ~WS_CAPTION;
            style |= WS_THICKFRAME;
        }
        SetWindowLong(hwnd, GWL_STYLE, style);

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;
        if (isGhost)
        {
            exStyle |= WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~WS_EX_TRANSPARENT;
        }
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);

        SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
        SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_FRAMECHANGED);
    }
}

internal sealed class PlayerInfo
{
    public string Name;
    public string Path;
    public Func<string, string> BuildArgs;
}

internal sealed class OpacityPreset
{
    public string Label;
    public byte Alpha;
}

internal sealed class OverlayContext : ApplicationContext
{
    private static readonly OpacityPreset[] Presets =
    {
        new OpacityPreset { Label = "20%", Alpha = 51 },
        new OpacityPreset { Label = "40%", Alpha = 102 },
        new OpacityPreset { Label = "65%", Alpha = 166 },
        new OpacityPreset { Label = "90%", Alpha = 230 }
    };

    private readonly PlayerInfo _player;
    private readonly Process _process;
    private readonly IntPtr _hwnd;
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _itemOpacity;
    private readonly ToolStripMenuItem _itemMove;
    private readonly System.Windows.Forms.Timer _watchTimer;

    private int _presetIndex = 1; // старт с 40%
    private bool _isGhost = true;
    private IntPtr _iconHandle = IntPtr.Zero;
    private bool _exiting;

    public OverlayContext(PlayerInfo player, Process process, IntPtr hwnd)
    {
        _player = player;
        _process = process;
        _hwnd = hwnd;

        WinOverlay.Apply(_hwnd, Presets[_presetIndex].Alpha, _isGhost);

        _menu = new ContextMenuStrip();
        _itemOpacity = new ToolStripMenuItem();
        _itemMove = new ToolStripMenuItem();
        var itemExit = new ToolStripMenuItem("Закрыть плеер и выйти");

        _itemOpacity.Click += delegate { CycleOpacity(); };
        _itemMove.Click += delegate { ToggleMode(); };
        itemExit.Click += delegate { CleanupAndExit(); };

        _menu.Items.Add(_itemOpacity);
        _menu.Items.Add(_itemMove);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(itemExit);

        _trayIcon = new NotifyIcon
        {
            Visible = true,
            ContextMenuStrip = _menu
        };
        _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                CycleOpacity();
            }
        };

        _watchTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _watchTimer.Tick += delegate
        {
            if (_process.HasExited)
            {
                CleanupAndExit();
            }
        };
        _watchTimer.Start();

        UpdateUi();
    }

    private void CycleOpacity()
    {
        _presetIndex = (_presetIndex + 1) % Presets.Length;
        WinOverlay.Apply(_hwnd, Presets[_presetIndex].Alpha, _isGhost);
        UpdateUi();
    }

    private void ToggleMode()
    {
        _isGhost = !_isGhost;
        WinOverlay.Apply(_hwnd, Presets[_presetIndex].Alpha, _isGhost);
        UpdateUi();
    }

    private void UpdateUi()
    {
        OpacityPreset preset = Presets[_presetIndex];
        _itemOpacity.Text = "Прозрачность: " + preset.Label + " (следующий шаг)";
        _itemMove.Text = _isGhost
            ? "Режим перетаскивания (сейчас: сквозь окно)"
            : "Закрепить обратно (сейчас: можно двигать)";

        string tip = _player.Name + " — " + preset.Label + " | ЛКМ: прозрачность";
        _trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

        Icon oldIcon = _trayIcon.Icon;
        IntPtr oldHandle = _iconHandle;

        IntPtr newHandle;
        _trayIcon.Icon = CreateTrayIcon(preset.Label.Replace("%", ""), out newHandle);
        _iconHandle = newHandle;

        if (oldIcon != null) oldIcon.Dispose();
        if (oldHandle != IntPtr.Zero) WinOverlay.DestroyIcon(oldHandle);
    }

    private static Icon CreateTrayIcon(string text, out IntPtr handle)
    {
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp))
        using (var pen = new Pen(Color.FromArgb(120, 190, 255), 2))
        using (var font = new Font("Segoe UI", 11, FontStyle.Bold))
        using (var brush = new SolidBrush(Color.White))
        using (var format = new StringFormat())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(32, 32, 36));
            g.DrawRectangle(pen, 1, 1, 29, 29);

            format.Alignment = StringAlignment.Center;
            format.LineAlignment = StringAlignment.Center;
            g.DrawString(text, font, brush, new RectangleF(0, 0, 32, 32), format);

            handle = bmp.GetHicon();
            return Icon.FromHandle(handle);
        }
    }

    private void CleanupAndExit()
    {
        if (_exiting) return;
        _exiting = true;

        _watchTimer.Stop();
        _trayIcon.Visible = false;

        if (_trayIcon.Icon != null) _trayIcon.Icon.Dispose();
        if (_iconHandle != IntPtr.Zero)
        {
            WinOverlay.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }

        _trayIcon.Dispose();
        _menu.Dispose();
        _watchTimer.Dispose();

        try
        {
            if (!_process.HasExited)
            {
                _process.CloseMainWindow();
                if (!_process.WaitForExit(1500))
                {
                    _process.Kill();
                }
            }
        }
        catch
        {
        }

        ExitThread();
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        PlayerInfo player = FindPlayer();
        if (player == null)
        {
            MessageBox.Show(
                "Не найден классический Win32-проигрыватель. Установите MPC-HC, mpv, VLC или назначьте плеер для .mp4/.mkv.",
                "Видео-оверлей",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            return;
        }

        string mediaPath = args.Length > 0 && File.Exists(args[0]) ? args[0] : PickFile(player.Name);
        if (string.IsNullOrEmpty(mediaPath)) return;

        var startInfo = new ProcessStartInfo
        {
            FileName = player.Path,
            Arguments = player.BuildArgs(mediaPath),
            UseShellExecute = false
        };

        Process proc = Process.Start(startInfo);
        if (proc == null) return;

        IntPtr hwnd = WaitMainWindow(proc, 15);
        if (hwnd == IntPtr.Zero)
        {
            MessageBox.Show(
                "Не удалось получить окно " + player.Name + ". UWP-плееры и уже запущенный single-instance плеер не подходят.",
                "Видео-оверлей",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        Thread.Sleep(400);
        Application.Run(new OverlayContext(player, proc, hwnd));
    }

    private static string PickFile(string playerName)
    {
        using (var dialog = new OpenFileDialog())
        {
            dialog.Title = "Выберите файл (" + playerName + ")";
            dialog.Filter = "Видео и аудио|*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.webm;*.mp3;*.flac|Все файлы|*.*";
            return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
        }
    }

    private static IntPtr WaitMainWindow(Process proc, int timeoutSeconds)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited) return IntPtr.Zero;
            proc.Refresh();
            if (proc.MainWindowHandle != IntPtr.Zero) return proc.MainWindowHandle;
            Thread.Sleep(100);
        }
        return IntPtr.Zero;
    }

    private static PlayerInfo FindPlayer()
    {
        foreach (string ext in new[] { ".mp4", ".mkv" })
        {
            string associated = FindByExtension(ext);
            if (associated != null) return BuildPlayerInfo(associated);
        }

        string[] knownExes =
        {
            "mpc-hc64.exe", "mpc-hc.exe",
            "mpc-be64.exe", "mpc-be.exe",
            "mpv.exe",
            "vlc.exe",
            "PotPlayerMini64.exe", "PotPlayerMini.exe",
            "smplayer.exe",
            "wmplayer.exe"
        };

        foreach (string exe in knownExes)
        {
            string found = FindInPath(exe) ?? FindInAppPaths(exe);
            if (found != null) return BuildPlayerInfo(found);
        }

        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var fallbackPaths = new List<string>
        {
            Path.Combine(pf, @"MPC-HC\mpc-hc64.exe"),
            Path.Combine(pf, @"K-Lite Codec Pack\MPC-HC64\mpc-hc64.exe"),
            Path.Combine(pf86, @"K-Lite Codec Pack\MPC-HC64\mpc-hc64.exe"),
            Path.Combine(pf, @"MPC-BE x64\mpc-be64.exe"),
            Path.Combine(pf, @"mpv\mpv.exe"),
            Path.Combine(localAppData, @"Programs\mpv\mpv.exe"),
            Path.Combine(pf, @"VideoLAN\VLC\vlc.exe"),
            Path.Combine(pf86, @"VideoLAN\VLC\vlc.exe"),
            Path.Combine(pf, @"DAUM\PotPlayer\PotPlayerMini64.exe")
        };

        foreach (string path in fallbackPaths)
        {
            if (File.Exists(path)) return BuildPlayerInfo(path);
        }

        return null;
    }

    private static PlayerInfo BuildPlayerInfo(string exePath)
    {
        string file = Path.GetFileName(exePath).ToLowerInvariant();
        Func<string, string> buildArgs = f => "\"" + f + "\"";
        string name = Path.GetFileNameWithoutExtension(exePath);

        if (file.StartsWith("mpc-hc") || file.StartsWith("mpc-be"))
        {
            name = file.StartsWith("mpc-hc") ? "MPC-HC" : "MPC-BE";
            buildArgs = f => "\"" + f + "\" /play /nofocus";
        }
        else if (file == "mpv.exe")
        {
            name = "mpv";
            buildArgs = f => "--no-border --ontop \"" + f + "\"";
        }
        else if (file == "vlc.exe")
        {
            name = "VLC";
            buildArgs = f => "--no-one-instance --qt-minimal-view --no-video-title-show \"" + f + "\"";
        }
        else if (file.StartsWith("potplayermini"))
        {
            name = "PotPlayer";
        }

        return new PlayerInfo
        {
            Name = name,
            Path = exePath,
            BuildArgs = buildArgs
        };
    }

    private static string FindByExtension(string ext)
    {
        string progId = null;
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice"))
        {
            if (key != null) progId = key.GetValue("ProgId") as string;
        }

        if (string.IsNullOrEmpty(progId))
        {
            using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(ext))
            {
                if (key != null) progId = key.GetValue(null) as string;
            }
        }

        if (string.IsNullOrEmpty(progId)) return null;

        using (RegistryKey cmdKey = Registry.ClassesRoot.OpenSubKey(progId + @"\shell\open\command"))
        {
            string cmd = cmdKey != null ? cmdKey.GetValue(null) as string : null;
            string exe = ExtractExePath(cmd);
            if (exe == null) return null;

            string lower = exe.ToLowerInvariant();
            if (lower.Contains(@"\windowsapps\") || lower.EndsWith("launchwinapp.exe"))
            {
                return null;
            }

            return File.Exists(exe) ? exe : null;
        }
    }

    private static string FindInAppPaths(string exeName)
    {
        string subKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exeName;
        foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using (RegistryKey key = root.OpenSubKey(subKey))
            {
                string raw = key != null ? key.GetValue(null) as string : null;
                string exe = ExtractExePath(raw);
                if (exe != null && File.Exists(exe)) return exe;
            }
        }
        return null;
    }

    private static string FindInPath(string exeName)
    {
        string pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;

        foreach (string dir in pathEnv.Split(';'))
        {
            string trimmed = dir.Trim().Trim('"');
            if (string.IsNullOrEmpty(trimmed)) continue;
            string full = Path.Combine(trimmed, exeName);
            if (File.Exists(full)) return full;
        }
        return null;
    }

    private static string ExtractExePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        Match m = Regex.Match(raw, "^\\s*\"([^\"]+\\.exe)\"|\\s*(\\S+\\.exe)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
    }
}
