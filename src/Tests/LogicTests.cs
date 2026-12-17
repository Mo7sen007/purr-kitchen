using System;
using System.Collections.Generic;
using Godot;
using PurrKitchen.Core;

namespace PurrKitchen.Tests
{
    /// <summary>
    /// Self-contained logic test runner (no test-framework dependency in the
    /// exported game). Run headless:  godot-mono --headless -- --run-tests
    /// Every test prints TEST PASS / TEST FAIL; exit info is in the log.
    /// </summary>
    public static class LogicTests
    {
        private static void True(bool cond, string msg) { if (!cond) throw new Exception("assert: " + msg); }
        private static void Eq<T>(T expected, T actual, string msg)
        { if (!Equals(expected, actual)) throw new Exception($"assert {msg}: expected {expected}, got {actual}"); }

        private static GameService NewService(out FakeClock mono, out FakeWallClock wall, InMemoryTextStore store = null, int seed = 42)
        {
            mono = new FakeClock(); wall = new FakeWallClock();
            var svc = new GameService(GameData.FromJson(null), new SaveService(store ?? new InMemoryTextStore()), mono, wall, new Random(seed));
            return svc;
        }

        public static int RunAll()
        {
            var tests = new List<(string Name, Action Body)>
            {
                ("timer completes at duration (monotonic)", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c); t.Start(25);
                    c.Advance(TimeSpan.FromMinutes(24)); True(!t.Tick() && t.IsActive, "still running at 24m");
                    c.Advance(TimeSpan.FromMinutes(1)); True(t.Tick(), "transition at 25m");
                    Eq(TimerState.Completed, t.State, "completed");
                }),
                ("timer wall-clock jump does not skip it", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c); t.Start(25);
                    c.Advance(TimeSpan.FromMinutes(5)); // wall clock may jump; monotonic did not
                    Eq(20.0, t.RemainingMs / 60000.0, "20m remain");
                }),
                ("focus loss -> grace -> return resumes", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c) { GraceSeconds = 5 }; t.Start(25);
                    t.NotifyFocusLost(FocusLossReason.LeftApp);
                    Eq(TimerState.Grace, t.State, "grace");
                    c.Advance(TimeSpan.FromSeconds(3)); t.NotifyFocusRegained();
                    Eq(TimerState.Running, t.State, "resumed");
                }),
                ("focus loss past grace fails", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c) { GraceSeconds = 5 }; t.Start(25);
                    t.NotifyFocusLost(FocusLossReason.LeftApp);
                    c.Advance(TimeSpan.FromSeconds(6)); True(t.Tick(), "failed transition");
                    Eq(TimerState.FailedFocus, t.State, "failed focus");
                }),
                ("screen-off (power button) never fails", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c); t.Start(25);
                    t.NotifyFocusLost(FocusLossReason.ScreenOff);
                    c.Advance(TimeSpan.FromMinutes(1)); t.Tick();
                    Eq(TimerState.Running, t.State, "screen off exempt");
                }),
                ("call exempt only when setting on", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c); t.Start(25);
                    t.ExemptCalls = true; t.NotifyFocusLost(FocusLossReason.IncomingCall);
                    Eq(TimerState.Running, t.State, "call exempt");
                    t.ExemptCalls = false; t.NotifyFocusLost(FocusLossReason.IncomingCall);
                    Eq(TimerState.Grace, t.State, "call not exempt");
                }),
                ("screen-off during grace extends it generously (power button)", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c) { GraceSeconds = 5, ScreenOffGraceSeconds = 120 };
                    t.Start(250);
                    t.NotifyFocusLost(FocusLossReason.LeftApp);
                    Eq(TimerState.Grace, t.State, "grace after leaving");
                    c.Advance(TimeSpan.FromSeconds(3));
                    t.NotifyFocusLost(FocusLossReason.ScreenOff); // display went off mid-grace
                    c.Advance(TimeSpan.FromSeconds(30));           // still off, well past 5s grace
                    True(!t.Tick() && t.State == TimerState.Grace, "screen-off grace survives the normal window");
                    c.Advance(TimeSpan.FromSeconds(95));           // past the 120s screen-off allowance
                    True(t.Tick(), "extended grace eventually expires");
                    Eq(TimerState.FailedFocus, t.State, "failed after extended grace");
                }),
                ("screen-off alone never starts a grace", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c); t.Start(25);
                    t.NotifyFocusLost(FocusLossReason.ScreenOff);
                    c.Advance(TimeSpan.FromMinutes(10)); t.Tick();
                    Eq(TimerState.Running, t.State, "pure screen-off is exempt");
                }),
                ("cancelled grace (focus blip) resumes running", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c) { GraceSeconds = 5 }; t.Start(25);
                    t.NotifyFocusLost(FocusLossReason.LeftApp);
                    Eq(TimerState.Grace, t.State, "leaving starts a grace");
                    t.CancelGrace();
                    Eq(TimerState.Running, t.State, "resumed");
                    c.Advance(TimeSpan.FromSeconds(30)); t.Tick();
                    Eq(TimerState.Running, t.State, "no failure after cancel");
                }),
                ("give up fails session", () => {
                    var c = new FakeClock(); var t = new FocusSessionTimer(c); t.Start(25);
                    t.GiveUp(); Eq(TimerState.FailedGiveUp, t.State, "gave up");
                }),
                ("economy base/long/streak/kitchen maths", () => {
                    var cfg = new EconomyConfig();
                    Eq(50, Economy.RewardFor(25, 1, 0, false, cfg).Kibbles, "25m base 25*2");
                    Eq(150, Economy.RewardFor(60, 1, 0, false, cfg).Kibbles, "60m: 60*2*1.25");
                    Eq(270, Economy.RewardFor(90, 1, 0, false, cfg).Kibbles, "90m: 90*2*1.5");
                    Eq(64, Economy.RewardFor(25, 1, 14, false, cfg).Kibbles, "streak cap +28%: 50*1.28");
                    Eq(50, Economy.RewardFor(25, 1, 99, false, cfg).Kibbles == 64 ? 50 : -1, "streak capped at 14 days");
                    Eq(75, Economy.RewardFor(30, 2, 0, false, cfg).Kibbles, "tier2: 60*1.25");
                    Eq(92, Economy.RewardFor(40, 1, 0, true, cfg).Kibbles, "golden whisk: 80*1.15");
                }),
                ("recipes unlock by length+tier", () => {
                    True(Economy.RecipeFor(10, 1).Contains("Snack"), "snack");
                    True(Economy.RecipeFor(90, 3).Contains("Banquet"), "banquet needs t3");
                    True(Economy.RecipeFor(90, 1).Contains("Grand"), "grand feast t1");
                }),
                ("save roundtrip + atomic temp gone", () => {
                    var store = new InMemoryTextStore(); var save = new SaveService(store);
                    var s = new PlayerState { Kibbles = 777 };
                    save.Save(s, DateTime.UtcNow);
                    True(!store.Exists(SaveService.TempFile), "tmp renamed");
                    Eq(777, save.Load().Kibbles, "roundtrip");
                }),
                ("save backup recovers corrupt main", () => {
                    var store = new InMemoryTextStore(); var save = new SaveService(store);
                    save.Save(new PlayerState { Kibbles = 10 }, DateTime.UtcNow);
                    save.Save(new PlayerState { Kibbles = 20 }, DateTime.UtcNow); // bak=10, main=20
                    store.Corrupt(SaveService.MainFile);
                    Eq(10, save.Load().Kibbles, "backup fallback");
                    store.Corrupt(SaveService.BackupFile);
                    Eq(0, save.Load().Kibbles, "both corrupt -> fresh");
                }),
                ("streak consecutive/gap/same-day/milestone", () => {
                    var s = new PlayerState(); var cfg = new EconomyConfig();
                    var d0 = new DateTime(2026, 12, 17);
                    Eq(0, Progression.RecordFocusDay(s, d0, cfg), "day1 no sparkles"); Eq(1, s.StreakDays, "1");
                    Eq(0, Progression.RecordFocusDay(s, d0, cfg), "same day no double"); Eq(1, s.StreakDays, "still 1");
                    Progression.RecordFocusDay(s, d0.AddDays(1), cfg); Eq(2, s.StreakDays, "2");
                    for (int i = 2; i < 7; i++) Progression.RecordFocusDay(s, d0.AddDays(i), cfg);
                    Eq(7, s.StreakDays, "7 days");
                    var s2 = new PlayerState(); Progression.RecordFocusDay(s2, d0, cfg);
                    Progression.RecordFocusDay(s2, d0.AddDays(3), cfg); Eq(1, s2.StreakDays, "gap resets to 1");
                }),
                ("full session grants rewards + achievement", () => {
                    var svc = NewService(out var mono, out _);
                    int kibBefore = svc.State.Kibbles;
                    svc.StartSession(25);
                    mono.Advance(TimeSpan.FromMinutes(25)); svc.Tick();
                    Eq(TimerState.Completed, svc.Timer.State, "completed");
                    True(svc.State.Kibbles >= kibBefore + 50, "kibbles granted");
                    Eq(1, svc.State.CompletedSessions, "1 session");
                    True(svc.State.UnlockedAchievements.Contains("first_session"), "first bake achievement");
                    True(svc.State.ActiveSession == null, "active cleared");
                }),
                ("failed session keeps prior progress, breaks streak", () => {
                    var svc = NewService(out var mono, out var wall);
                    svc.StartSession(25); mono.Advance(TimeSpan.FromMinutes(25)); svc.Tick();
                    int kib = svc.State.Kibbles; Eq(1, svc.State.StreakDays, "streak 1");
                    wall.AdvanceDays(1);
                    svc.StartSession(25); svc.NotifyFocusLost(FocusLossReason.LeftApp);
                    mono.Advance(TimeSpan.FromSeconds(10)); svc.Tick();
                    Eq(TimerState.FailedFocus, svc.Timer.State, "failed");
                    Eq(kib, svc.State.Kibbles, "kibbles unchanged by failure");
                    Eq(0, svc.State.StreakDays, "streak broken");
                    Eq(1, svc.State.FailedSessions, "failure counted");
                }),
                ("killed app mid-session detected on relaunch", () => {
                    var store = new InMemoryTextStore();
                    var a = NewService(out _, out _, store); a.StartSession(45);
                    var b = NewService(out _, out _, store); // relaunch, a never finished
                    True(b.LoadedWithKilledSession, "killed detected");
                    Eq(1, b.State.FailedSessions, "counted failed");
                    True(b.State.ActiveSession == null, "cleared");
                }),
                ("food stock decay & cat target", () => {
                    var s = new PlayerState { FoodStock = 10, HouseTier = 1 };
                    s.Cats.Add(new CatInstance());
                    CatLogic.ConsumeForElapsed(s, 16, new EconomyConfig()); // 1 cat * 16h / 8h = 2 units
                    Eq(8, s.FoodStock, "decayed 2");
                    var data = GameData.FromJson(null);
                    True(CatLogic.TargetCatCount(new PlayerState { FoodStock = 20, HouseTier = 2 }, data) >= 3, "target grows");
                }),
                ("grid placement collision/bounds/rotation", () => {
                    var svc = NewService(out _, out _);
                    True(!svc.CanPlaceAt("sofa", svc.GridSize - 1, 0, 0, -1), "out of bounds at right edge");
                    True(svc.CanPlaceAt("sofa", svc.GridSize - 2, 0, 0, -1), "sofa fits at right edge");
                    True(svc.CanPlaceAt("chair", svc.GridSize - 1, 0, 0, -1), "free cell ok");
                    var sofaIdx = svc.State.PlacedItems.FindIndex(p => p.ItemId == "sofa");
                    True(sofaIdx >= 0, "starter sofa placed");
                    var sp = svc.State.PlacedItems[sofaIdx];
                    True(!svc.CanPlaceAt("chair", sp.GridX, sp.GridZ, 0, -1), "overlap blocked");
                    True(svc.CanPlaceAt("sofa", sp.GridX, sp.GridZ, sp.RotationSteps, sofaIdx), "item can stay/re-place at its own cell when ignoring itself");
                }),
                ("shop afford/buy/wallpaper/kitchen gate", () => {
                    var svc = NewService(out _, out _);
                    True(svc.Buy("chair", out _), "buy chair with starter kibbles");
                    True(!svc.Buy("kitchen_t3", out var msg), "t3 gated");
                    True(msg.Contains("Tier 2"), "gate message");
                    True(svc.Buy("wallpaper_lavender", out _), "wallpaper free");
                    Eq("wallpaper_lavender", svc.State.WallpaperId, "applied");
                }),
                ("daily quests deterministic + claim flow", () => {
                    var svc = NewService(out var mono, out var wall);
                    Eq(3, svc.State.DailyQuestIds.Count, "3 quests");
                    var t = svc.Data.QuestTemplates.Find(q => q.Id == svc.State.DailyQuestIds[0]);
                    int a = Progression.QuestTargetFor(svc.State.DailyQuestDate, t);
                    int b = Progression.QuestTargetFor(svc.State.DailyQuestDate, t);
                    Eq(a, b, "stable target");
                    True(!svc.ClaimQuest(t.Id), "cannot claim before progress");
                    svc.StartSession(90); mono.Advance(TimeSpan.FromMinutes(90)); svc.Tick();
                    foreach (var id in svc.State.DailyQuestIds) svc.ClaimQuest(id);
                    True(svc.State.ClaimedQuests.Count >= 1, "at least one claimable after 90m");
                }),
                ("data JSON loader parses balance file shape", () => {
                    var json = "{\"economy\":{\"kibblesPerMinute\":3},\"cats\":[{\"id\":\"x\",\"name\":\"X\",\"rarity\":1,\"weight\":5}]}";
                    var d = GameData.FromJson(json);
                    Eq(3, d.Economy.KibblesPerMinute, "json economy");
                    Eq("X", d.Cats[0].Name, "json cat");
                    True(d.Items.Count > 0, "defaults fill missing sections");
                    True(GameData.DefaultCats().Exists(c => c.Id == "liya" && c.Rarity == 3 && c.Weight < 0.5), "Liya is a hard-to-get legendary");
                }),
            };

            int failures = 0;
            foreach (var (name, body) in tests)
            {
                try { body(); GD.Print($"TEST PASS {name}"); }
                catch (Exception ex) { failures++; GD.Print($"TEST FAIL {name}: {ex.Message}"); }
            }
            GD.Print($"TEST SUMMARY passed={tests.Count - failures}/{tests.Count} failures={failures}");
            return failures;
        }
    }
}
