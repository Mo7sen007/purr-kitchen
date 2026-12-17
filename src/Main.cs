using System;
using Godot;
using PurrKitchen.Audio;
using PurrKitchen.Core;
using PurrKitchen.Platform;
using PurrKitchen.Tests;
using PurrKitchen.UI;
using PurrKitchen.World;

namespace PurrKitchen
{
    /// <summary>
    /// Composition root: builds the service layer, 3D world, platform bridge
    /// and UI, then routes events between them. All gameplay rules live in
    /// Core/GameService; this node only wires and presents.
    /// QA flags (user args, after "--"): --run-tests | --screenshot=/abs/path.png
    /// --screen=home|session|catalog|shop|quests|settings|edit | --fast
    /// </summary>
    public partial class Main : Node
    {
        private GameService _svc;
        private GameWorld _world;
        private UIManager _ui;
        private AudioService _audio;
        private PlatformBridge _platform;
        private GameWorld.AvatarAnimMode _lastPhase = GameWorld.AvatarAnimMode.Idle;
        private float _elapsed, _eatUntil = -1f, _catTickAcc;
        private long _frame;
        private float _probeAcc;
        private string _screenshotPath;
        private int _fastFrames = -1;

        public override void _Ready()
        {
            string screenArg = "home";
            foreach (var a in OS.GetCmdlineUserArgs())
            {
                if (a == "--run-tests")
                {
                    int failures = LogicTests.RunAll();
                    GD.Print(failures == 0 ? "ALL TESTS PASSED" : $"TESTS FAILED: {failures}");
                    GetTree().Quit();
                    return;
                }
                if (a.StartsWith("--screenshot=")) _screenshotPath = a["--screenshot=".Length..];
                if (a.StartsWith("--screen=")) screenArg = a["--screen=".Length..];
                if (a == "--fast") _fastFrames = 90;
            }

            // Android back must navigate, not quit (we handle WM_CLOSE ourselves).
            GetTree().AutoAcceptQuit = false;

            // Portrait is the design target (spec §2): lock it on mobile.
            if (OS.HasFeature("android") || OS.HasFeature("mobile"))
                DisplayServer.ScreenSetOrientation(DisplayServer.ScreenOrientation.Portrait);

            // Data-driven balance (data/game.json), falling back to built-in defaults.
            string json = null;
            try { json = FileAccess.GetFileAsString("res://data/game.json"); } catch (Exception) { }
            var data = GameData.FromJson(json);
            var saveRoot = ProjectSettings.GlobalizePath("user://");
            var mono = new StopwatchClock();
            _svc = new GameService(data, new SaveService(new FileTextStore(saveRoot)), mono, new SystemWallClock());

            _world = new GameWorld();
            AddChild(_world);
            _world.Setup(_svc);
            _world.PlacedPicked += idx => _ui?.OnPlacedPicked(idx);

            _audio = new AudioService();
            AddChild(_audio);
            _audio.SoundEnabled = () => _svc.State.Settings.SoundOn;

            _platform = new PlatformBridge();
            AddChild(_platform);
            // Wire the native screen probe + a deferred (end-of-frame) action for the
            // power-button ordering race: pause may arrive before the panel reports off.
            _svc.ScreenInteractiveProbe = () => _platform.IsScreenInteractive();
            _svc.Deferred = action => CallDeferred(MethodName.RunDeferred, Callable.From(action));
            _platform.FocusLost += reason => _svc.NotifyFocusLost(reason);
            _platform.FocusRegained += () => _svc.NotifyFocusRegained();

            _ui = new UIManager
            {
                Svc = _svc, World = _world, Audio = _audio, Platform = _platform
            };
            AddChild(_ui);
            _ui.Setup();
            _ui.ShowToastWidget();
            _ui.OnStartSession = minutes => StartSessionFlow(minutes);
            _ui.OnGiveUpConfirmed = () => _svc.GiveUp();
            _ui.OnSettingsChanged = ApplySettingsToPlatform;
            _ui.OnExternalStateChanged = () => _world.RefreshFromState();
            _ui.OnResultDismissed = () =>
            {
                _world.SetAvatarMode(GameWorld.AvatarAnimMode.Idle);
                _world.SetCatMode(GameWorld.WorldCatMode.Wander);
            };

            _svc.SessionEnded += OnSessionEnded;
            _svc.Toast += msg => _ui.Toast(msg);
            _svc.Changed += () =>
            {
                _ui.RefreshTopBar();
                _world.RefreshFromState();
            };

            ApplySettingsToPlatform();
            _world.ReducedMotion = _svc.State.Settings.ReducedMotion;

            if (_svc.LoadedWithKilledSession && !string.IsNullOrEmpty(_svc.State.LastSessionNotice))
            {
                _ui.Toast(_svc.State.LastSessionNotice);
                _svc.State.LastSessionNotice = "";
                _svc.Save();
                AudioMeowDelayed();
            }

            if (_screenshotPath == null) _ui.MaybeShowOnboarding();

            switch (screenArg)
            {
                case "session": StartSessionFlow(25); break;
                case "edit": _ui.EnterEditMode(); break;
                case "catalog": case "shop": case "quests": case "settings": case "picker":
                    _ui.Show(screenArg); break;
                default: _ui.Show("home"); break;
            }
            GD.Print($"Purr Kitchen ready (screen={screenArg}, cats={_svc.State.Cats.Count}, kibbles={_svc.State.Kibbles})");
        }

