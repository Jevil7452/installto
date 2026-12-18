using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace InstallTo;

/// <summary>
/// Megler, an Android compatibility layer installed as a Windows app package. It takes APKs
/// through its .apk file association, asks the user, and installs them itself.
/// </summary>
internal static class Megler
{
    /// <summary>The entry shown in the device list.</summary>
    public static readonly Device Target = new("This computer", Device.MeglerState, "Megler");

    /// <summary>
    /// Returns Megler's app ID, or null if it is not installed. Looks through the registered .apk
    /// handlers rather than using a fixed ID, whose suffix depends on the certificate that signed it.
    /// </summary>
    public static string? FindAppId()
    {
        using var handlers = Registry.ClassesRoot.OpenSubKey(@".apk\OpenWithProgids");
        foreach (string progId in handlers?.GetValueNames() ?? Array.Empty<string>())
        {
            if (progId.Length == 0)
                continue;
            using var app = Registry.ClassesRoot.OpenSubKey(progId + @"\Application");
            if (app?.GetValue("AppUserModelID") is string id && id.StartsWith("Megler_", StringComparison.OrdinalIgnoreCase))
                return id;
        }
        return null;
    }

    /// <summary>Opens the APK in Megler, as its Open with entry does. Throws if Windows cannot start it.</summary>
    public static void Open(string apk)
    {
        string appId = FindAppId() ?? throw new InvalidOperationException("Megler is no longer installed.");

        var itemId = typeof(IShellItem).GUID;
        SHCreateItemFromParsingName(apk, IntPtr.Zero, ref itemId, out var item);
        var arrayId = typeof(IShellItemArray).GUID;
        SHCreateShellItemArrayFromShellItem(item, ref arrayId, out var items);

        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        CoAllowSetForegroundWindow(manager, IntPtr.Zero); // best effort: lets Megler come to the front
        manager.ActivateForFile(appId, items, "open", out _);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, out IShellItem item);

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHCreateShellItemArrayFromShellItem(IShellItem item, ref Guid iid, out IShellItemArray items);

    [DllImport("ole32.dll")]
    private static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object server, IntPtr reserved);

    // Only passed along, so their methods are not declared.
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray { }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        void ActivateApplication(
            [MarshalAs(UnmanagedType.LPWStr)] string appId, [MarshalAs(UnmanagedType.LPWStr)] string? arguments,
            int options, out uint processId);
        void ActivateForFile(
            [MarshalAs(UnmanagedType.LPWStr)] string appId, IShellItemArray items,
            [MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);
    }

    [ComImport, Guid("45ba127d-10a8-46ea-8ab7-56ea9078943c")]
    private class ApplicationActivationManager { }
}
