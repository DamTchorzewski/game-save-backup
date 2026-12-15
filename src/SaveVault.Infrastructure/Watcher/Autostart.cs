using System.Diagnostics;
using System.Runtime.Versioning;

using Microsoft.Win32;

namespace SaveVault.Infrastructure.Watcher;

/// <summary>Starting the watcher when the user logs in.</summary>
public interface IAutostart
{
    bool IsEnabled { get; }

    void Enable(string executable);

    void Disable();
}

public static class Autostarts
{
    public static IAutostart ForCurrentUser() => OperatingSystem.IsWindows()
        ? new WindowsAutostart()
        : new SystemdAutostart(SystemdAutostart.UnitFolderForCurrentUser(), new SystemctlRunner());
}

/// <summary>Windows: a value under the user's <c>Run</c> key; no admin rights, removed by Disable.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAutostart : IAutostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "SaveVault Watcher";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string;
        }
    }

    public void Enable(string executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(Name, $"\"{executable}\"");
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(Name, throwOnMissingValue: false);
    }
}

/// <summary>Runs <c>systemctl --user</c>; a port so the unit handling is tested without systemd.</summary>
public interface ISystemctl
{
    void Run(params string[] arguments);
}

internal sealed class SystemctlRunner : ISystemctl
{
    public void Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("systemctl") { UseShellExecute = false };
        start.ArgumentList.Add("--user");
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            process?.WaitForExit(10_000);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No systemd (some distributions, containers): the unit file stays for a manual start.
        }
    }
}

/// <summary>
/// Linux and the Steam Deck: a systemd user service, so the watcher runs in Desktop Mode and in Game Mode alike.
/// </summary>
public sealed class SystemdAutostart(string unitFolder, ISystemctl systemctl) : IAutostart
{
    public const string UnitName = "savevault-watcher.service";

    private string UnitPath => Path.Combine(unitFolder, UnitName);

    public bool IsEnabled => File.Exists(UnitPath);

    public static string UnitFolderForCurrentUser()
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return Path.Combine(string.IsNullOrEmpty(config)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : config, "systemd", "user");
    }

    public static string Unit(string executable) => $"""
        [Unit]
        Description=SaveVault watcher: backs up game saves when a game closes

        [Service]
        ExecStart="{executable}"
        Restart=on-failure
        RestartSec=30
        Nice=10
        IOSchedulingClass=idle

        [Install]
        WantedBy=default.target

        """;

    public void Enable(string executable)
    {
        Directory.CreateDirectory(unitFolder);
        File.WriteAllText(UnitPath, Unit(executable));
        systemctl.Run("daemon-reload");
        systemctl.Run("enable", "--now", UnitName);
    }

    public void Disable()
    {
        systemctl.Run("disable", "--now", UnitName);
        File.Delete(UnitPath);
        systemctl.Run("daemon-reload");
    }
}
