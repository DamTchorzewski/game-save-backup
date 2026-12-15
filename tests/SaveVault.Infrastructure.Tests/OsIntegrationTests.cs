using SaveVault.Infrastructure.Watcher;

namespace SaveVault.Infrastructure.Tests;

public sealed class OsIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void The_proc_reader_finds_processes_with_their_executable_and_command_line()
    {
        var proc = Path.Combine(_root, "proc");
        Process(proc, 42, "wine64-preload", "Z:\\home\\deck\\Games\\Ember\\ember.exe\0-dx12\0");
        Process(proc, 7, "bash", "/usr/bin/bash\0");
        Directory.CreateDirectory(Path.Combine(proc, "self"));
        File.WriteAllText(Path.Combine(proc, "uptime"), "1 2");

        var list = new ProcFsProcessList(proc);
        var processes = list.Current().OrderBy(p => p.Id).ToList();

        Assert.Equal([7, 42], processes.Select(p => p.Id));
        Assert.Equal("wine64-preload", processes[1].Name);
        Assert.Equal("Z:\\home\\deck\\Games\\Ember\\ember.exe -dx12", processes[1].CommandLine);

        // Read once per process: a later change of the command line of the same process is not re-read.
        File.WriteAllText(Path.Combine(proc, "42", "cmdline"), "changed");
        Assert.Equal("Z:\\home\\deck\\Games\\Ember\\ember.exe -dx12", list.Current().Single(p => p.Id == 42).CommandLine);
    }

    [Fact]
    public void The_systemd_unit_runs_the_watcher_at_idle_priority_and_is_removed_again()
    {
        var calls = new List<string>();
        var autostart = new SystemdAutostart(Path.Combine(_root, "systemd"), new Recorder(calls));
        Assert.False(autostart.IsEnabled);

        autostart.Enable("/home/deck/Applications/SaveVault/savevault-watcher");

        Assert.True(autostart.IsEnabled);
        var unit = File.ReadAllText(Path.Combine(_root, "systemd", SystemdAutostart.UnitName));
        Assert.Contains("ExecStart=\"/home/deck/Applications/SaveVault/savevault-watcher\"", unit, StringComparison.Ordinal);
        Assert.Contains("IOSchedulingClass=idle", unit, StringComparison.Ordinal);
        Assert.Equal(["daemon-reload", "enable --now savevault-watcher.service"], calls);

        autostart.Disable();
        Assert.False(autostart.IsEnabled);
        Assert.Contains("disable --now savevault-watcher.service", calls);
    }

    private static void Process(string proc, int id, string name, string commandLine)
    {
        var folder = Path.Combine(proc, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "comm"), name + "\n");
        File.WriteAllText(Path.Combine(folder, "cmdline"), commandLine);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class Recorder(List<string> calls) : ISystemctl
    {
        public void Run(params string[] arguments) => calls.Add(string.Join(' ', arguments));
    }
}

/// <summary>Windows toasts: the XML always; a real toast only with SAVEVAULT_TOAST_TESTS=1 (it shows on screen).</summary>
public sealed class ToastTests
{
    [Fact]
    public void The_toast_xml_escapes_what_it_shows()
    {
        var xml = Watcher.WindowsToast.Xml("Moss & Marrow", "<world.sav> is \"empty\"");
        var document = System.Xml.Linq.XDocument.Parse(xml);
        Assert.Equal(["Moss & Marrow", "<world.sav> is \"empty\""], document.Descendants("text").Select(t => t.Value));
    }

    [Fact]
    public void A_toast_is_shown_by_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("SAVEVAULT_TOAST_TESTS") == "1",
            "Set SAVEVAULT_TOAST_TESTS=1 on Windows to show a real toast.");
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const string id = "SaveVault.Tests";
        try
        {
            new Watcher.WindowsToast(id).Send("SaveVault test", "A toast from the test suite.");
        }
        finally
        {
            Watcher.WindowsToast.Unregister(id);
        }
    }
}
