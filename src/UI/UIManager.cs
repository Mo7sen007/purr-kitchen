using System;
using System.Collections.Generic;
using Godot;
using PurrKitchen.Audio;
using PurrKitchen.Core;
using PurrKitchen.Platform;
using PurrKitchen.World;

namespace PurrKitchen.UI
{
    /// <summary>
    /// All 2D UI (spec §3/§4). Screens are rebuilt on show from GameService
    /// state — the service is the single source of truth, the UI is a view.
    /// Home is a bottom sheet so the 3D diorama stays visible; other screens
    /// are full panels; the session screen is minimal over the cooking scene.
    /// </summary>
    public partial class UIManager : CanvasLayer
    {
        private const int NavH = 92; // bottom navigation height (raised for reachability + gesture bar)
        private Button _btnBack;
        public GameService Svc;
        public GameWorld World;
        public AudioService Audio;
        public PlatformBridge Platform;

        public Action<int> OnStartSession;
        public Action OnGiveUpConfirmed;
        public Action OnSettingsChanged;
        public Action OnExternalStateChanged;
        public Action OnResultDismissed;

        private Control _root, _topBar, _bottomNav, _home, _picker, _session, _result, _catalog, _shop, _edit, _quests, _settings;
        private readonly Dictionary<string, Control> _screens = new Dictionary<string, Control>();
        private string _current = "home";
        private Label _lblKibbles, _lblSparkles, _lblFood, _lblStreak, _toastLabel;
        private PanelContainer _toastPanel;
        private Tween _toastTween;

        // Session HUD refs
        private Label _sessionTime, _sessionPhase, _sessionGrace;
        private ProgressBar _sessionBar;

        // Picker state
        private int _pickerMinutes = 25;
        private Label _pickerValue, _pickerReward, _pickerRecipe;
        private HSlider _pickerSlider;
        private readonly List<Button> _presetChips = new List<Button>();

        // Shop / edit state
        private string _shopCategory = "All";
        private string _editItemId = "";
        private int _editX, _editZ, _editRot, _selectedPlaced = -1;
        private Label _editStatus;
        private bool _editActive;

        private readonly Dictionary<Control, VBoxContainer> _vboxes = new Dictionary<Control, VBoxContainer>();
        private readonly Dictionary<Control, ScrollContainer> _scrolls = new Dictionary<Control, ScrollContainer>();
        private int _touchIdx = -1;
        private Vector2 _touchStartPos;
        private bool _scrollDragging;
        private ScrollContainer _activeScroll;
        private Control _dialogRoot;
        private Action _dialogConfirm;

        public void Setup()
        {
            _root = new Control { Name = "UIRoot" };
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _root.MouseFilter = Control.MouseFilterEnum.Ignore;
            AddChild(_root);
            BuildTopBar();
            BuildBottomNav();
            BuildSessionScreen();
            // Dialogs sit above everything
            _dialogRoot = new Control { Name = "DialogRoot" };
            _dialogRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dialogRoot.Visible = false;
            AddChild(_dialogRoot);
            ApplySafeArea();
            GetWindow().SizeChanged += ApplySafeArea;
        }

        /// <summary>
        /// Keep UI out from under the hole-punch camera / gesture bar:
        /// shrink the UI root to the display safe area (no-op on desktop
        /// where the safe area is the full window).
        /// </summary>
        public void ApplySafeArea()
        {
            if (_root == null) return;
            var win = DisplayServer.WindowGetSize();
            if (win.X <= 0 || win.Y <= 0) return;
            var safe = DisplayServer.GetDisplaySafeArea();
            int left = 0, top = 0, right = 0, bottom = 0;
            if (safe.Size.X > 0 && safe.Size.Y > 0)
            {
                left = Mathf.Clamp(safe.Position.X, 0, win.X);
                top = Mathf.Clamp(safe.Position.Y, 0, win.Y);
                right = Mathf.Clamp(win.X - (safe.Position.X + safe.Size.X), 0, win.X);
                bottom = Mathf.Clamp(win.Y - (safe.Position.Y + safe.Size.Y), 0, win.Y);
            }
            if (OS.HasFeature("mobile") || OS.HasFeature("android"))
                bottom = Mathf.Max(bottom, 30); // always lift nav above the gesture pill
            foreach (var c in new[] { _root, _dialogRoot })
            {
                if (c == null) continue;
                c.OffsetLeft = left; c.OffsetTop = top;
                c.OffsetRight = -right; c.OffsetBottom = -bottom;
            }
        }

        public override void _Input(InputEvent ev)
        {
            if (ev is InputEventScreenTouch touch)
            {
                if (touch.Pressed && _touchIdx == -1)
                {
                    _touchIdx = touch.Index;
                    _touchStartPos = touch.Position;
                    _scrollDragging = false;
                    _activeScroll = null;
                    if (_screens.TryGetValue(_current, out var scr) && _scrolls.TryGetValue(scr, out var sc)
                        && sc.GetGlobalRect().HasPoint(touch.Position))
                        _activeScroll = sc;
                }
                else if (!touch.Pressed && touch.Index == _touchIdx)
                {
                    if (_scrollDragging) GetViewport().SetInputAsHandled();
                    _touchIdx = -1; _scrollDragging = false; _activeScroll = null;
                }
            }
            else if (ev is InputEventScreenDrag drag && drag.Index == _touchIdx && _activeScroll != null)
            {
                if (!_scrollDragging && drag.Position.DistanceTo(_touchStartPos) > 14f) _scrollDragging = true;
                if (_scrollDragging)
                {
                    var bar = _activeScroll.GetVScrollBar();
                    _activeScroll.ScrollVertical = Mathf.Clamp(_activeScroll.ScrollVertical - (int)drag.Relative.Y, 0, (int)bar.MaxValue);
                    GetViewport().SetInputAsHandled();
                }
            }
        }

        /// <summary>Android system back / Escape: navigate instead of quitting.</summary>
        public bool HandleSystemBack()
        {
            if (_dialogRoot != null && _dialogRoot.Visible) { _dialogRoot.Visible = false; return true; }
            if (_editActive) { ExitEditMode(); return true; }
            if (_current == "session")
            {
                ShowConfirm("Give up this session?",
                    "The food will be lost, the cats stay hungry, and your streak breaks. Earlier progress is safe.",
                    () => OnGiveUpConfirmed?.Invoke());
                return true;
            }
            if (_current == "result") { OnResultDismissed?.Invoke(); Show("home"); return true; }
            if (_current != "home") { Show("home"); return true; }
            return false; // at home: let the system exit
        }