        private void RunDeferred(Callable action) => action.Call();

        private void AudioMeowDelayed()
        {
            var t = CreateTween();
            t.TweenCallback(Callable.From(() => _audio?.Meow()));
        }

        private void StartSessionFlow(int minutes)
        {
            _svc.StartSession(minutes);
            ApplySettingsToPlatform();
            _platform?.SetKeepScreenOn(_svc.State.Settings.KeepScreenOn);
            _platform?.SetStrictLockTask(_svc.State.Settings.StrictLockTask);
            _world.SetCatMode(GameWorld.WorldCatMode.Waiting);
            _world.SetAvatarMode(GameWorld.AvatarAnimMode.Chop);
            _lastPhase = GameWorld.AvatarAnimMode.Chop;
            _audio?.Pop();
            _ui.ShowSession();
        }

        private void ApplySettingsToPlatform()
        {
            if (_platform == null || _svc == null) return;
            var st = _svc.State.Settings;
            if (_svc.Timer.IsActive)
            {
                _platform.SetKeepScreenOn(st.KeepScreenOn);
                _platform.SetStrictLockTask(st.StrictLockTask);
            }
            _world.ReducedMotion = st.ReducedMotion;
        }

        private void OnSessionEnded(SessionOutcome outcome)
        {
            _platform?.SetKeepScreenOn(false);
            _platform?.SetStrictLockTask(false);
            if (outcome.Kind == SessionOutcomeKind.Completed)
            {
                _audio?.Success();
                _audio?.Meow();
                _world.SetAvatarMode(GameWorld.AvatarAnimMode.Happy);
                _world.SetCatMode(GameWorld.WorldCatMode.Eating);
                _world.BurstSparkles();
                _eatUntil = _elapsed + 7f;
                _platform?.NotifySessionComplete("Purr Kitchen", "Dinner is ready — the cats feast!");
            }
            else
            {
                _audio?.Fail();
                _world.SetAvatarMode(GameWorld.AvatarAnimMode.Sad);
                _world.SetCatMode(GameWorld.WorldCatMode.Wander);
            }
            _ui.ShowResult(outcome);
        }

        public override void _Input(InputEvent ev)
        {
            // Android system back (ui_cancel): navigate back instead of quitting,
            // except at Home where it exits normally. _Input runs before GUI so
            // nothing can swallow the back press first.
            if (ev.IsActionPressed("ui_cancel") && _ui != null && _ui.HandleSystemBack())
                GetViewport().SetInputAsHandled();
        }

        public override void _Notification(int what)
        {
            // Snapshot on backgrounding so progress (and any active-session
            // marker for kill detection) is on disk before the OS may kill us.
            if (_svc != null)
            {
                if (what == NotificationApplicationFocusOut) _svc.Focused = false;
                else if (what == NotificationApplicationPaused) { _svc.Focused = false; _svc.Save(); }
                else if (what == NotificationApplicationFocusIn || what == NotificationApplicationResumed) _svc.Focused = true;
            }
            // Android back can also arrive as a close request: navigate first, quit only at Home.
            if (what == NotificationWMCloseRequest)
            {
                if (_ui == null || !_ui.HandleSystemBack()) GetTree().Quit();
            }
        }

        public override void _Process(double delta)
        {
            if (_svc == null) return;
            _frame++;
            _elapsed += (float)delta;

            // Safety net: if the screen is off while cooking (power button), make any
            // pending grace generous instead of letting it expire. Cheap: one JNI
            // probe per second, none on desktop.
            _probeAcc += (float)delta;
            if (_probeAcc > 1f && _svc.Timer.IsActive)
            {
                _probeAcc = 0f;
                if (_svc.ScreenInteractiveProbe?.Invoke() == false)
                    _svc.NotifyFocusLost(FocusLossReason.ScreenOff);
            }
            _svc.Tick(); // drives completion/failure transitions

            if (_svc.Timer.IsActive)
            {
                _ui.UpdateSessionHud();
                double p = _svc.Timer.Progress01;
                var phase = p < 0.33 ? GameWorld.AvatarAnimMode.Chop
                    : p < 0.7 ? GameWorld.AvatarAnimMode.Stir
                    : GameWorld.AvatarAnimMode.Plate;
                if (phase != _lastPhase) { _lastPhase = phase; _world.SetAvatarMode(phase); }
            }

            _catTickAcc += (float)delta;
            if (_catTickAcc > 15f) { _catTickAcc = 0; _svc.TickCats(); }

            if (_eatUntil > 0 && _elapsed >= _eatUntil)
            {
                _eatUntil = -1f;
                _world.SetCatMode(GameWorld.WorldCatMode.Wander);
                _world.SetAvatarMode(GameWorld.AvatarAnimMode.Idle);
            }

            if (_fastFrames > 0 && _frame >= _fastFrames)
            {
                _fastFrames = -1;
                _svc.DebugCompleteNow();
            }

            if (_screenshotPath != null && _frame >= 140)
            {
                string path = _screenshotPath.StartsWith("/")
                    ? _screenshotPath
                    : ProjectSettings.GlobalizePath("res://" + _screenshotPath);
                var img = GetViewport().GetTexture().GetImage();
                var err = img.SavePng(path);
                GD.Print($"SCREENSHOT saved={path} err={err}");
                GetTree().Quit();
            }
        }
    }
}
