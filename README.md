# Mouse Jiggler

Mouse Jiggler is a portable Windows 11 app that nudges your pointer at an interval you choose. It can also keep your screen awake while it runs.

**[Download MouseJiggler.exe](https://github.com/joshuaschaible/MouseJiggler/releases/latest/download/MouseJiggler.exe)** · [Release notes](https://github.com/joshuaschaible/MouseJiggler/releases/latest) · [Stream Deck setup](streamdeck/README.md)

<img src="previews/light-idle.png" width="350" alt="Mouse Jiggler in light mode, idle with a 1 px nudge every 30 seconds"> <img src="previews/dark-active.png" width="350" alt="Mouse Jiggler in dark mode, active with the Stop jiggling button visible">

## Get started

1. Save `MouseJiggler.exe` in a folder where you want to keep it. Double-click it to open the app. No installer is required.
2. Choose **Interval** and **Distance**. The defaults are 30 seconds and 1 pixel.
3. Select **Start jiggling** or press **Ctrl + Alt + J**. Select **Stop jiggling** or press the shortcut again to stop.

The app starts **Idle** by default. **Active** means the timer is running. With **Pause while I’m active** on, the app skips a nudge if you’ve used the mouse or keyboard during the last interval.

**Closing the window hides it in the system tray.** Movement continues if it was on. To quit, right-click the orange mouse in the tray and choose **Exit**.

## Updates

Right-click the orange mouse in the tray to see your version and choose **Check for updates**. A manual check asks before installing. Uncheck **Automatic updates** to turn off background checks.

By default, Mouse Jiggler checks [this repository’s latest stable release](https://github.com/joshuaschaible/MouseJiggler/releases/latest) about 30 seconds after launch and every 12 hours. An automatic update waits until jiggling is off and the window is hidden. The app restarts in the tray, stays idle, and keeps your settings. The update only changes the desktop app and its build record if present. Stream Deck plugins and local source files are left alone.

Keep the executable in a folder you can write to. The updater checks GitHub’s SHA-256 digests for both release files, the build record, and the application’s product and version before replacing the app. The executable is unsigned. The previous version stays beside it as `MouseJiggler.exe.previous`. To restore it, exit the app, save the current version elsewhere, and remove the `.previous` suffix from the backup. If you use `app-build.json`, restore its matching `MouseJiggler.exe.previous.json` too.

## Movement

| Control | How to use it |
|---|---|
| **Interval** | Choose 1–600 seconds between nudges. |
| **Distance** | Choose 1–10,000 pixels per nudge. The direction alternates between left and right. |
| **Toggle hotkey** | Select the shortcut, then press a key combination with Ctrl, Alt, or Shift. Press Esc to cancel. If the shortcut is marked **in use**, choose another combination. |

Click **−** or **+** once to step, or hold to repeat. Use **Tab** and **Shift + Tab** to move between controls, the arrow keys to adjust values, and **Space** or **Enter** to activate buttons and switches.

Mouse Jiggler uses the Windows `SendInput` API to request relative mouse movement. Some apps ignore simulated input.

## Preferences

| Setting | Default | Effect |
|---|---|---|
| **Start with Windows** | Off | Opens the app in the tray when you sign in. |
| **Start jiggling on launch** | Off | Starts movement the next time you open the app, including at sign-in if **Start with Windows** is on. Changing this setting leaves the current session alone. |
| **Always on top** | On | Keeps the window above other windows. |
| **Pause while I’m active** | On | Waits for a full interval without mouse or keyboard activity before nudging. |
| **Keep screen awake** | On | Asks Windows to keep the computer and display awake while jiggling is active. |

Mouse Jiggler saves preferences automatically. If you move the executable after enabling **Start with Windows**, turn that switch off and back on to save the new path.

## Window and tray

The orange tray icon gains a green dot while jiggling is active. Right-click it and choose **Toggle** to start or stop without opening the window. Double-click it or choose **Show on this monitor** to bring the window to the display under your pointer.

| Shortcut | Action |
|---|---|
| **Ctrl + Alt + J** | Start or stop jiggling from any app. You can change this shortcut. |
| **Ctrl + Alt + Home** | Bring the window to the display under your pointer, even if it’s minimized or hidden. If another app has claimed this shortcut, use **Show on this monitor**. |
| **Alt + arrow key** | Move the focused Mouse Jiggler window to the next monitor in that direction. |

Select **Shortcuts** in the app to see your current keys. Drag the title bar to move the fixed-size window, or select **–** to minimize it. Mouse Jiggler remembers its position and adjusts it when a monitor is disconnected. Opening the app a second time brings the existing window to your current display.

The app follows the Windows light or dark theme and uses Desktop Acrylic where available. The active status dot pulses while the window is visible. Hiding or minimizing the window pauses the animation while movement continues. Turning off **Animation effects** in Windows keeps the indicator steady. Contrast themes use system colors and a text status.

## Stream Deck

The optional **Mouse Jiggler → Toggle Mouse Jiggler** action displays a graphite power button for **IDLE**, a steady mint ring for **ACTIVE**, and a dashed ring for **OFFLINE**. Changes made in the app, from the tray, or with the hotkey usually appear on the key within half a second.

If the app is closed, pressing the key opens it in the tray and starts movement. The plugin uses a local Windows named pipe and reads the app’s current state. Checking the status never starts movement.

See [Stream Deck setup and packaging](streamdeck/README.md) to build the separate plugin and assign a key.

## Build from source

On Windows 11, exit any running copy using the tray menu, then double-click `build.bat` in the project folder. [Build-App.ps1](Build-App.ps1) compiles [MouseJiggler.cs](MouseJiggler.cs) and [AppUpdates.cs](AppUpdates.cs) with the .NET Framework C# compiler and embeds the app icon. The build produces `MouseJiggler.exe` and `app-build.json` in the project folder.

To change the icon, replace `MouseJiggler_icon.png`, run [make_icon.ps1](make_icon.ps1), and rebuild. The executable includes all seven icon sizes.

### Verify a build

From the project folder, run `.\Verify-Installation.ps1` in PowerShell with Mouse Jiggler running. The script compares the executable and any local source file with the hashes in `app-build.json`, checks the running process and Windows session, and requests the app’s live status. Use `.\Verify-Installation.ps1 -SkipConnection` for a file-only check while the app is closed.

If an automatic update installed a newer binary in a source checkout, use `-SkipSourceCheck` to verify just the installed build and live connection. Pull the matching source before making a new build.

### Test the desktop app

Run these PowerShell scripts from the project folder on Windows. They use isolated test settings and stub mouse input.

| Script | Coverage |
|---|---|
| [tests/Verify-Appearance.ps1](tests/Verify-Appearance.ps1) | Light, dark, and high-contrast rendering, transparency, control layout, keyboard activation, accessibility, and tray icons |
| [tests/Verify-Startup.ps1](tests/Verify-Startup.ps1) | Normal launch, sign-in, Stream Deck background launch, and saved preferences |
| [tests/Verify-Integration.ps1](tests/Verify-Integration.ps1) | Named-pipe requests, state changes, invalid requests, and connection recovery |
| [tests/Verify-Window.ps1](tests/Verify-Window.ps1) | Native window behavior, monitor movement, recovery shortcuts, and the opaque title bar |
| [tests/Verify-Updates.ps1](tests/Verify-Updates.ps1) | Version selection, release file validation, backups, locked files, and rollback |
| [tests/Verify-UpdateRestart.ps1](tests/Verify-UpdateRestart.ps1) | Offline upgrade of a running test copy, including a hidden restart with movement off |

The previews above come from the appearance checks with an opaque background. To check the final Windows rendering, switch light and dark themes with the window visible and hidden. Test **Transparency effects**, **Animation effects**, and a contrast theme while active. On multiple displays, try **Win + Shift + Left/Right**, **Alt + arrow key**, and **Ctrl + Alt + Home** after hiding or minimizing the window.

### Publish a stable release

1. Set both version attributes in [AppUpdates.cs](AppUpdates.cs) to the next `X.Y.Z.0` version, build, and run the tests.
2. Commit the source, `MouseJiggler.exe`, and `app-build.json` together and push to `main`.
3. With GitHub CLI signed in as a maintainer, run `.\Publish-Release.ps1 -DryRun`. It verifies the build, clean working tree, remote commit, and unused tag.
4. Run `.\Publish-Release.ps1 -Notes "Release notes"` to publish both files as `vX.Y.Z`. Only published stable releases with both files are eligible for updates.
5. Run `.\tests\Verify-Updates.ps1 -Live` to download the public release into memory and compare it with the local build.

## License

Do whatever you want with it.
