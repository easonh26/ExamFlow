using System.ComponentModel;
using System.Diagnostics;

namespace quiz_sys.Services;

public sealed class FirewallService
{
    public async Task<(bool Success, string Message)> EnsureRuleAsync(int port)
    {
        if (port is < 1 or > 65535)
        {
            return (false, "連接埠不合法。");
        }

        var ruleName = $"ExamFlow TCP {port}";
        var command = $"netsh advfirewall firewall delete rule name=\"{ruleName}\" >nul 2>&1 & " +
                      $"netsh advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow " +
                      $"protocol=TCP localport={port} profile=any";

        try
        {
            var startInfo = new ProcessStartInfo("cmd.exe", $"/c {command}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return (false, "無法啟動防火牆設定程序。");
            }

            await process.WaitForExitAsync();
            return process.ExitCode == 0
                ? (true, $"已允許 TCP {port} 通過 Windows 防火牆。")
                : (false, $"防火牆規則設定失敗（代碼 {process.ExitCode}）。請改以系統管理員手動設定。");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "已取消系統管理員權限要求，防火牆規則未變更。");
        }
        catch (Exception ex)
        {
            return (false, "防火牆設定失敗：" + ex.Message);
        }
    }
}
