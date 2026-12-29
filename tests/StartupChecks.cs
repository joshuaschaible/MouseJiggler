using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MouseJigglerApp
{
    // Actual constructors, registry preference loading, UI handlers and window
    // messages; Verify-Startup.ps1 redirects every setting and native effect.
    static class StartupChecks
    {
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        internal static int ToggleCalls;
        internal static int ShowRequests;
        static int checks;
        static readonly string settingsRoot = (string)typeof(MainForm).GetField("RegRoot", BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();

        [STAThread]
        static int Main()
        {
            if (!settingsRoot.StartsWith(@"Software\MouseJigglerStartupChecks\", StringComparison.Ordinal) || Program.StreamDeckEnabled)
            { Console.Error.WriteLine("Isolation guard failed."); return 2; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Exception failure = null;
                bool ran = false;
                using (var context = new ApplicationContext())
                using (var runner = new Timer { Interval = 40 })
                {
                    runner.Tick += delegate
                    {
                        runner.Stop();
                        try
                        {
                            foreach (string preference in new[] { "fresh", "existing-missing", "off", "on" })
                            {
                                CheckLaunch(preference, false, false, "normal");
                                CheckLaunch(preference, true, false, "silent");
                                CheckLaunch(preference, false, true, "background");
                                CheckLaunch(preference, true, true, "silent+background");
                            }
                            CheckRuntimeIsNotThePreference();
                            CheckMovementControls();
                            CheckUpdatePreferences();
                            ran = true;
                        }
                        catch (Exception error) { failure = error; }
                        finally { context.ExitThread(); }
                    };
                    runner.Start();
                    Application.Run(context);
                }
                if (failure != null) throw failure;
                Assert(ran, "Every startup matrix case runs inside the one UI message loop");
                Console.WriteLine("PASS: " + checks + " startup checks on .NET " + Environment.Version);
                Console.WriteLine("Missing/off launch preference stays IDLE; explicit opt-in starts once on normal/silent launch; background always stays IDLE.");
                Console.WriteLine("Load, show/recovery and second-instance messages preserve runtime state. Launch preference and current activity remain independent.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { Registry.CurrentUser.DeleteSubKeyTree(settingsRoot, false); }
        }

        static void CheckLaunch(string preference, bool silent, bool background, string mode)
        {
            Seed(preference);
            string name = preference + "/" + mode;
            bool optedIn = preference == "on";
            bool expected = optedIn && !background;
            int before = ToggleCalls;
            using (var form = new MainForm(silent, background))
            {
                AssertState(form, expected, name + " construction");
                Assert(ToggleCalls == before + (expected ? 1 : 0), name + " initializes activity exactly once");
                Assert(Get<ToggleSwitch>(form, "launchJigglingCheck").Checked == optedIn, name + " loads the separate launch preference");
                Assert(!form.Visible && !IsWindowVisible(form.Handle), name + " constructor keeps the fixture hidden");
                Assert(Application.MessageLoop, name + " executes inside a live UI message loop");
                // Application.Run(form) requests this same initial show.
                // Exercise the real suppression without exposing normal
                // windows or repeatedly tearing down the UI context.
                if (silent || background) Invoke(form, "SetVisibleCore", true);
                Application.DoEvents();
                AssertState(form, expected, name + " message-loop startup");
                Assert(!form.Visible && !IsWindowVisible(form.Handle), name + " fixture remains natively hidden");
                int unchanged = ToggleCalls;
                Invoke(form, "OnLoad", EventArgs.Empty);
                Invoke(form, "OnLoad", EventArgs.Empty);
                AssertState(form, expected, name + " later Load");
                Assert(ToggleCalls == unchanged, name + " later Load never retoggles");

                var preferenceControl = Get<ToggleSwitch>(form, "launchJigglingCheck");
                preferenceControl.Checked = !optedIn;
                AssertState(form, expected, name + " changing future launch preference");
                Assert(ToggleCalls == unchanged, name + " future launch preference never toggles current activity");
                Assert(SavedPreference() == (optedIn ? 0 : 1), name + " preference control saves only its explicit Boolean choice");
                preferenceControl.Checked = optedIn;
                Assert(ToggleCalls == unchanged, name + " restoring preference also preserves current activity");

                if (Get<Timer>(form, "timer").Enabled) PowerClick(form);
                AssertState(form, false, name + " user-selected OFF");
                CheckRecovery(form, false, name);
                PowerClick(form);
                AssertState(form, true, name + " explicit power ON");
                CheckRecovery(form, true, name);
                Invoke(form, "SaveSettings");
                Assert(SavedPreference() == (optedIn ? 1 : 0), name + " runtime ON does not overwrite launch preference");
                Assert(!Get<NotifyIcon>(form, "tray").Visible && !IsWindowVisible(form.Handle), name + " checks expose no desktop window or tray icon");
            }
        }

        static void CheckRecovery(MainForm form, bool active, string name)
        {
            int toggles = ToggleCalls, shows = ShowRequests;
            Invoke(form, "ShowFromTray");
            AssertState(form, active, name + " tray show preserves " + (active ? "ON" : "OFF"));
            SendMessage(form.Handle, Program.WM_SHOW_INSTANCE, IntPtr.Zero, IntPtr.Zero);
            AssertState(form, active, name + " second instance preserves " + (active ? "ON" : "OFF"));
            int recoveryId = (int)typeof(MainForm).GetField("RECOVERY_HOTKEY_ID", BindingFlags.NonPublic | BindingFlags.Static).GetRawConstantValue();
            SendMessage(form.Handle, 0x0312, (IntPtr)recoveryId, IntPtr.Zero);
            AssertState(form, active, name + " global recovery preserves " + (active ? "ON" : "OFF"));
            Assert(ToggleCalls == toggles && ShowRequests == shows + 3, name + " actual show/recovery handlers never toggle activity");
        }

        static void CheckRuntimeIsNotThePreference()
        {
            Seed("off");
            using (var active = new MainForm(false))
            {
                PowerClick(active);
                Invoke(active, "SaveSettings");
                AssertState(active, true, "Runtime-only ON is active before disposal");
                Assert(SavedPreference() == 0, "Runtime-only ON leaves launch preference OFF");
            }
            using (var reopened = new MainForm(true))
                AssertState(reopened, false, "A previous runtime ON is not restored by silent launch");

            Seed("on");
            using (var stopped = new MainForm(false))
            {
                PowerClick(stopped);
                Invoke(stopped, "SaveSettings");
                AssertState(stopped, false, "Explicit runtime OFF is independent of launch opt-in");
                Assert(SavedPreference() == 1, "Stopping current activity preserves the separate opt-in");
            }
            using (var reopened = new MainForm(false))
                AssertState(reopened, true, "Next launch follows explicit opt-in, not prior runtime state");
        }

        static void Seed(string preference)
        {
            Registry.CurrentUser.DeleteSubKeyTree(settingsRoot, false);
            if (preference == "fresh") return;
            using (var key = Registry.CurrentUser.CreateSubKey(settingsRoot))
            {
                key.SetValue("Interval", 60, RegistryValueKind.DWord);
                key.SetValue("Distance", 7, RegistryValueKind.DWord);
                key.SetValue("KeepAwake", 0, RegistryValueKind.DWord);
                key.SetValue("AlwaysOnTop", 0, RegistryValueKind.DWord);
                if (preference == "off" || preference == "on")
                    key.SetValue("StartJigglingOnLaunch", preference == "on" ? 1 : 0, RegistryValueKind.DWord);
            }
        }

        static void CheckMovementControls()
        {
            Seed("off");
            using (var form = new MainForm(false))
            {
                var interval = Get<Stepper>(form, "intervalBox");
                var distance = Get<Stepper>(form, "distanceBox");
                var summary = Get<Label>(form, "summary");
                Assert(summary.Text == "7 px every 60 seconds", "Movement summary reflects the saved values on launch");
                Invoke(interval, "OnKeyDown", new KeyEventArgs(Keys.Right));
                Assert(interval.Value == 61 && summary.Text == "7 px every 61 seconds", "Changing the interval updates the movement summary");
                interval.Value = 1;
                Assert(summary.Text == "7 px every 1 second", "One-second interval uses the singular form");
                distance.Value = 10000;
                interval.Value = 600;
                Assert(summary.Text == "10000 px every 600 seconds", "Summary supports maximum distance and interval");
                var power = Get<PowerButton>(form, "powerButton");
                foreach (Keys key in new[] { Keys.Space, Keys.Enter })
                {
                    bool wasActive = power.Active;
                    Invoke(power, "OnKeyDown", new KeyEventArgs(key));
                    Invoke(power, "OnKeyDown", new KeyEventArgs(key));
                    Invoke(power, "OnKeyUp", new KeyEventArgs(key));
                    AssertState(form, !wasActive, key + " activates power once when the key is released");
                }
            }
        }

        static void CheckUpdatePreferences()
        {
            Seed("on");
            using (var form = new MainForm(false, false, true))
            using (var updates = new AppUpdates(form))
            {
                AssertState(form, false, "Update restart stays idle despite ordinary launch opt-in");
                var menu = form.TrayIcon.ContextMenuStrip;
                ToolStripMenuItem automatic = null;
                foreach (ToolStripItem item in menu.Items)
                    if (item.Text == "Automatic updates") automatic = (ToolStripMenuItem)item;
                Assert(automatic != null && automatic.Checked && Get<Timer>(updates, "timer").Enabled,
                    "Automatic update checks default to enabled");
                Assert(Get<ToolStripMenuItem>(updates, "check").Text.Contains(AppUpdates.Current.ToString()),
                    "Check for updates shows the installed version");
                PowerClick(form);
                Assert(!(bool)typeof(AppUpdates).GetProperty("CanRestart", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(updates, null), "Active session blocks automatic restarts");
                automatic.PerformClick();
                Assert(!form.AutomaticUpdates && !Get<Timer>(updates, "timer").Enabled,
                    "Opting out via tray menu stops automatic checks");
            }
            using (var form = new MainForm(false, true))
            using (var updates = new AppUpdates(form))
            {
                Assert(!form.AutomaticUpdates && !Get<Timer>(updates, "timer").Enabled,
                    "Automatic update opt-out survives restart");
                Assert(Get<ToolStripMenuItem>(updates, "check").Enabled, "Manual checking stays available");
            }
        }

        static int SavedPreference()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(settingsRoot))
            { return key == null ? -1 : Convert.ToInt32(key.GetValue("StartJigglingOnLaunch", -1)); }
        }
        // Test-copy Show() hook: exercise Load and the actual recovery body while
        // retaining a hidden HWND. Activate() is separately suppressed by script.
        internal static void RecordShow(MainForm form) { ShowRequests++; Invoke(form, "OnLoad", EventArgs.Empty); }
        static void PowerClick(MainForm form) { Invoke(Get<Control>(form, "powerButton"), "OnClick", EventArgs.Empty); }
        static void AssertState(MainForm form, bool active, string message)
        {
            Assert(Get<Timer>(form, "timer").Enabled == active && !form.Visible && !Get<Timer>(form, "animTimer").Enabled &&
                Get<Label>(form, "status").Text == (active ? "Active" : "Idle") &&
                Get<NotifyIcon>(form, "tray").Text == (active ? "Mouse Jiggler (ON)" : "Mouse Jiggler (OFF)"), message);
        }
        static T Get<T>(object instance, string name) { return (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(instance); }
        static void Invoke(object instance, string name, params object[] arguments) { instance.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(instance, arguments); }
        static void Assert(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("FAIL: " + message);
        }
    }
}