        // ---- shared chrome ----------------------------------------------------
        private PanelContainer MakeTopBar()
        {
            var p = ThemeFactory.Card(new Color(ThemeFactory.DeepPurple, 0.92f));
            p.SetAnchorsPreset(Control.LayoutPreset.TopWide);
            p.OffsetBottom = 62;
            return p;
        }

        private void BuildTopBar()
        {
            var bar = MakeTopBar();
            bar.OffsetBottom = 92;
            var col = new VBoxContainer();
            col.AddThemeConstantOverride("separation", 2);
            var row1 = new HBoxContainer();
            row1.AddThemeConstantOverride("separation", 10);
            _btnBack = ThemeFactory.SecondaryButton("< Home", 20);
            _btnBack.CustomMinimumSize = new Vector2(118, 46);
            _btnBack.Visible = false;
            Wire(_btnBack, () => HandleSystemBack());
            row1.AddChild(_btnBack);
            var title = ThemeFactory.Label("Purr Kitchen", 24, ThemeFactory.Peach, true);
            title.AutowrapMode = TextServer.AutowrapMode.Off;
            row1.AddChild(title);
            _lblStreak = ThemeFactory.Label("", 22, ThemeFactory.Peach);
            row1.AddChild(_lblStreak);
            var row2 = new HBoxContainer();
            row2.AddThemeConstantOverride("separation", 14);
            _lblKibbles = ThemeFactory.Label("", 22, ThemeFactory.Cream);
            _lblSparkles = ThemeFactory.Label("", 22, ThemeFactory.Lavender);
            _lblFood = ThemeFactory.Label("", 22, ThemeFactory.LightGreen);
            foreach (var l in new[] { _lblKibbles, _lblSparkles, _lblFood, _lblStreak })
            { l.AutowrapMode = TextServer.AutowrapMode.Off; }
            row2.AddChild(_lblKibbles); row2.AddChild(_lblSparkles); row2.AddChild(_lblFood);
            col.AddChild(row1); col.AddChild(row2);
            bar.AddChild(col);
            _topBar = bar;
            _root.AddChild(bar);
        }

        private void BuildBottomNav() { /* rebuilt in RefreshNav */ }

        private void RefreshNav()
        {
            if (_bottomNav != null) { _bottomNav.QueueFree(); _root.RemoveChild(_bottomNav); }
            var bar = ThemeFactory.Card(new Color(ThemeFactory.DeepPurple, 0.96f));
            bar.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
            bar.OffsetTop = -NavH;
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            row.AddThemeConstantOverride("separation", 6);
            var items = new (string Id, string Text)[]
            {
                ("home", "Home"), ("catalog", "Cats"), ("shop", "Shop"), ("quests", "Quests"), ("settings", "More")
            };
            foreach (var (id, text) in items)
            {
                var b = ThemeFactory.SecondaryButton(text, 22);
                b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                if (_current == id) b.Modulate = new Color(ThemeFactory.Mint, 1f);
                string captured = id;
                Wire(b, () => Show(captured));
                row.AddChild(b);
            }
            bar.AddChild(row);
            _bottomNav = bar;
            _root.AddChild(bar);
            bar.Visible = _current != "session";
        }

        public void RefreshTopBar()
        {
            if (_lblKibbles == null || Svc == null) return;
            var s = Svc.State;
            _lblKibbles.Text = $"Kibbles {s.Kibbles}";
            _lblSparkles.Text = $"Sparkles {s.Sparkles}";
            _lblFood.Text = $"Food {s.FoodStock}";
            _lblStreak.Text = s.StreakDays > 0 ? $"Streak {s.StreakDays}d" : "Streak —";
        }

        private void Wire(Button b, Action action)
        {
            b.Pressed += () => { Audio?.Click(); action(); };
        }

        // ---- screen plumbing ----------------------------------------------------
        private Control FullScreen(Color bg)
        {
            var root = new Control();
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            root.MouseFilter = Control.MouseFilterEnum.Ignore;
            var panel = ThemeFactory.Card(bg);
            panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            panel.OffsetTop = 96; panel.OffsetBottom = -NavH;
            root.AddChild(panel);
            var scroll = new ScrollContainer();
            scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
            scroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
            _scrolls[root] = scroll;
            panel.AddChild(scroll);
            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 12);
            vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            scroll.AddChild(vbox);
            _vboxes[root] = vbox;
            _root.AddChild(root);
            root.Visible = false;
            return root;
        }

        private VBoxContainer VBoxOf(Control screen) => _vboxes[screen];

        private void ClearChildren(Node n)
        {
            foreach (var c in n.GetChildren()) { n.RemoveChild(c); c.QueueFree(); }
        }

        private void ShowOnly(string name)
        {
            _current = name;
            foreach (var kv in _screens) kv.Value.Visible = kv.Key == name;
            if (_topBar != null) _topBar.Visible = name != "session";
            if (_btnBack != null) _btnBack.Visible = name != "home" && name != "session";
            RefreshNav();
            RefreshTopBar();
        }

        public void Show(string name)
        {
            switch (name)
            {
                case "home": BuildHome(); break;
                case "picker": BuildPicker(); break;
                case "catalog": BuildCatalog(); break;
                case "shop": BuildShop(); break;
                case "quests": BuildQuests(); break;
                case "settings": BuildSettings(); break;
                case "edit": BuildEdit(); break;
            }
            if (_screens.TryGetValue(name, out var s)) { ShowOnly(name); s.Visible = true; }
            else if (name == "session") ShowOnly("session");
        }

        private Control EnsureScreen(string name, Color bg)
        {
            if (!_screens.TryGetValue(name, out var s))
            {
                s = FullScreen(bg);
                s.Name = "Screen_" + name;
                _screens[name] = s;
            }
            return s;
        }

