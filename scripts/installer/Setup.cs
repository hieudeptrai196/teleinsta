// The installer. Compiled by build-installer.ps1 with the C# 5 compiler that is part of Windows,
// so it runs on any Windows 10 or 11 without installing anything first.
// Installs for the current user only. No administrator rights are needed.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Tin nhắn")]
[assembly: AssemblyProduct("Tin nhắn")]
[assembly: AssemblyVersion("1.0.0.0")]

internal static class Setup
{
    private const string Name = "Tin nhắn";
    private const string ProductKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Teleinsta";
    private const string ShowSignal = @"Local\Teleinsta.Show"; // See RunningApp.cs.
    private const string QuitSignal = @"Local\Teleinsta.Quit";

    private static readonly string LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        // "/target" and "/quiet" are for trying the installer out without touching the real installation.
        var quiet = args.Contains("/quiet");
        var at = Array.IndexOf(args, "/target");
        var custom = at >= 0;
        if (custom && (at + 1 >= args.Length || args[at + 1].Length == 0 || args[at + 1][0] == '/'))
        {
            return 3; // Never fall back to the real installation.
        }

        var target = custom ? Path.GetFullPath(args[at + 1]) : Path.Combine(LocalData, "Programs", "Teleinsta");
        try
        {
            return args.Contains("/uninstall") ? Uninstall(target, quiet, custom) : Install(target, quiet, custom);
        }
        catch (Exception e)
        {
            if (quiet)
            {
                Console.Error.WriteLine(e);
            }
            else
            {
                MessageBox.Show("Không làm được: " + e.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            return 1;
        }
    }

    private static int Install(string target, bool quiet, bool custom)
    {
        if (!quiet && MessageBox.Show(
            "Cài ứng dụng Tin nhắn cho tài khoản Windows này?\n\nNếu đã cài trước đó, bản cũ sẽ được thay. Tài khoản đã kết nối và cài đặt vẫn giữ nguyên.",
            Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
        {
            return 2;
        }

        if (!custom)
        {
            CloseRunningApp();
        }

        // The old version stays usable until the new one is completely unpacked.
        var fresh = target + ".new";
        var old = target + ".old";
        DeleteFolder(fresh);
        DeleteFolder(old);
        Directory.CreateDirectory(fresh);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip"))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            zip.ExtractToDirectory(fresh);
        }

        File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(fresh, "Uninstall.exe"), true);
        if (Directory.Exists(target))
        {
            MoveFolder(target, old);
        }

        try
        {
            MoveFolder(fresh, target);
        }
        catch
        {
            if (Directory.Exists(old))
            {
                MoveFolder(old, target);
            }

            throw;
        }

        DeleteFolder(old);
        if (custom)
        {
            return 0;
        }

        var program = Path.Combine(target, "Teleinsta.App.exe");
        foreach (var shortcut in Shortcuts())
        {
            CreateShortcut(shortcut, program);
        }

        using (var key = Registry.CurrentUser.CreateSubKey(ProductKey))
        {
            key.SetValue("DisplayName", Name);
            key.SetValue("DisplayVersion", "1.0");
            key.SetValue("InstallLocation", target);
            key.SetValue("UninstallString", "\"" + Path.Combine(target, "Uninstall.exe") + "\" /uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        if (!HasWebView())
        {
            MessageBox.Show(
                "Đã cài xong, nhưng máy này thiếu Microsoft Edge WebView2, phần cần để mở trang đăng nhập.\n\nHãy tải nó từ trang của Microsoft (tìm \"WebView2 Runtime\"), cài xong rồi mở ứng dụng.",
                Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (!quiet && MessageBox.Show("Đã cài xong. Mở ứng dụng ngay?", Name, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
        {
            Process.Start(new ProcessStartInfo(program) { WorkingDirectory = target });
        }

        return 0;
    }

    private static int Uninstall(string target, bool quiet, bool custom)
    {
        // A program cannot delete itself, so a copy in the temporary folder does the work.
        var self = Assembly.GetExecutingAssembly().Location;
        if (self.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            var copy = Path.Combine(Path.GetTempPath(), "uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(self, copy);
            Process.Start(new ProcessStartInfo(copy, "/uninstall" + (quiet ? " /quiet" : "") + (custom ? " /target \"" + target + "\"" : "")) { UseShellExecute = false });
            return 0;
        }

        if (!quiet && MessageBox.Show("Gỡ ứng dụng Tin nhắn khỏi máy này?", Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return 2;
        }

        if (!custom)
        {
            CloseRunningApp();
        }

        if (File.Exists(Path.Combine(target, "Teleinsta.App.exe")))
        {
            DeleteFolder(target);
        }

        if (custom)
        {
            return 0;
        }

        foreach (var shortcut in Shortcuts())
        {
            File.Delete(shortcut);
        }

        Registry.CurrentUser.DeleteSubKeyTree(ProductKey, false);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Teleinsta");
        if (!quiet && Directory.Exists(data) && MessageBox.Show(
            "Xóa luôn tài khoản đã kết nối, tin nhắn và ảnh lưu trên máy này?\n\nTin nhắn trên mạng không bị ảnh hưởng. Chọn Không nếu bạn sẽ cài lại.",
            Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
        {
            DeleteFolder(data);
        }

        if (!quiet)
        {
            MessageBox.Show("Đã gỡ xong.", Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        return 0;
    }

    private static string[] Shortcuts()
    {
        return new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"),
        };
    }

    private static void CreateShortcut(string path, string program)
    {
        // Windows Script Host cannot save a name with Vietnamese letters on every system, so it is renamed afterwards.
        var temporary = Path.Combine(Path.GetDirectoryName(path), "teleinsta-" + Guid.NewGuid().ToString("N") + ".lnk");
        var type = Type.GetTypeFromProgID("WScript.Shell");
        dynamic shell = Activator.CreateInstance(type);
        dynamic shortcut = shell.CreateShortcut(temporary);
        shortcut.TargetPath = program;
        shortcut.WorkingDirectory = Path.GetDirectoryName(program);
        shortcut.Save();
        File.Delete(path);
        File.Move(temporary, path);
    }

    private static void CloseRunningApp()
    {
        EventWaitHandle quit;
        if (EventWaitHandle.TryOpenExisting(QuitSignal, out quit))
        {
            using (quit)
            {
                quit.Set();
            }

            for (var i = 0; i < 60; i++)
            {
                EventWaitHandle running;
                if (!EventWaitHandle.TryOpenExisting(ShowSignal, out running))
                {
                    return;
                }

                running.Dispose();
                Thread.Sleep(250);
            }

            throw new IOException("ứng dụng đang chạy. Hãy bấm chuột phải vào biểu tượng ở khay hệ thống, chọn Thoát, rồi thử lại.");
        }
    }

    private static bool HasWebView()
    {
        const string client = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        return new[]
        {
            Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\" + client),
            Registry.LocalMachine.OpenSubKey(@"SOFTWARE\" + client),
            Registry.CurrentUser.OpenSubKey(@"Software\" + client),
        }.Any(k => k != null && !string.IsNullOrEmpty(k.GetValue("pv") as string) && (string)k.GetValue("pv") != "0.0.0.0");
    }

    // Antivirus often holds new files for a moment.
    private static void MoveFolder(string from, string to)
    {
        Retry(() => Directory.Move(from, to));
    }

    private static void DeleteFolder(string path)
    {
        Retry(() =>
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        });
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e)
            {
                if (attempt == 40 || !(e is IOException || e is UnauthorizedAccessException))
                {
                    throw;
                }

                Thread.Sleep(250);
            }
        }
    }
}
