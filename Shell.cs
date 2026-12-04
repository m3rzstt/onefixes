using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;

namespace Onefixes;

public enum Elev { No, TryFirst, Required }

public record ShellResult(int ExitCode, string Output, bool Cancelled = false);

/// <summary>Запуск системных команд. Повышение прав — только когда оно действительно нужно.</summary>
public static class Shell
{
    [DllImport("kernel32.dll")] static extern uint GetOEMCP();

    static Encoding _oem;
    static Encoding Oem
    {
        get
        {
            if (_oem == null)
            {
                try { _oem = Encoding.GetEncoding((int)GetOEMCP()); }
                catch { _oem = Encoding.UTF8; }
            }
            return _oem;
        }
    }

    public static bool IsAdmin
    {
        get
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    public static async Task<ShellResult> RunAsync(string cmd, Elev elev = Elev.No, CancellationToken ct = default)
    {
        if (elev == Elev.No || IsAdmin) return await Direct(cmd, ct);
        if (elev == Elev.TryFirst)
        {
            var r = await Direct(cmd, ct);
            if (r.ExitCode == 0) return r;
        }
        return await Elevated(cmd, ct);
    }

    static async Task<ShellResult> Direct(string cmd, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("cmd.exe", "/d /s /c \"" + cmd + "\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Oem,
            StandardErrorEncoding = Oem
        };
        using var p = Process.Start(psi);
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var text = ((await so) + "\n" + (await se)).Trim();
        ct.ThrowIfCancellationRequested();
        return new ShellResult(p.ExitCode, text);
    }

    static async Task<ShellResult> Elevated(string cmd, CancellationToken ct)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "onefixes_" + Guid.NewGuid().ToString("N") + ".txt");
        var psi = new ProcessStartInfo("cmd.exe", "/d /s /c \"(" + cmd + ") > \"" + tmp + "\" 2>&1\"")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        try
        {
            using var p = Process.Start(psi);
            await p.WaitForExitAsync(ct);
            string text = "";
            try { if (File.Exists(tmp)) text = File.ReadAllText(tmp, Oem); } catch { }
            return new ShellResult(p.ExitCode, text.Trim());
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ShellResult(-1, "", true);
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    /// <summary>Построчный вывод (для tracert). Колбэк вызывается в UI-потоке.</summary>
    public static async Task<int> StreamAsync(string cmd, Action<string> onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("cmd.exe", "/d /s /c \"" + cmd + "\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Oem
        };
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (s, e) =>
        {
            if (e.Data != null) Application.Current.Dispatcher.BeginInvoke(onLine, e.Data);
        };
        p.Start();
        p.BeginOutputReadLine();
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        await p.WaitForExitAsync();
        await Application.Current.Dispatcher.InvokeAsync(() => { });
        ct.ThrowIfCancellationRequested();
        return p.ExitCode;
    }
}