        // ---- HOME ----------------------------------------------------------------
        public void BuildHome(bool fromResult = false)
        {
            if (_home == null)
            {
                _home = new Control { Name = "Screen_home" };
                _home.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                _home.MouseFilter = Control.MouseFilterEnum.Ignore;
                var sheet = ThemeFactory.Card(new Color(ThemeFactory.DeepPurple, 0.94f));
                sheet.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
                sheet.OffsetLeft = 12; sheet.OffsetRight = -12; sheet.OffsetTop = -500; sheet.OffsetBottom = -(NavH + 8);
                sheet.MouseFilter = Control.MouseFilterEnum.Stop;
                var vbox = new VBoxContainer();
                vbox.AddThemeConstantOverride("separation", 10);
                sheet.AddChild(vbox);
                _home.AddChild(sheet);
                _vboxes[_home] = vbox;
                _root.AddChild(_home);
                _screens["home"] = _home;
            }
            var box = VBoxOf(_home);
            ClearChildren(box);
            var s = Svc.State;
            box.AddChild(ThemeFactory.Label("Your cozy kitchen", 30, ThemeFactory.Peach, true));
            box.AddChild(ThemeFactory.Label(
                $"Food stock: {s.FoodStock}  •  Streak: {(s.StreakDays > 0 ? s.StreakDays + " days" : "start today!")}  •  Kitchen T{s.KitchenTier}  •  House T{s.HouseTier}", 22));
            box.AddChild(ThemeFactory.Bar(ThemeFactory.Mint, 100));
            (box.GetChild(box.GetChildCount() - 1) as ProgressBar).Value = Math.Min(100, s.FoodStock);
            string catsLine = s.Cats.Count == 0 ? "No cats visiting right now — cook to attract them!"
                : "Visiting: " + string.Join(", ", s.Cats.ConvertAll(c => c.Name));
            box.AddChild(ThemeFactory.Label(catsLine, 22, ThemeFactory.Lavender));
            box.AddChild(ThemeFactory.Label($"Weekly goal: {s.WeeklyFocusMinutes}/{Svc.Data.Economy.WeeklyGoalMinutes} min", 20, ThemeFactory.LightGreen));
            var start = ThemeFactory.PrimaryButton("Start Cooking", 32);
            start.CustomMinimumSize = new Vector2(0, 72);
            Wire(start, () => Show("picker"));
            box.AddChild(start);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var edit = ThemeFactory.SecondaryButton("Edit Room", 22);
            edit.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            Wire(edit, () => EnterEditMode());
            var cats = ThemeFactory.SecondaryButton("Cat Book", 22);
            cats.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            Wire(cats, () => Show("catalog"));
            var quests = ThemeFactory.SecondaryButton("Quests", 22);
            quests.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            Wire(quests, () => Show("quests"));
            row.AddChild(edit); row.AddChild(cats); row.AddChild(quests);
            box.AddChild(row);
            ShowOnly("home");
            _home.Visible = true;
        }

        // ---- PICKER ---------------------------------------------------------------
        private void BuildPicker()
        {
            var screen = EnsureScreen("picker", ThemeFactory.DeepPurple);
            var box = VBoxOf(screen);
            ClearChildren(box);
            _presetChips.Clear();
            box.AddChild(ThemeFactory.Label("Pick a cooking time", 34, ThemeFactory.Peach, true));
            box.AddChild(ThemeFactory.Label("Stay in the app while it cooks. Leave too long and the food is lost — the cats go hungry.", 22, ThemeFactory.Lavender));
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            foreach (int mins in new[] { 25, 45, 60, 90 })
            {
                var chip = ThemeFactory.ChipButton(mins + " min", mins == _pickerMinutes);
                chip.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                int captured = mins;
                chip.Pressed += () =>
                {
                    Audio?.Click();
                    _pickerMinutes = captured;
                    if (_pickerSlider != null) _pickerSlider.Value = captured;
                    RefreshPickerChips(); UpdatePickerLabels();
                };
                _presetChips.Add(chip);
                row.AddChild(chip);
            }
            box.AddChild(row);
            _pickerValue = ThemeFactory.Label("", 28, ThemeFactory.Cream, true);
            box.AddChild(_pickerValue);
            _pickerSlider = new HSlider { MinValue = 10, MaxValue = 180, Step = 5, Value = _pickerMinutes };
            _pickerSlider.CustomMinimumSize = new Vector2(0, 48);
            _pickerSlider.ValueChanged += v => { _pickerMinutes = (int)v; RefreshPickerChips(); UpdatePickerLabels(); };
            box.AddChild(_pickerSlider);
            var card = ThemeFactory.Card(ThemeFactory.RoyalPurple);
            var cv = new VBoxContainer();
            _pickerReward = ThemeFactory.Label("", 24, ThemeFactory.Cream);
            _pickerRecipe = ThemeFactory.Label("", 22, ThemeFactory.LightGreen);
            cv.AddChild(ThemeFactory.Label("Expected reward", 22, ThemeFactory.Lavender));
            cv.AddChild(_pickerReward);
            cv.AddChild(_pickerRecipe);
            card.AddChild(cv);
            box.AddChild(card);
            var start = ThemeFactory.PrimaryButton("Start Cooking", 30);
            start.CustomMinimumSize = new Vector2(0, 68);
            Wire(start, () => { OnStartSession?.Invoke(_pickerMinutes); });
            box.AddChild(start);
            var back = ThemeFactory.SecondaryButton("Back", 22);
            Wire(back, () => Show("home"));
            box.AddChild(back);
            UpdatePickerLabels();
        }

        private void RefreshPickerChips()
        {
            foreach (var chip in _presetChips)
            {
                bool sel = chip.Text.StartsWith(_pickerMinutes + " ");
                chip.ButtonPressed = sel;
                chip.Modulate = sel ? new Color(ThemeFactory.Mint, 1f) : Colors.White;
            }
        }

        private void UpdatePickerLabels()
        {
            if (_pickerValue == null) return;
            _pickerValue.Text = $"{_pickerMinutes} minutes";
            var r = Svc.PreviewReward(_pickerMinutes);
            _pickerReward.Text = $"+{r.Kibbles} Kibbles • +{r.FoodUnits} food" + (r.Sparkles > 0 ? $" • +{r.Sparkles} Sparkle" : "");
            _pickerRecipe.Text = $"Recipe: {r.RecipeName}";
        }

        // ---- SESSION ----------------------------------------------------------------
        private void BuildSessionScreen()
        {
            _session = new Control { Name = "Screen_session" };
            _session.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _session.MouseFilter = Control.MouseFilterEnum.Ignore;
            _screens["session"] = _session;

            var top = ThemeFactory.Card(new Color(ThemeFactory.DeepPurple, 0.88f));
            top.SetAnchorsPreset(Control.LayoutPreset.TopWide);
            top.OffsetLeft = 16; top.OffsetRight = -16; top.OffsetTop = 12; top.OffsetBottom = 150;
            _session.AddChild(top);
            var tv = new VBoxContainer();
            tv.AddThemeConstantOverride("separation", 6);
            _sessionTime = ThemeFactory.Label("25:00", 54, ThemeFactory.Cream, true);
            _sessionTime.HorizontalAlignment = HorizontalAlignment.Center;
            _sessionPhase = ThemeFactory.Label("Chopping…", 24, ThemeFactory.LightGreen);
            _sessionPhase.HorizontalAlignment = HorizontalAlignment.Center;
            _sessionBar = ThemeFactory.Bar(ThemeFactory.Mint, 100);
            _sessionGrace = ThemeFactory.Label("", 26, ThemeFactory.Danger, true);
            _sessionGrace.HorizontalAlignment = HorizontalAlignment.Center;
            _sessionGrace.Visible = false;
            tv.AddChild(_sessionTime); tv.AddChild(_sessionPhase); tv.AddChild(_sessionBar); tv.AddChild(_sessionGrace);
            top.AddChild(tv);

            var bottom = new VBoxContainer();
            bottom.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
            bottom.OffsetLeft = 24; bottom.OffsetRight = -24; bottom.OffsetTop = -150; bottom.OffsetBottom = -24;
            bottom.MouseFilter = Control.MouseFilterEnum.Stop;
            var giveUp = ThemeFactory.DangerButton("Give Up", 24);
            giveUp.CustomMinimumSize = new Vector2(0, 60);
            Wire(giveUp, () => ShowConfirm("Give up this session?",
                "The food will be lost, the cats stay hungry, and your streak breaks. Cooked-up progress from earlier sessions is safe.",
                () => OnGiveUpConfirmed?.Invoke()));
            bottom.AddChild(giveUp);
            bottom.AddChild(ThemeFactory.Label("The cats are waiting politely…", 20, ThemeFactory.Lavender));
            _session.AddChild(bottom);
            _session.Visible = false;
            _root.AddChild(_session);
        }

