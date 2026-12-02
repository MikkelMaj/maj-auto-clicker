# MAJ Auto Clicker

MAJ Auto Clicker is a portable Windows app for recording, editing, and replaying mouse clicks and drags. It runs under a standard user account and uses the .NET Framework included with Windows 11.

## Download and start

Portable downloads are listed on the [Releases page](https://github.com/MikkelMaj/maj-auto-clicker/releases). When a release is available, extract its ZIP and double-click **MAJ Auto Clicker.exe**. The ZIP includes a Quick Start guide. The accompanying SHA-256 file lets you verify the download.

1. Open **Menu → Test window** and focus the test window.
2. Press **F8**, perform a few clicks or drags, and press **F8** again to stop recording. New rows appear as you record.
3. Keep the target window in place and press **F9** with it focused. **Play in 3 s** gives you time to switch to it.
4. Press **F10** to stop. If F10 is busy, use the shortcut shown on the **Stop** button. Playback also stops if the target window loses focus.

Use the table to edit mouse buttons, screen coordinates, waits, and hold times. **Mouse replay** groups **Replay drags**, **Smooth motion**, **Vary path**, and the typed speed control. **Playback settings** contains repeat and pause options.

## Recordings and saved sequences

During recording, the app captures mouse buttons, coordinates, and timing for clicks outside its own window. Use **Menu → Save** to write a sequence to a local `.clicks.json` file. Position the app beside the target so **Always on top** leaves the recorded click points visible.

## Build on Windows

From PowerShell in this folder, run:

```powershell
.\Build.ps1
```

The script uses the Windows .NET Framework C# compiler. Run `.\Build.ps1 -Package` to also create the portable ZIP and its SHA-256 checksum.

## Report an issue

Use the **Issues** tab. Include the app version from **Menu → About**, your Windows version, and steps to reproduce the issue. When possible, reproduce playback issues in **Test window** with a short sample sequence.

## License

The software and documentation are available under the [MIT License](LICENSE.txt). The MAJ name and logo have [separate branding terms](BRANDING.txt).
