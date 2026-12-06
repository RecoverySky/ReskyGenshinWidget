using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// 通过当前用户的 Run 键管理开机启动，不依赖管理员权限。
/// 优先 reg.exe（受限环境里 .NET 注册表写入可能被拒绝），失败再退回启动文件夹。
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "GenshinWidget";

    private static string ValueName =>
        AppInfo.IsPortable ? "ReskyGenshinWidgetPortable" : "ReskyGenshinWidget";

    public static string ExecutablePath
    {
        get
        {
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath)
                && !string.Equals(Path.GetFileName(processPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                return processPath;
            }

            return Path.Combine(AppContext.BaseDirectory, "ReskyGenshinWidget.exe");
        }
    }

    private static string StartupFolder =>
        Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    private static string ShortcutPath => Path.Combine(StartupFolder, $"{ValueName}.lnk");

    private static string CommandPath => Path.Combine(StartupFolder, $"{ValueName}.cmd");

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return File.Exists(ShortcutPath) || File.Exists(CommandPath);
        }
    }

    /// <summary>返回 null 表示成功，否则返回可展示的错误。</summary>
    public static string? Apply(bool enabled)
    {
        TryDeleteLegacyStartup();
        var runError = TrySetRunValue(enabled);
        if (runError is null)
        {
            TryDelete(ShortcutPath);
            TryDelete(CommandPath);
            return null;
        }

        try
        {
            if (!enabled)
            {
                TryDelete(ShortcutPath);
                TryDelete(CommandPath);
                return null;
            }

            Directory.CreateDirectory(StartupFolder);
            try
            {
                CreateShortcut();
                TryDelete(CommandPath);
            }
            catch
            {
                CreateCommandFallback();
            }

            return null;
        }
        catch (Exception ex)
        {
            return $"{runError}；启动文件夹备用方案也失败：{ex.Message}";
        }
    }

    private static void TryDeleteLegacyStartup()
    {
        TryDelete(Path.Combine(StartupFolder, "GenshinWidget.lnk"));
        TryDelete(Path.Combine(StartupFolder, "GenshinWidget.cmd"));

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "reg.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            startInfo.ArgumentList.Add("delete");
            startInfo.ArgumentList.Add(RunKeyPath);
            startInfo.ArgumentList.Add("/v");
            startInfo.ArgumentList.Add(LegacyValueName);
            startInfo.ArgumentList.Add("/f");
            using var process = Process.Start(startInfo);
            process?.WaitForExit(2000);
        }
        catch
        {
            // 旧值不存在或权限不足都不影响新值写入。
        }
    }

    private static string? TrySetRunValue(bool enabled)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "reg.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            startInfo.ArgumentList.Add(enabled ? "add" : "delete");
            startInfo.ArgumentList.Add(RunKeyPath);
            startInfo.ArgumentList.Add("/v");
            startInfo.ArgumentList.Add(ValueName);

            if (enabled)
            {
                startInfo.ArgumentList.Add("/t");
                startInfo.ArgumentList.Add("REG_SZ");
                startInfo.ArgumentList.Add("/d");
                startInfo.ArgumentList.Add($"\"{ExecutablePath}\"");
            }

            startInfo.ArgumentList.Add("/f");

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return "无法启动 reg.exe";
            }

            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 进程已经退出。
                }

                return "写入开机启动项超时";
            }

            if (process.ExitCode == 0)
            {
                return null;
            }

            // 某些受限父进程会让 reg.exe 继承受限令牌；经 ShellExecute 走资源管理器令牌再试一次。
            var shellError = TryShellRun(enabled);
            if (shellError is null)
            {
                return null;
            }

            var error = process.StandardError.ReadToEnd().Trim();
            return string.IsNullOrWhiteSpace(error)
                ? $"reg.exe 返回 {process.ExitCode}；{shellError}"
                : $"reg.exe 返回 {process.ExitCode}：{error}；{shellError}";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string? TryShellRun(bool enabled)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = BuildRegArguments(enabled),
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return "ShellExecute 无法启动 reg.exe";
            }

            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 进程已经退出。
                }

                return "ShellExecute 写入超时";
            }

            return process.ExitCode == 0 ? null : $"ShellExecute reg.exe 返回 {process.ExitCode}";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string BuildRegArguments(bool enabled)
    {
        var value = enabled ? $"/d \"\\\"{ExecutablePath}\\\"\"" : string.Empty;
        return enabled
            ? $"add \"{RunKeyPath}\" /v {ValueName} /t REG_SZ {value} /f"
            : $"delete \"{RunKeyPath}\" /v {ValueName} /f";
    }

    private static void CreateShortcut()
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("当前系统不支持 WScript.Shell");
        dynamic? shell = null;
        dynamic? shortcut = null;

        try
        {
            shell = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("无法创建 WScript.Shell");
            shortcut = shell.CreateShortcut(ShortcutPath);
            shortcut.TargetPath = ExecutablePath;
            shortcut.WorkingDirectory = AppContext.BaseDirectory;
            shortcut.IconLocation = ExecutablePath + ",0";
            shortcut.Description = "原神实时便笺";
            shortcut.Save();
        }
        finally
        {
            if (shortcut is not null)
            {
                Marshal.FinalReleaseComObject(shortcut);
            }

            if (shell is not null)
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    private static void CreateCommandFallback()
    {
        var command = "@echo off\r\nstart \"\" \"" + ExecutablePath + "\"\r\n";
        File.WriteAllText(CommandPath, command, new System.Text.UTF8Encoding(false));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 删除失败不阻塞；下次 Apply 会再次清理。
        }
    }
}
