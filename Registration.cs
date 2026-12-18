using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace InstallTo;

/// <summary>
/// Per-user (no admin) registration as an Open with handler for .apk files.
/// Windows does not let apps make themselves the default; only the user can choose that.
/// </summary>
internal static class Registration
{
    private const string AppName = "InstallTo (ADB)";
    private const string ProgId = "InstallTo.apk";
    private const string Classes = @"Software\Classes\";
    private const string ProgIdKey = Classes + ProgId;
    private const string OpenWithKey = Classes + @".apk\OpenWithProgids";
    private const string AppKey = @"Software\InstallTo";
    private const string RegisteredApps = @"Software\RegisteredApplications";

    private static string Command => $"\"{Application.ExecutablePath}\" \"%1\"";

    public static bool IsRegisteredHere()
    {
        using var command = Registry.CurrentUser.OpenSubKey(ProgIdKey + @"\shell\open\command");
        using var openWith = Registry.CurrentUser.OpenSubKey(OpenWithKey);
        return openWith != null
            && Array.IndexOf(openWith.GetValueNames(), ProgId) >= 0
            && string.Equals(command?.GetValue(null) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register()
    {
        Set(ProgIdKey, null, "Android package");
        Set(ProgIdKey + @"\Application", "ApplicationName", AppName);
        Set(ProgIdKey + @"\shell\open", "FriendlyAppName", AppName);
        Set(ProgIdKey + @"\shell\open\command", null, Command);

        // Adds to the list of .apk handlers; other apps' entries are left alone.
        Set(OpenWithKey, ProgId, "");

        // Lists the app under Settings > Default apps.
        Set(AppKey + @"\Capabilities", "ApplicationName", AppName);
        Set(AppKey + @"\Capabilities", "ApplicationDescription", "Installs APK files on a device through ADB");
        Set(AppKey + @"\Capabilities\FileAssociations", ".apk", ProgId);
        Set(RegisteredApps, "InstallTo", AppKey + @"\Capabilities");

        NotifyShell();
    }

    public static void Unregister()
    {
        DeleteValue(OpenWithKey, ProgId);
        DeleteValue(RegisteredApps, "InstallTo");
        Registry.CurrentUser.DeleteSubKeyTree(ProgIdKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(AppKey, throwOnMissingSubKey: false);
        NotifyShell();
    }

    private static void Set(string key, string? name, string value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key)
            ?? throw new IOException($@"Cannot write to HKCU\{key}");
        k.SetValue(name, value);
    }

    private static void DeleteValue(string key, string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key, writable: true);
        k?.DeleteValue(name, throwOnMissingValue: false);
    }

    private static void NotifyShell() =>
        SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
