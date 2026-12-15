using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;

namespace SaveVault.Infrastructure.Watcher;

/// <summary>A desktop notification from the background.</summary>
public interface INotifier
{
    void Notify(string title, string body);
}

public static class Notifiers
{
    /// <summary>
    /// Windows: a toast in the Action Center (docs/watcher.md). Linux: <c>notify-send</c> when it is installed.
    /// </summary>
    public static INotifier ForCurrentOs() =>
        OperatingSystem.IsWindows() ? new WindowsToast(WindowsToast.AppId)
        : OperatingSystem.IsLinux() ? new NotifySend()
        : new Silent();

    private sealed class Silent : INotifier
    {
        public void Notify(string title, string body)
        {
        }
    }

    private sealed class NotifySend : INotifier
    {
        public void Notify(string title, string body)
        {
            var start = new ProcessStartInfo("notify-send") { UseShellExecute = false };
            start.ArgumentList.Add("--app-name=SaveVault");
            start.ArgumentList.Add(title);
            start.ArgumentList.Add(body);
            try
            {
                using var process = Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // notify-send is not installed.
            }
        }
    }
}

/// <summary>
/// A Windows toast through the WinRT notification API, called directly (no Windows-only target framework). An
/// unpackaged app is named to Windows by registering its app id under
/// <c>HKCU\Software\Classes\AppUserModelId\SaveVault.SaveVault</c> (a display name and an icon); the uninstaller removes
/// it. A toast that cannot be shown (Focus Assist, an old Windows) is dropped: the activity list in the app has it.
/// </summary>
public sealed unsafe partial class WindowsToast(string appId) : INotifier
{
    public const string AppId = "SaveVault.SaveVault";

    private const string RegistryRoot = @"Software\Classes\AppUserModelId\";

    private static readonly Guid XmlDocumentIo = new("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");
    private static readonly Guid XmlDocument = new("F7F3A506-1E87-42D6-BCFB-B8C809FA5494");
    private static readonly Guid ToastFactory = new("04124B20-82C6-4229-B109-FD9ED4662B53");
    private static readonly Guid ManagerStatics = new("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");

    /// <summary>The toast's XML: title and body, escaped.</summary>
    public static string Xml(string title, string body) =>
        $"<toast><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(title)}</text><text>{SecurityElement.Escape(body)}</text></binding></visual></toast>";

    public void Notify(string title, string body)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            Send(title, body);
        }
        catch (Exception ex) when (ex is COMException or DllNotFoundException or EntryPointNotFoundException
                                       or UnauthorizedAccessException or IOException or SecurityException)
        {
            // Dropped; the watcher's activity in the app still lists the event.
        }
    }

    /// <summary>Registers the app id and shows the toast; throws when Windows refuses it.</summary>
    [SupportedOSPlatform("windows")]
    public void Send(string title, string body)
    {
        Register(appId);
        Show(appId, Xml(title, body));
    }

    /// <summary>Names the app id to Windows: the toast's header shows this name and icon.</summary>
    [SupportedOSPlatform("windows")]
    public static void Register(string appId, string? icon = null)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RegistryRoot + appId);
        key.SetValue("DisplayName", "SaveVault");
        icon ??= Path.Combine(AppContext.BaseDirectory, "savevault.png");
        if (File.Exists(icon))
        {
            key.SetValue("IconUri", icon);
        }
    }

    /// <summary>Removes the app id's registration (on uninstall).</summary>
    [SupportedOSPlatform("windows")]
    public static void Unregister(string appId = AppId) =>
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(RegistryRoot + appId, throwOnMissingSubKey: false);

    [SupportedOSPlatform("windows")]
    private static void Show(string appId, string xml)
    {
        _ = RoInitialize(1); // multithreaded; S_FALSE or RPC_E_CHANGED_MODE when already initialised is fine
        nint document = 0, documentIo = 0, xmlDocument = 0, factory = 0, toast = 0, manager = 0, notifier = 0;
        try
        {
            using (var name = new HString("Windows.Data.Xml.Dom.XmlDocument"))
            {
                Check(RoActivateInstance(name.Handle, out document));
            }

            Check(Marshal.QueryInterface(document, in XmlDocumentIo, out documentIo));
            using (var text = new HString(xml))
            {
                // IXmlDocumentIO::LoadXml
                Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(documentIo, 6))(documentIo, text.Handle));
            }

            Check(Marshal.QueryInterface(document, in XmlDocument, out xmlDocument));
            using (var name = new HString("Windows.UI.Notifications.ToastNotification"))
            {
                var iid = ToastFactory;
                Check(RoGetActivationFactory(name.Handle, ref iid, out factory));
            }

            // IToastNotificationFactory::CreateToastNotification
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(factory, 6))(factory, xmlDocument, &toast));
            using (var name = new HString("Windows.UI.Notifications.ToastNotificationManager"))
            {
                var iid = ManagerStatics;
                Check(RoGetActivationFactory(name.Handle, ref iid, out manager));
            }

            using (var id = new HString(appId))
            {
                // IToastNotificationManagerStatics::CreateToastNotifierWithId
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(manager, 7))(manager, id.Handle, &notifier));
            }

            // IToastNotifier::Show
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(notifier, 6))(notifier, toast));
        }
        finally
        {
            foreach (var pointer in new[] { notifier, manager, toast, factory, xmlDocument, documentIo, document })
            {
                if (pointer != 0)
                {
                    Marshal.Release(pointer);
                }
            }
        }
    }

    /// <summary>The function at an index of a COM object's vtable (IInspectable takes slots 0 to 5).</summary>
    private static void* Slot(nint instance, int index) => (*(void***)instance)[index];

    private static void Check(int result)
    {
        if (result < 0)
        {
            Marshal.ThrowExceptionForHR(result);
        }
    }

    [LibraryImport("combase.dll")]
    private static partial int RoInitialize(int type);

    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint classId, out nint instance);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint classId, ref Guid iid, out nint factory);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, int length, out nint handle);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint handle);

    private readonly ref struct HString
    {
        public HString(string text) => Check(WindowsCreateString(text, text.Length, out Handle));

        public readonly nint Handle;

        public void Dispose() => _ = WindowsDeleteString(Handle);
    }
}
