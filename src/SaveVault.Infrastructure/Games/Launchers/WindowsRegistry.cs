using Microsoft.Win32;

namespace SaveVault.Infrastructure.Games.Launchers;

public enum RegistryHive
{
    CurrentUser,
    LocalMachine,
}

/// <summary>Read-only access to the Windows registry, behind a port so the detectors that use it run in tests on Linux.</summary>
public interface IWindowsRegistry
{
    string? GetString(RegistryHive hive, string key, string name);

    IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string key);
}

/// <summary>The real registry on Windows; empty everywhere else.</summary>
public sealed class WindowsRegistry : IWindowsRegistry
{
    public string? GetString(RegistryHive hive, string key, string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var opened = Open(hive, key);
        return opened?.GetValue(name) as string;
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string key)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        using var opened = Open(hive, key);
        return opened?.GetSubKeyNames() ?? [];
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static RegistryKey? Open(RegistryHive hive, string key)
    {
        try
        {
            return (hive == RegistryHive.CurrentUser ? Registry.CurrentUser : Registry.LocalMachine).OpenSubKey(key);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
