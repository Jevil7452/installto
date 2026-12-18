using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace InstallTo;

internal sealed record Device(string Serial, string State, string Name)
{
    public const string MeglerState = "megler";

    public bool IsMegler => State == MeglerState;

    public bool IsReady => State == "device" || IsMegler;

    public string StateText => State switch
    {
        "device" or MeglerState => "Ready",
        "unauthorized" => "Not authorized",
        "offline" => "Offline",
        _ => State,
    };
}

internal sealed record AdbResult(int ExitCode, string Output);

internal sealed class Adb
{
    // Serials of wirelessly paired devices can contain spaces, so anchor on the known states.
    private static readonly Regex DeviceLine = new(
        @"^(?<serial>\S.*?)\s+(?<state>device|offline|unauthorized|authorizing|connecting|recovery|rescue|sideload|bootloader|host|no permissions.*?)(?<props>(\s+[a-z_]+:\S*)*)\s*$",
        RegexOptions.Compiled);

    public string ExePath { get; }

    private Adb(string exePath) => ExePath = exePath;

    /// <summary>Looks in INSTALLTO_ADB, then PATH, then the usual SDK locations.</summary>
    public static Adb? Find()
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);

        var candidates = new List<string?> { Env("INSTALLTO_ADB") };
        candidates.AddRange((Env("PATH") ?? "").Split(';').Select(dir => Combine(dir, "adb.exe")));
        candidates.Add(Combine(Env("ANDROID_HOME"), @"platform-tools\adb.exe"));
        candidates.Add(Combine(Env("ANDROID_SDK_ROOT"), @"platform-tools\adb.exe"));
        candidates.Add(Combine(Env("LOCALAPPDATA"), @"Android\Sdk\platform-tools\adb.exe"));

        var found = candidates.FirstOrDefault(File.Exists);
        return found == null ? null : new Adb(found);
    }

    private static string? Combine(string? dir, string file)
    {
        dir = dir?.Trim().Trim('"');
        if (string.IsNullOrEmpty(dir))
            return null;
        try { return Path.Combine(dir, file); }
        catch (ArgumentException) { return null; } // malformed PATH entry
    }

    /// <summary>
    /// Starts the server without redirected output. Otherwise the long-lived server could
    /// inherit our pipes and keep them open.
    /// </summary>
    public Task StartServerAsync() => Task.Run(() =>
    {
        using var p = Process.Start(new ProcessStartInfo(ExePath, "start-server")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        p?.WaitForExit(15000);
    });

    public async Task<List<Device>> GetDevicesAsync(CancellationToken cancel)
    {
        var result = await RunAsync(cancel, "devices", "-l").ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new IOException(result.Output.Length > 0 ? result.Output : $"adb devices failed (exit code {result.ExitCode}).");
        return ParseDevices(result.Output);
    }

    public Task<AdbResult> InstallAsync(string serial, string apk, CancellationToken cancel) =>
        // -r: update in place, keeping data. -t: accept test-only builds, as Android Studio makes.
        RunAsync(cancel, "-s", serial, "install", "-r", "-t", apk);

    internal static List<Device> ParseDevices(string output)
    {
        var devices = new List<Device>();
        foreach (var line in output.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            // "* daemon started successfully" and "List of devices attached" are not devices.
            if (line.StartsWith("*") || line.StartsWith("List of devices"))
                continue;
            var m = DeviceLine.Match(line);
            if (!m.Success)
                continue;

            string serial = m.Groups["serial"].Value;
            var model = Regex.Match(m.Groups["props"].Value, @"\smodel:(\S+)");
            string name = model.Success ? model.Groups[1].Value.Replace('_', ' ') : "Unknown device";
            if (serial.StartsWith("emulator-"))
                name += " (emulator)";
            devices.Add(new Device(serial, m.Groups["state"].Value, name));
        }
        return devices;
    }

    private async Task<AdbResult> RunAsync(CancellationToken cancel, params string[] args)
    {
        using var p = new Process
        {
            StartInfo = new ProcessStartInfo(ExePath, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            },
        };

        var output = new StringBuilder();
        void Append(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null)
                lock (output) output.AppendLine(e.Data);
        }
        p.OutputDataReceived += Append;
        p.ErrorDataReceived += Append;

        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        using (cancel.Register(() => Kill(p)))
        {
            await Task.Run(() =>
            {
                while (!p.WaitForExit(200)) { }
                // Drain the remaining output, but never hang on a pipe someone else holds open.
                Task.Run(() => { try { p.WaitForExit(); } catch (InvalidOperationException) { } }).Wait(2000);
            }).ConfigureAwait(false);
        }
        cancel.ThrowIfCancellationRequested();

        lock (output)
            return new AdbResult(p.ExitCode, output.ToString().Trim());
    }

    private static void Kill(Process p)
    {
        try { p.Kill(); }
        catch (InvalidOperationException) { } // already exited
        catch (Win32Exception) { } // exiting right now
    }

    /// <summary>Quotes one argument by the rules of CommandLineToArgvW.</summary>
    private static string Quote(string arg)
    {
        string escaped = Regex.Replace(arg, @"(\\*)""", @"$1$1\""");
        escaped = Regex.Replace(escaped, @"(\\+)$", "$1$1");
        return "\"" + escaped + "\"";
    }
}
