# Mouse Jiggler for Stream Deck

The **Toggle Mouse Jiggler** action starts or stops movement without bringing the [Windows app](../README.md) to the front. The key shows the app’s current state.

| Key | Meaning |
|---|---|
| **IDLE** · Graphite power button | The app is open and movement is off. Press to start. |
| **ACTIVE** · Steady mint ring | Movement is on. Press to stop. |
| **OFFLINE** · Dashed ring with a center dash | Stream Deck can’t read the app’s status. If the app is closed, press to open it in the tray and start movement. |
| **STARTING** · Dashed ring | Stream Deck is opening the app and waiting for a response. |

The key checks for changes every half second while visible. The mint ring stays steady even when the status dot in the desktop window pulses.

## Set up a key

1. [Download MouseJiggler.exe](https://github.com/joshuaschaible/MouseJiggler/releases/latest/download/MouseJiggler.exe) and open it once from the folder where you plan to keep it.
2. [Package the plugin](#package-the-plugin) from the project source, then double-click `com.badbadrobot.mousejiggler.streamDeckPlugin` to install it.
3. Open Stream Deck and drag **Mouse Jiggler → Toggle Mouse Jiggler** onto a free key.
4. Leave **App location** blank to use the last recorded path. If you move the app, open it from its new folder or enter the full path to `MouseJiggler.exe` in the action settings.
5. Press the key or select **Test button** in the action settings. Both controls toggle movement. Press again to stop.

The plugin requires Stream Deck 6.9 or later on Windows 10 or later. Stream Deck supplies the Node.js runtime for the installed plugin.

## Package the plugin

For packaging, install Node.js and the [Stream Deck CLI](https://docs.elgato.com/streamdeck/cli/intro/). In PowerShell, run these commands from the repository root.

```powershell
.\streamdeck\Test-Plugin.ps1
.\streamdeck\Pack-Plugin.ps1
```

The packaging script runs [Build-Plugin.ps1](Build-Plugin.ps1) and writes the installable file to `artifacts\streamdeck\com.badbadrobot.mousejiggler.streamDeckPlugin`. If the CLI is installed locally, pass `-StreamDeckCli` with the path to its `bin\streamdeck.mjs` file.

The tests use private test pipes, a local WebSocket connection, and simulated app state. They cover multiple keys, background launch, lost replies, timeouts, and status changes without controlling the running desktop app.

## If the key stays offline

- **The app is closed.** Check **App location** and make sure the file is named `MouseJiggler.exe`. Press the key once and wait for **STARTING** to finish.
- **The app is open.** Right-click its tray icon and choose **Exit**, then open the intended copy of `MouseJiggler.exe` in the same Windows session as Stream Deck. The key reconnects automatically.
- **You built the app from source.** Run [Verify-Installation.ps1](../Verify-Installation.ps1) from the project folder with the app open. The script checks the build manifest, running executable, Windows session, and live status.

## How the connection works

The app writes its executable path and connection details to `%LOCALAPPDATA%\MouseJiggler\streamdeck.json`. The plugin reads that file and sends `status` and `toggle` requests over a named pipe restricted to the current Windows user and session.

A key press sends one toggle request after the app responds. If the plugin needs to open the app first, it passes `--background` to start hidden and idle, even with **Start jiggling on launch** enabled. Windows sign-in uses `--silent`, which honors that preference. Polling and reconnection never start movement.

If a toggle reply is lost, the plugin checks the current status without repeating the toggle. The key shows **OFFLINE** until it receives a valid reply.

The plugin bundles the MIT-licensed `ws` dependency. See [third-party notices](com.badbadrobot.mousejiggler.sdPlugin/THIRD-PARTY-NOTICES.txt) and the [ws license](com.badbadrobot.mousejiggler.sdPlugin/vendor/ws/LICENSE).
