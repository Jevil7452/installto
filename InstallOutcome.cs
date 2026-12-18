using System.Linq;
using System.Text.RegularExpressions;

namespace InstallTo;

/// <summary>Turns the output of "adb install" into a verdict and a readable reason.</summary>
internal sealed record InstallOutcome(bool Success, string Message)
{
    public static InstallOutcome From(AdbResult result)
    {
        // Old adb versions exit with 0 even when the install failed, so check the text as well.
        bool saidSuccess = result.Output.Split('\n').Any(l => l.Trim() == "Success");
        if (result.ExitCode == 0 && saidSuccess)
            return new InstallOutcome(true, "Installed successfully.");

        var code = Regex.Match(result.Output, @"INSTALL_[A-Z0-9_]+");
        if (code.Success)
            return new InstallOutcome(false, Explain(code.Value) ?? $"The device refused the APK: {code.Value}");

        string last = result.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0)
            ?? $"adb exited with code {result.ExitCode} and no output.";
        return new InstallOutcome(false, last);
    }

    private static string? Explain(string code) => code switch
    {
        "INSTALL_FAILED_UPDATE_INCOMPATIBLE" =>
            "The app is already installed with a different signature. Uninstall it from the device first (this deletes its data).",
        "INSTALL_FAILED_VERSION_DOWNGRADE" =>
            "A newer version of this app is already installed.",
        "INSTALL_FAILED_INSUFFICIENT_STORAGE" =>
            "There is not enough free space on the device.",
        "INSTALL_FAILED_OLDER_SDK" =>
            "The APK needs a newer Android version than the device has.",
        "INSTALL_FAILED_DEPRECATED_SDK_VERSION" =>
            "The APK targets an Android version too old for this device.",
        "INSTALL_FAILED_NO_MATCHING_ABIS" =>
            "The APK has no native code for this device's processor type.",
        "INSTALL_FAILED_USER_RESTRICTED" =>
            "The device blocked the install. Accept the prompt on its screen, or allow \"Install via USB\" in Developer options.",
        "INSTALL_FAILED_ABORTED" =>
            "The install was cancelled on the device.",
        "INSTALL_FAILED_VERIFICATION_FAILURE" =>
            "Google Play Protect or another verifier blocked the APK.",
        "INSTALL_FAILED_MISSING_SPLIT" =>
            "This is only one part of a split APK; the other parts are needed too.",
        "INSTALL_PARSE_FAILED_NO_CERTIFICATES" =>
            "The APK is not signed.",
        "INSTALL_FAILED_INVALID_APK" or "INSTALL_PARSE_FAILED_NOT_APK" or "INSTALL_PARSE_FAILED_UNEXPECTED_EXCEPTION" =>
            "The file is not a valid APK, or it is damaged.",
        _ => null,
    };
}

