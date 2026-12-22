# InstallTo

Open an `.apk` file with InstallTo, pick a device that ADB can see, and it runs `adb install` and shows the result.

## Set up

1. Build: `dotnet build -c Release -o dist`
2. Put `dist\InstallTo.exe` where you want to keep it. It runs on .NET Framework 4.8; no other files are needed.
3. Run it with no arguments and answer **Yes** to add it to the Open with menu (current user only, no admin needed).

If you move the exe, run it again from the new place. Run it with no arguments to remove the menu entry.

| Command | Effect |
| --- | --- |
| `InstallTo.exe` | Offer to add or remove the Open with entry |
| `InstallTo.exe file.apk` | Choose a device and install |
| `InstallTo.exe --register` / `--unregister` | The same, without prompts |

## Notes

- `adb.exe` is looked for in `INSTALLTO_ADB` (full path to the exe), `PATH`, `ANDROID_HOME`, `ANDROID_SDK_ROOT`, then `%LOCALAPPDATA%\Android\Sdk`.
- Installs use `-r` (update in place, keep data) and `-t` (allow test-only builds).
- The device list refreshes every two seconds. A device is preselected only if it is the only one ready.
- If [Megler](Megler.cs) (an Android compatibility layer) is installed, it is listed as a target too, with or without adb. InstallTo opens the APK in it, as Megler's own Open with entry does, and closes. Megler asks and installs by itself; InstallTo does not learn the result.
- One plain `.apk` at a time; split packages (`.apks`, `.xapk`) are not supported.

## License

[0BSD](LICENSE)
