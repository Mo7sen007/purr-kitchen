using System;
using Godot;
using PurrKitchen.Core;

namespace PurrKitchen.Platform
{
    /// <summary>
    /// Android-facing bridge (spec §7). Responsibilities:
    ///  - keep-screen-on via DisplayServer.ScreenSetKeepOn (session only)
    ///  - classify focus loss: left-app vs screen-off vs call/notification
    ///  - optional strict mode (Android screen pinning / startLockTask) via plugin
    ///
    /// AUTHORITATIVE screen on/off detection needs the bundled Kotlin plugin
    /// (android-plugin/), which registers a BroadcastReceiver for
    /// ACTION_SCREEN_OFF/ON — Godot alone cannot distinguish "power button"
    /// from "home button" reliably. If the plugin singleton
    /// "PurrKitchenAndroid" is present we subscribe to its signals; otherwise
    /// we fall back to Godot focus notifications (desktop/editor + plugin-less
    /// builds), where APPLICATION_PAUSED is treated as LeftApp.
    /// </summary>
    public partial class PlatformBridge : Node
    {
        public event Action<FocusLossReason> FocusLost;
        public event Action FocusRegained;
        public bool PluginPresent { get; private set; }

        private JavaObject _plugin;

        public override void _Ready()
        {
            if (OS.HasFeature("android") && Engine.HasSingleton("PurrKitchenAndroid"))
            {
                try
                {
                    _plugin = Engine.GetSingleton("PurrKitchenAndroid") as JavaObject;
                    PluginPresent = _plugin != null;
                    if (_plugin != null)
                    {
                        _plugin.Connect("screen_off", Callable.From(() => FocusLost?.Invoke(FocusLossReason.ScreenOff)));
                        _plugin.Connect("screen_on", Callable.From(() => FocusRegained?.Invoke()));
                        _plugin.Connect("incoming_call", Callable.From(() => FocusLost?.Invoke(FocusLossReason.IncomingCall)));
                        _plugin.Connect("notification_peek", Callable.From(() => FocusLost?.Invoke(FocusLossReason.NotificationPeek)));
                    }
                }
                catch (Exception e) { GD.PrintErr("PurrKitchenAndroid plugin connect failed: " + e.Message); }
            }
            GD.Print($"PlatformBridge ready (android plugin present: {PluginPresent})");
        }

        public override void _Notification(int what)
        {
            if (what == NotificationApplicationFocusOut)
            {
                if (!PluginPresent) FocusLost?.Invoke(FocusLossReason.LeftApp);
            }
            else if (what == NotificationApplicationPaused)
            {
                // Without the plugin, a pause is ambiguous: it happens both when the
                // user leaves the app AND when the screen turns off (power button).
                // We still report LeftApp here and let GameService decide: it probes
                // the native screen state and rescinds the grace if the display was
                // off (see GameService.NotifyFocusLost / IsScreenInteractive).
                if (!PluginPresent) FocusLost?.Invoke(FocusLossReason.LeftApp);
            }
            else if (what == NotificationApplicationFocusIn || what == NotificationApplicationResumed)
            {
                FocusRegained?.Invoke();
            }
        }

        /// <summary>
        /// Native screen-on/off probe. Uses android.os.PowerManager.isInteractive()
        /// through JavaClassWrapper + the AndroidRuntime singleton, so it needs NO
        /// plugin and works on every Android 10+ device.
        ///
        /// Returns: true = display is on and interactive, false = screen off,
        /// null = unknown (not Android, or the probe failed) — callers must then
        /// fall back to conservative behavior.
        /// </summary>
        public bool? IsScreenInteractive()
        {
            if (!OS.HasFeature("android")) return null;
            if (_screenProbeUnavailable) return null;
            try
            {
                if (!Engine.HasSingleton("AndroidRuntime")) return null;
                var runtime = Engine.GetSingleton("AndroidRuntime");
                var activityVariant = runtime.Call("getActivity");
                if (activityVariant.VariantType == Variant.Type.Nil) return null;
                var activity = activityVariant.AsGodotObject();
                if (activity == null) return null;

                // Context.POWER_SERVICE == "power"; PowerManager.isInteractive() is exact.
                var pmVariant = activity.Call("getSystemService", "power");
                if (pmVariant.VariantType == Variant.Type.Nil) return null;
                var result = pmVariant.AsGodotObject().Call("isInteractive");
                if (result.VariantType == Variant.Type.Nil) return null;
                return result.AsBool();
            }
            catch (Exception e)
            {
                // Cache the failure: probing every frame would spam logcat.
                _screenProbeUnavailable = true;
                GD.Print("Screen state probe unavailable (falling back): " + e.Message);
                return null;
            }
        }

        private bool _screenProbeUnavailable;

        /// <summary>FLAG_KEEP_SCREEN_ON while cooking (spec §3.3).</summary>
        public void SetKeepScreenOn(bool on)
        {
            DisplayServer.ScreenSetKeepOn(on);
            _plugin?.Call("set_keep_screen_on", on);
        }

        /// <summary>Optional strict mode: request Android screen pinning (startLockTask).</summary>
        public void SetStrictLockTask(bool on)
        {
            _plugin?.Call("set_lock_task", on);
            if (on && !PluginPresent)
                GD.Print("Strict lock-task requested but the Android plugin is not installed; see android-plugin/README.md");
        }

        /// <summary>Local notification when a session completes (plugin; no-op elsewhere).</summary>
        public void NotifySessionComplete(string title, string body)
        {
            _plugin?.Call("notify_session_complete", title, body);
        }

        public override void _ExitTree()
        {
            SetKeepScreenOn(false);
        }
    }
}