        /// <summary>Called every frame by Main while a session runs.</summary>
        public void UpdateSessionHud()
        {
            if (_sessionTime == null || Svc == null) return;
            var t = Svc.Timer;
            long rem = t.RemainingMs;
            int mins = (int)(rem / 60000), secs = (int)((rem % 60000) / 1000);
            _sessionTime.Text = $"{mins:00}:{secs:00}";
            _sessionBar.Value = t.Progress01 * 100;
            double p = t.Progress01;
            _sessionPhase.Text = p < 0.33 ? "Chopping ingredients…"
                : p < 0.7 ? "Stirring the pot…"
                : p < 1.0 ? "Plating up…" : "Ready!";
            bool grace = t.State == TimerState.Grace;
            _sessionGrace.Visible = grace;
            if (grace) _sessionGrace.Text = $"Come back! {t.GraceRemainingSeconds:0}… the cats are getting hungry!";
        }

        public void ShowSession()
        {
            ShowOnly("session");
            _session.Visible = true;
            UpdateSessionHud();
        }

        // ---- RESULT -------------------------------------------------------------------
        public void ShowResult(SessionOutcome outcome)
        {
            if (_result != null) { _result.QueueFree(); _screens.Remove("result"); }
            _result = new Control { Name = "Screen_result" };
            _result.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _result.MouseFilter = Control.MouseFilterEnum.Ignore;
            var sheet = ThemeFactory.Card(outcome.Kind == SessionOutcomeKind.Completed
                ? new Color(ThemeFactory.DeepPurple, 0.96f) : new Color(ThemeFactory.Night, 0.96f));
            sheet.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
            sheet.OffsetLeft = 12; sheet.OffsetRight = -12; sheet.OffsetTop = -448; sheet.OffsetBottom = -(NavH + 8);
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 10);
            if (outcome.Kind == SessionOutcomeKind.Completed && outcome.Reward != null)
            {
                var r = outcome.Reward;
                v.AddChild(ThemeFactory.Label("The cats feast!", 34, ThemeFactory.LightGreen, true));
                v.AddChild(ThemeFactory.Label($"Recipe: {r.RecipeName} ({r.Minutes} min)", 24, ThemeFactory.Peach));
                v.AddChild(ThemeFactory.Label($"+{r.Kibbles} Kibbles", 26));
                v.AddChild(ThemeFactory.Label($"+{r.FoodUnits} food units to the stockpile", 24));
                if (r.Sparkles > 0) v.AddChild(ThemeFactory.Label($"+{r.Sparkles} Sparkles", 24, ThemeFactory.Lavender));
                v.AddChild(ThemeFactory.Label($"Streak: {Svc.State.StreakDays} day(s) • Food stock: {Svc.State.FoodStock}", 22, ThemeFactory.Mint));
            }
            else
            {
                v.AddChild(ThemeFactory.Label("Oh no… the food was lost", 32, ThemeFactory.Danger, true));
                v.AddChild(ThemeFactory.Label(outcome.Message ?? "", 24));
                v.AddChild(ThemeFactory.Label("Your streak broke, but all earlier progress, cats and furniture are safe. Cook again when you're ready.", 22, ThemeFactory.Lavender));
            }
            var ok = ThemeFactory.PrimaryButton("Back to Kitchen", 28);
            ok.CustomMinimumSize = new Vector2(0, 64);
            Wire(ok, () => { OnResultDismissed?.Invoke(); Show("home"); });
            v.AddChild(ok);
            sheet.AddChild(v);
            _result.AddChild(sheet);
            _root.AddChild(_result);
            _screens["result"] = _result;
            ShowOnly("result");
            _result.Visible = true;
            if (Svc != null) RefreshTopBar();
        }

        // ---- CATALOG --------------------------------------------------------------------
        private void BuildCatalog()
        {
            var screen = EnsureScreen("catalog", ThemeFactory.DeepPurple);
            var box = VBoxOf(screen);
            ClearChildren(box);
            Audio?.Meow();
            box.AddChild(ThemeFactory.Label("Cat Book", 34, ThemeFactory.Peach, true));
            var present = Svc.State.Cats.Count == 0 ? "No cats visiting right now." :
                "Visiting now: " + string.Join(", ", Svc.State.Cats.ConvertAll(c => c.Name + " (" + c.Personality + ")"));
            box.AddChild(ThemeFactory.Label(present, 22, ThemeFactory.LightGreen));
            box.AddChild(ThemeFactory.Label($"Discovered {Svc.State.DiscoveredCatTypes.Count}/{Svc.Data.Cats.Count} cat types. Steady cooking and a full food stock attract rarer visitors.", 20, ThemeFactory.Lavender));
            // Full-width cards (a 2-col grid collapses with autowrap labels).
            foreach (var def in Svc.Data.Cats)
            {
                bool found = Svc.State.DiscoveredCatTypes.Contains(def.Id);
                var card = ThemeFactory.Card(found ? ThemeFactory.RoyalPurple : new Color(ThemeFactory.Night, 0.85f));
                card.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                var cv = new VBoxContainer();
                string rarityName = def.Rarity == 0 ? "Common" : def.Rarity == 1 ? "Uncommon" : def.Rarity == 2 ? "Rare" : "Legendary";
                string stars = new string('★', def.Rarity + 1);
                cv.AddChild(ThemeFactory.Label(found ? def.Name : "???", 26, found ? ThemeFactory.Peach : ThemeFactory.Lavender, true));
                cv.AddChild(ThemeFactory.Label(found ? $"{stars} {rarityName} • {def.Personality}" : "Not met yet", 20, ThemeFactory.Cream));
                cv.AddChild(ThemeFactory.Label(found ? def.Description : "Keep cooking — rare cats visit consistent cooks.", 20, ThemeFactory.Lavender));
                if (found && !string.IsNullOrEmpty(def.ComfortItemId))
                    cv.AddChild(ThemeFactory.Label("Loves: " + (Svc.Data.Item(def.ComfortItemId)?.Name ?? def.ComfortItemId), 18, ThemeFactory.Mint));
                card.AddChild(cv);
                box.AddChild(card);
            }
        }

        // ---- SHOP ---------------------------------------------------------------------------
        private void BuildShop()
        {
            var screen = EnsureScreen("shop", ThemeFactory.DeepPurple);
            var box = VBoxOf(screen);
            ClearChildren(box);
            var s = Svc.State;
            box.AddChild(ThemeFactory.Label("Shop & Upgrades", 34, ThemeFactory.Peach, true));
            box.AddChild(ThemeFactory.Label($"Kibbles {s.Kibbles} • Sparkles {s.Sparkles} • Kitchen T{s.KitchenTier} • House T{s.HouseTier}", 22, ThemeFactory.LightGreen));
            var chips = new HBoxContainer();
            chips.AddThemeConstantOverride("separation", 6);
            foreach (string cat in new[] { "All", "Furniture", "Style", "Upgrades" })
            {
                var chip = ThemeFactory.ChipButton(cat, cat == _shopCategory);
                chip.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                string captured = cat;
                chip.Pressed += () => { Audio?.Click(); _shopCategory = captured; BuildShop(); };
                chips.AddChild(chip);
            }
            box.AddChild(chips);
            foreach (var item in Svc.Data.Items)
            {
                string group = item.Kind switch
                {
                    "furniture" or "decor" or "bed" or "toy" => "Furniture",
                    "wallpaper" or "floor" or "outfit" => "Style",
                    "kitchen" or "house" or "perk" => "Upgrades",
                    _ => "All"
                };
                if (_shopCategory != "All" && group != _shopCategory) continue;
                var card = ThemeFactory.Card(ThemeFactory.RoyalPurple);
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 10);
                var tv = new VBoxContainer();
                tv.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                string price = (item.PriceKibbles > 0 ? item.PriceKibbles + " Kibbles " : "") +
                               (item.PriceSparkles > 0 ? item.PriceSparkles + " Sparkles" : "");
                if (string.IsNullOrWhiteSpace(price)) price = "Free";
                tv.AddChild(ThemeFactory.Label(item.Name, 24, ThemeFactory.Peach, true));
                tv.AddChild(ThemeFactory.Label(!string.IsNullOrEmpty(item.Description) ? item.Description
                    : !string.IsNullOrEmpty(item.UnlockNote) ? item.UnlockNote
                    : $"{item.Kind} • floor space {item.GridW}x{item.GridD}", 20, ThemeFactory.Cream));
                tv.AddChild(ThemeFactory.Label(price, 20, ThemeFactory.LightGreen));
                if (item.Kind == "furniture" || item.Kind == "decor" || item.Kind == "bed" || item.Kind == "toy")
                    tv.AddChild(ThemeFactory.Label($"Storage x{Svc.InventoryCount(item.Id)}", 18, ThemeFactory.Lavender));
                row.AddChild(tv);
                var btn = ShopButtonFor(item);
                row.AddChild(btn);
                card.AddChild(row);
                box.AddChild(card);
            }
        }

        private Button ShopButtonFor(ItemDef item)
        {
            var s = Svc.State;
            var b = ThemeFactory.PrimaryButton("Buy", 22);
            b.CustomMinimumSize = new Vector2(130, 56);
            b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            bool ownedStyle = (item.Kind == "wallpaper" && s.OwnedItems.Contains(item.Id))
                || (item.Kind == "floor" && s.OwnedItems.Contains(item.Id))
                || (item.Kind == "outfit" && s.OwnedItems.Contains(item.Id));
            bool current = (item.Kind == "wallpaper" && s.WallpaperId == item.Id)
                || (item.Kind == "floor" && s.FloorId == item.Id)
                || (item.Kind == "outfit" && s.AvatarOutfit == item.Id);
            bool maxed = (item.Id == "kitchen_t2" && s.KitchenTier >= 2) || (item.Id == "kitchen_t3" && s.KitchenTier >= 3)
                || (item.Id == "house_t2" && s.HouseTier >= 2) || (item.Id == "house_t3" && s.HouseTier >= 3)
                || (item.Id == "perk_golden_whisk" && Svc.HasGoldenWhisk);
            if (maxed) { b.Text = "Owned"; b.Disabled = true; return b; }
            if (current) { b.Text = "In use"; b.Disabled = true; return b; }
            if (ownedStyle)
            {
                b.Text = "Use";
                Wire(b, () => { if (Svc.EquipStyle(item.Id, out var m)) { Toast(m); OnExternalStateChanged?.Invoke(); BuildShop(); } });
                return b;
            }
            Wire(b, () =>
            {
                if (Svc.Buy(item.Id, out var m)) { Toast(m); Audio?.Pop(); OnExternalStateChanged?.Invoke(); BuildShop(); }
                else Toast(m);
            });
            return b;
        }

        // ---- EDIT MODE -------------------------------------------------------------------------
        public void EnterEditMode()
        {
            _editActive = true;
            _editItemId = "";
            _selectedPlaced = -1;
            if (World != null) World.EditPickEnabled = true;
            Show("edit");
        }

        private void ExitEditMode()
        {
            _editActive = false;
            if (World != null) { World.EditPickEnabled = false; World.ClearGhost(); }
            Show("home");
        }

        public void OnPlacedPicked(int index)
        {
            _selectedPlaced = index;
            _editItemId = "";
            World?.ClearGhost();
            Audio?.Pop();
            BuildEdit();
        }

        private void BuildEdit()
        {
            var screen = EnsureScreen("edit", new Color(ThemeFactory.DeepPurple, 0.92f));
            // Edit is a bottom sheet over the 3D room so placements stay visible.
            var panel = screen.GetChild(0) as PanelContainer;
            if (panel != null)
            {
                panel.AnchorTop = 1; panel.AnchorBottom = 1;
                panel.OffsetTop = -600; panel.OffsetBottom = -(NavH + 4);
            }
            var box = VBoxOf(screen);
            ClearChildren(box);
            var s = Svc.State;
            box.AddChild(ThemeFactory.Label("Edit Room", 32, ThemeFactory.Peach, true));
            box.AddChild(ThemeFactory.Label("Pick something from storage, nudge it on the grid, rotate, place. Tap furniture in the room to select it.", 20, ThemeFactory.Lavender));
            _editStatus = ThemeFactory.Label("", 20, ThemeFactory.LightGreen);
            box.AddChild(_editStatus);

            box.AddChild(ThemeFactory.Label("From storage:", 22, ThemeFactory.Cream, true));
            var invRow = new HFlowContainer();
            invRow.AddThemeConstantOverride("h_separation", 6);
            invRow.AddThemeConstantOverride("v_separation", 6);
            bool anyInv = false;
            foreach (var item in Svc.Data.Items)
            {
                int count = Svc.InventoryCount(item.Id);
                if (count <= 0 || string.IsNullOrEmpty(item.Mesh) && item.Kind != "toy") continue;
                anyInv = true;
                var b = ThemeFactory.ChipButton($"{item.Name} x{count}", item.Id == _editItemId);
                string capturedId = item.Id;
                b.Pressed += () =>
                {
                    Audio?.Click();
                    _editItemId = capturedId; _selectedPlaced = -1;
                    _editX = 0; _editZ = 0; _editRot = 0;
                    BuildEdit();
                };
                invRow.AddChild(b);
            }
            if (!anyInv) box.AddChild(ThemeFactory.Label("Storage is empty — buy furniture in the Shop.", 20, ThemeFactory.Lavender));
            box.AddChild(invRow);

            if (!string.IsNullOrEmpty(_editItemId))
            {
                var item = Svc.Data.Item(_editItemId);
                box.AddChild(ThemeFactory.Label($"Placing: {item.Name} at ({_editX},{_editZ}) rot {_editRot * 90}°", 22, ThemeFactory.Peach));
                AddNudgeRow(box, dx => NudgeGhost(dx, 0), dy => NudgeGhost(0, dy));
                var row2 = new HBoxContainer();
                var rot = ThemeFactory.SecondaryButton("Rotate", 22);
                Wire(rot, () => { _editRot = (_editRot + 1) % 4; BuildEdit(); });
                var place = ThemeFactory.PrimaryButton("Place", 24);
                Wire(place, () =>
                {
                    if (Svc.Place(_editItemId, _editX, _editZ, _editRot, out var m))
                    {
                        _editStatus.Text = m; Toast("Placed!");
                        World?.ClearGhost(); OnExternalStateChanged?.Invoke();
                    }
                    else if (_editStatus != null) _editStatus.Text = m;
                    BuildEdit();
                });
                row2.AddChild(rot); row2.AddChild(place);
                box.AddChild(row2);
                UpdateGhost();
            }

            box.AddChild(ThemeFactory.Label("In the room (tap to select):", 22, ThemeFactory.Cream, true));
            var placedRow = new HFlowContainer();
            placedRow.AddThemeConstantOverride("h_separation", 6);
            placedRow.AddThemeConstantOverride("v_separation", 6);
            for (int i = 0; i < s.PlacedItems.Count; i++)
            {
                var p = s.PlacedItems[i];
                var item = Svc.Data.Item(p.ItemId);
                var b = ThemeFactory.ChipButton($"{i + 1}. {item?.Name ?? p.ItemId}", i == _selectedPlaced);
                int captured = i;
                b.Pressed += () => { Audio?.Click(); _selectedPlaced = captured; BuildEdit(); };
                placedRow.AddChild(b);
            }
            box.AddChild(placedRow);

            if (_selectedPlaced >= 0 && _selectedPlaced < s.PlacedItems.Count)
            {
                var p = s.PlacedItems[_selectedPlaced];
                var item = Svc.Data.Item(p.ItemId);
                box.AddChild(ThemeFactory.Label($"Selected: {item?.Name} at ({p.GridX},{p.GridZ}) rot {p.RotationSteps * 90}°", 22, ThemeFactory.Peach));
                AddNudgeRow(box,
                    dx => { var pp = s.PlacedItems[_selectedPlaced]; Svc.MovePlaced(_selectedPlaced, pp.GridX + dx, pp.GridZ, pp.RotationSteps); OnExternalStateChanged?.Invoke(); BuildEdit(); },
                    dz => { var pp = s.PlacedItems[_selectedPlaced]; Svc.MovePlaced(_selectedPlaced, pp.GridX, pp.GridZ + dz, pp.RotationSteps); OnExternalStateChanged?.Invoke(); BuildEdit(); });
                var row3 = new HBoxContainer();
                var rot = ThemeFactory.SecondaryButton("Rotate", 22);
                Wire(rot, () => { Svc.RotatePlaced(_selectedPlaced); OnExternalStateChanged?.Invoke(); BuildEdit(); });
                var rem = ThemeFactory.DangerButton("Remove", 22);
                Wire(rem, () => { Svc.RemovePlaced(_selectedPlaced); _selectedPlaced = -1; OnExternalStateChanged?.Invoke(); BuildEdit(); });
                row3.AddChild(rot); row3.AddChild(rem);
                box.AddChild(row3);
            }
            var done = ThemeFactory.PrimaryButton("Done", 26);
            done.CustomMinimumSize = new Vector2(0, 60);
            Wire(done, ExitEditMode);
            box.AddChild(done);
        }

        private void AddNudgeRow(VBoxContainer box, Action<int> moveX, Action<int> moveZ)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var left = ThemeFactory.SecondaryButton("◀", 24); left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var right = ThemeFactory.SecondaryButton("▶", 24); right.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var up = ThemeFactory.SecondaryButton("▲", 24); up.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var down = ThemeFactory.SecondaryButton("▼", 24); down.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            Wire(left, () => moveX(-1)); Wire(right, () => moveX(1));
            Wire(up, () => moveZ(-1)); Wire(down, () => moveZ(1));
            row.AddChild(left); row.AddChild(right); row.AddChild(up); row.AddChild(down);
            box.AddChild(row);
        }

        private void NudgeGhost(int dx, int dz)
        {
            var item = Svc.Data.Item(_editItemId);
            if (item == null) return;
            int nx = Mathf.Clamp(_editX + dx, 0, Svc.GridSize - 1);
            int nz = Mathf.Clamp(_editZ + dz, 0, Svc.GridSize - 1);
            _editX = nx; _editZ = nz;
            BuildEdit();
        }

        private void UpdateGhost()
        {
            if (World == null || string.IsNullOrEmpty(_editItemId)) return;
            var item = Svc.Data.Item(_editItemId);
            if (item == null) return;
            bool valid = Svc.CanPlaceAt(_editItemId, _editX, _editZ, _editRot, -1);
            World.SetGhost(item.Mesh, item, _editX, _editZ, _editRot, valid);
        }

        // ---- QUESTS & ACHIEVEMENTS ---------------------------------------------------------------
        private void BuildQuests()
        {
            var screen = EnsureScreen("quests", ThemeFactory.DeepPurple);
            var box = VBoxOf(screen);
            ClearChildren(box);
            var s = Svc.State;
            box.AddChild(ThemeFactory.Label("Daily Quests", 34, ThemeFactory.Peach, true));
            foreach (var id in s.DailyQuestIds)
            {
                var t = Svc.Data.QuestTemplates.Find(q => q.Id == id);
                if (t == null) continue;
                int target = Progression.QuestTargetFor(s.DailyQuestDate, t);
                int prog = s.DailyQuestProgress.TryGetValue(id, out var v) ? v : 0;
                bool claimed = s.ClaimedQuests.Contains(id);
                var card = ThemeFactory.Card(ThemeFactory.RoyalPurple);
                var cv = new VBoxContainer();
                cv.AddChild(ThemeFactory.Label($"{t.Name} — {Math.Min(prog, target)}/{target}", 24, ThemeFactory.Cream, true));
                cv.AddChild(ThemeFactory.Label($"Reward: {t.KibbleReward} Kibbles" + (t.SparkleReward > 0 ? $" + {t.SparkleReward} Sparkles" : ""), 20, ThemeFactory.LightGreen));
                var bar = ThemeFactory.Bar(ThemeFactory.Mint, target);
                bar.Value = Math.Min(prog, target);
                cv.AddChild(bar);
                var claim = ThemeFactory.PrimaryButton(claimed ? "Claimed" : prog >= target ? "Claim" : "In progress", 22);
                claim.Disabled = claimed || prog < target;
                string captured = id;
                Wire(claim, () => { if (Svc.ClaimQuest(captured)) { Toast("Quest claimed!"); Audio?.Pop(); BuildQuests(); RefreshTopBar(); } });
                cv.AddChild(claim);
                card.AddChild(cv);
                box.AddChild(card);
            }
            // Weekly goal
            var wk = ThemeFactory.Card(ThemeFactory.RoyalPurple);
            var wv = new VBoxContainer();
            wv.AddChild(ThemeFactory.Label($"Weekly goal: {s.WeeklyFocusMinutes}/{Svc.Data.Economy.WeeklyGoalMinutes} min", 24, ThemeFactory.Cream, true));
            var wbar = ThemeFactory.Bar(ThemeFactory.LightGreen, Svc.Data.Economy.WeeklyGoalMinutes);
            wbar.Value = Math.Min(s.WeeklyFocusMinutes, Svc.Data.Economy.WeeklyGoalMinutes);
            wv.AddChild(wbar);
            wv.AddChild(ThemeFactory.Label(s.WeeklySparkleClaimed == 1 ? "Reward claimed — nice week!" : $"Reward: {Svc.Data.Economy.WeeklySparkles} Sparkles (auto-granted)", 20, ThemeFactory.Lavender));
            wk.AddChild(wv);
            box.AddChild(wk);

            box.AddChild(ThemeFactory.Label("Achievements", 32, ThemeFactory.Peach, true));
            foreach (var a in Svc.Data.Achievements)
            {
                bool un = s.UnlockedAchievements.Contains(a.Id);
                int val = Progression.MetricValue(s, a.Metric);
                var card = ThemeFactory.Card(un ? ThemeFactory.RoyalPurple : new Color(ThemeFactory.Night, 0.85f));
                var cv = new VBoxContainer();
                cv.AddChild(ThemeFactory.Label($"{(un ? "★" : "☆")} {a.Name} — {Math.Min(val, a.Threshold)}/{a.Threshold}", 22, un ? ThemeFactory.LightGreen : ThemeFactory.Lavender, true));
                cv.AddChild(ThemeFactory.Label($"{a.Description} (+{a.Sparkles} Sparkles)", 20, ThemeFactory.Cream));
                card.AddChild(cv);
                box.AddChild(card);
            }
        }

        // ---- SETTINGS / MORE ----------------------------------------------------------------------
        private void BuildSettings()
        {
            var screen = EnsureScreen("settings", ThemeFactory.DeepPurple);
            var box = VBoxOf(screen);
            ClearChildren(box);
            var st = Svc.State.Settings;
            box.AddChild(ThemeFactory.Label("Settings & Focus Safety", 32, ThemeFactory.Peach, true));
            box.AddChild(ThemeFactory.Label($"Grace period: {st.GraceSeconds}s (time to return before a session fails)", 22));
            var grace = new HSlider { MinValue = 2, MaxValue = 30, Step = 1, Value = st.GraceSeconds };
            grace.CustomMinimumSize = new Vector2(0, 48);
            grace.ValueChanged += v =>
            {
                st.GraceSeconds = (int)v;
                Svc.ApplySettings();
                OnSettingsChanged?.Invoke();
                BuildSettings();
            };
            box.AddChild(grace);
            AddToggle(box, "Keep screen on while cooking", st.KeepScreenOn, v => { st.KeepScreenOn = v; Svc.ApplySettings(); OnSettingsChanged?.Invoke(); });
            AddToggle(box, "Incoming calls don't fail a session", st.ExemptCalls, v => { st.ExemptCalls = v; Svc.ApplySettings(); });
            AddToggle(box, "Notification peeks don't fail a session", st.ExemptNotifications, v => { st.ExemptNotifications = v; Svc.ApplySettings(); });
            AddToggle(box, "Sound effects", st.SoundOn, v => { st.SoundOn = v; Svc.ApplySettings(); OnSettingsChanged?.Invoke(); });
            AddToggle(box, "Reduced motion", st.ReducedMotion, v => { st.ReducedMotion = v; Svc.ApplySettings(); OnSettingsChanged?.Invoke(); });
            AddToggle(box, "Strict mode: Android screen pinning", st.StrictLockTask, v =>
            {
                if (v)
                {
                    ShowConfirm("Enable strict screen pinning?",
                        "While cooking, Android will pin Purr Kitchen so Home/Recents can't leave it. To exit pinning: hold Back + Recents together (Android may ask to unpin). This is the strictest focus mode — only enable if you want it.",
                        () => { st.StrictLockTask = true; Svc.ApplySettings(); OnSettingsChanged?.Invoke(); BuildSettings(); });
                }
                else { st.StrictLockTask = false; Svc.ApplySettings(); OnSettingsChanged?.Invoke(); BuildSettings(); }
            });

            var perm = ThemeFactory.Card(ThemeFactory.RoyalPurple);
            var pv = new VBoxContainer();
            pv.AddChild(ThemeFactory.Label("Privacy & permissions", 24, ThemeFactory.Peach, true));
            pv.AddChild(ThemeFactory.Label("Offline-first: no account, no internet, no tracking. Progress is saved only on this device.\n• Keep-screen-on: only during cooking sessions (optional, toggle above).\n• Notifications (optional plugin): only 'food ready' after a finished session.\n• Screen-off detection: pressing the power button never fails a session.", 20));
            perm.AddChild(pv);
            box.AddChild(perm);

            if (OS.IsDebugBuild())
            {
                box.AddChild(ThemeFactory.Label("Debug menu (dev builds only)", 26, ThemeFactory.Danger, true));
                var dbg = new VBoxContainer();
                dbg.AddThemeConstantOverride("separation", 8);
                AddDebugButton(dbg, "+1000 Kibbles, +10 Sparkles, +20 food", () => { Svc.DebugGrant(1000, 10, 20); RefreshTopBar(); });
                AddDebugButton(dbg, "Spawn a random cat", () => { Svc.DebugSpawnRandomCat(); OnExternalStateChanged?.Invoke(); Toast("A cat appears!"); });
                AddDebugButton(dbg, "Finish current session now", () => { Svc.DebugCompleteNow(); });
                AddDebugButton(dbg, "Reset all progress", () =>
                    ShowConfirm("Reset everything?", "All kibbles, cats, furniture and streaks will be deleted. This cannot be undone.",
                        () => { Svc.DebugResetSave(); OnExternalStateChanged?.Invoke(); Show("home"); Toast("Fresh start!"); }));
                box.AddChild(dbg);
            }

            box.AddChild(ThemeFactory.Label("Purr Kitchen v0.1.0 — Godot 4.8 Mono, portrait. Assets: Kenney CC0 (see ASSET_CREDITS.md).", 18, ThemeFactory.Lavender));
            var rule = ThemeFactory.Label("How focus works: leaving the app starts the grace timer. The countdown itself uses monotonic time, so changing the device clock can't skip cooking. Power-button screen-off is always exempt. If the app is killed mid-session, that session fails on next launch — everything else is safe.", 20, ThemeFactory.Cream);
            box.AddChild(rule);
        }

        private void AddDebugButton(VBoxContainer parent, string text, Action action)
        {
            var b = ThemeFactory.SecondaryButton(text, 22);
            Wire(b, action);
            parent.AddChild(b);
        }

        private void AddToggle(VBoxContainer parent, string text, bool value, Action<bool> onChanged)
        {
            var row = new HBoxContainer();
            var check = new CheckBox { ButtonPressed = value, Text = "", FocusMode = Control.FocusModeEnum.None };
            check.CustomMinimumSize = new Vector2(64, 52);
            check.Toggled += v => onChanged(v);
            var lbl = ThemeFactory.Label(text, 22);
            lbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(check); row.AddChild(lbl);
            parent.AddChild(row);
        }

        // ---- dialogs / toast / onboarding ---------------------------------------------------------
        public void ShowConfirm(string title, string body, Action onConfirm)
        {
            ClearChildren(_dialogRoot);
            var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f) };
            dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _dialogRoot.AddChild(dim);
            var center = new CenterContainer();
            center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            var card = ThemeFactory.Card(ThemeFactory.DeepPurple);
            card.CustomMinimumSize = new Vector2(560, 0);
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 12);
            v.AddChild(ThemeFactory.Label(title, 30, ThemeFactory.Peach, true));
            v.AddChild(ThemeFactory.Label(body, 22));
            var row = new HBoxContainer();
            var cancel = ThemeFactory.SecondaryButton("Cancel", 24);
            cancel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var confirm = ThemeFactory.PrimaryButton("Confirm", 24);
            confirm.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _dialogConfirm = onConfirm;
            cancel.Pressed += () => { Audio?.Click(); _dialogRoot.Visible = false; };
            confirm.Pressed += () =>
            {
                Audio?.Pop();
                _dialogRoot.Visible = false;
                _dialogConfirm?.Invoke();
            };
            row.AddChild(cancel); row.AddChild(confirm);
            v.AddChild(row);
            card.AddChild(v);
            center.AddChild(card);
            _dialogRoot.AddChild(center);
            _dialogRoot.Visible = true;
        }

        public void Toast(string message)
        {
            if (_toastLabel == null || _toastPanel == null || !IsInsideTree()) return;
            _toastLabel.Text = message;
            _toastPanel.Visible = true;
            _toastPanel.Modulate = Colors.White;
            _toastTween?.Kill();
            _toastTween = CreateTween();
            _toastTween.TweenInterval(2.4);
            _toastTween.TweenProperty(_toastPanel, "modulate:a", 0.0f, 0.6);
            _toastTween.TweenCallback(Callable.From(() => { if (_toastPanel != null) _toastPanel.Visible = false; }));
        }

        private Label BuildToast()
        {
            _toastPanel = ThemeFactory.Card(new Color(ThemeFactory.RoyalPurple, 0.95f));
            _toastPanel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
            _toastPanel.OffsetLeft = -310; _toastPanel.OffsetRight = 310; _toastPanel.OffsetTop = -175; _toastPanel.OffsetBottom = -105;
            _toastPanel.MouseFilter = Control.MouseFilterEnum.Ignore; // never block gameplay taps
            _toastLabel = ThemeFactory.Label("", 22, ThemeFactory.Cream);
            _toastLabel.HorizontalAlignment = HorizontalAlignment.Center;
            _toastLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
            _toastPanel.AddChild(_toastLabel);
            _toastPanel.Visible = false;
            AddChild(_toastPanel);
            return _toastLabel;
        }

        public void ShowToastWidget() { if (_toastLabel == null) BuildToast(); }

        private int _onboardStep;
        private readonly string[] _onboardPages =
        {
            "Welcome to Purr Kitchen!\n\nPick a focus time, stay in the app, and your avatar cooks a feast for the cats. Finish, and everyone eats.",
            "One rule matters:\n\nLeave the app for longer than the grace period and that session's food is lost. Pressing the power button (screen off) never counts against you.",
            "Cook daily to keep your streak, stockpile food for visiting cats, and spend Kibbles on furniture and upgrades. Rare cats love consistent cooks.\n\nReady?"
        };

        public void MaybeShowOnboarding()
        {
            if (Svc.State.HasSeenOnboarding) return;
            _onboardStep = 0;
            ShowOnboardPage();
        }

        private void ShowOnboardPage()
        {
            ShowConfirm("Welcome to Purr Kitchen", _onboardPages[_onboardStep], () =>
            {
                _onboardStep++;
                if (_onboardStep < _onboardPages.Length) ShowOnboardPage();
                else { Svc.State.HasSeenOnboarding = true; Svc.Save(); }
            });
        }
    }
}
