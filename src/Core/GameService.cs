using System;
using System.Collections.Generic;

namespace PurrKitchen.Core
{
    /// <summary>
    /// Orchestrator / application service. Owns game state + timer and exposes
    /// intents the UI calls (start session, buy, place, claim...). Pure C#:
    /// the Godot layer only renders state and forwards input/focus events.
    /// Events: Changed (save + refresh UI), SessionEnded, Toast (short messages).
    /// </summary>
    public sealed class GameService
    {
        public GameData Data { get; }
        public PlayerState State { get; private set; }
        public FocusSessionTimer Timer { get; }
        public bool LoadedWithKilledSession { get; private set; }

        public event Action<SessionOutcome> SessionEnded;
        public event Action Changed;
        public event Action<string> Toast;

        private readonly SaveService _save;
        private readonly IMonotonicClock _mono;
        private readonly IWallClock _wall;
        private readonly Random _rng;

        public GameService(GameData data, SaveService save, IMonotonicClock mono, IWallClock wall, Random rng = null)
        {
            Data = data; _save = save; _mono = mono; _wall = wall;
            _rng = rng ?? new Random();
            Timer = new FocusSessionTimer(mono);
            State = _save.Load();
            LoadedWithKilledSession = DetectKilledSession();
            GrantStarterKitIfFresh();
            ApplyOfflineDecay();
            Progression.EnsureDailyQuests(State, _wall.TodayLocal, Data);
            SyncTimerSettings();
        }

        // ---- lifecycle -----------------------------------------------------
        /// <summary>Leftover ActiveSession on launch = killed/rebooted mid-session => failed (spec §3.6).</summary>
        private bool DetectKilledSession()
        {
            if (State.ActiveSession == null) return false;
            State.ActiveSession = null;
            State.FailedSessions++;
            Progression.BreakStreak(State);
            State.LastSessionNotice = "Oh no — your last cooking session was interrupted and the food was lost. The cats are hungry, but all your other progress is safe.";
            return true;
        }

        private void GrantStarterKitIfFresh()
        {
            if (State.OwnedItems.Count > 0) return;
            State.Kibbles += Data.Economy.StarterKibbles;
            foreach (var id in new[] { "sofa", "rug_round", "plant", "cat_bed", "chair" })
                if (Data.Item(id) != null) State.OwnedItems.Add(id);
            PlaceStarter("sofa", 1, 4, 0); PlaceStarter("rug_round", 3, 4, 0);
            PlaceStarter("cat_bed", 5, 5, 0); PlaceStarter("plant", 0, 0, 0); PlaceStarter("chair", 5, 3, 0);
            if (State.Cats.Count == 0 && Data.Cats.Count > 0) SpawnCat(Data.Cats[0]);
            Save();
        }

        private void PlaceStarter(string id, int x, int z, int rot)
        {
            if (CanPlaceAt(id, x, z, rot, -1))
                State.PlacedItems.Add(new PlacedItem { ItemId = id, GridX = x, GridZ = z, RotationSteps = rot });
        }

        /// <summary>Offline food decay since the last save (calendar time — progression, not the timer).</summary>
        public void ApplyOfflineDecay()
        {
            if (string.IsNullOrEmpty(State.LastSaveUtcIso)) return;
            if (!DateTime.TryParse(State.LastSaveUtcIso, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var last)) return;
            double hours = (_wall.UtcNow - last).TotalHours;
            if (hours <= 0) return;
            CatLogic.ConsumeForElapsed(State, hours, Data.Economy);
            if (CatLogic.ShouldOneCatLeave(State) && State.Cats.Count > 0)
                State.Cats.RemoveAt(State.Cats.Count - 1); // gentle: one drifts off, stays in catalog
        }

        public void Save()
        {
            _save.Save(State, _wall.UtcNow);
            Changed?.Invoke();
        }

        private void SyncTimerSettings()
        {
            Timer.GraceSeconds = Math.Max(1, State.Settings.GraceSeconds);
            Timer.ExemptCalls = State.Settings.ExemptCalls;
            Timer.ExemptNotifications = State.Settings.ExemptNotifications;
        }

        public void ApplySettings()
        {
            SyncTimerSettings();
            Save();
        }

        // ---- focus session ---------------------------------------------------
        public SessionReward PreviewReward(int minutes) =>
            Economy.RewardFor(minutes, State.KitchenTier, State.StreakDays, HasGoldenWhisk, Data.Economy);

        public bool HasGoldenWhisk => State.GrantedPerks.Contains("golden_whisk");

        public void StartSession(int minutes)
        {
            if (Timer.IsActive) return;
            SyncTimerSettings();
            Timer.Start(minutes);
            State.ActiveSession = new ActiveSessionRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                PlannedMinutes = minutes,
                StartedUtcIso = _wall.UtcNow.ToString("o"),
                StartedElapsedMs = _mono.ElapsedMilliseconds
            };
            Save(); // persist BEFORE cooking: a kill from here on must be detectable
        }

        /// <summary>Frame tick from the presentation layer. Finishes the session on timer transitions.</summary>
        public void Tick()
        {
            if (Timer.Tick()) FinishByTimerState();
        }

        public void NotifyFocusLost(FocusLossReason reason) => Timer.NotifyFocusLost(reason);
        public void NotifyFocusRegained() => Timer.NotifyFocusRegained();

        public void GiveUp()
        {
            if (!Timer.IsActive) return;
            Timer.GiveUp();
            FinishByTimerState();
        }

        /// <summary>Dev builds only: skip to the end of the timer.</summary>
        public void DebugCompleteNow()
        {
            if (!Timer.IsActive) return;
            Timer.DebugSkipToEnd();
            if (Timer.Tick()) FinishByTimerState();
        }

        private void FinishByTimerState()
        {
            int minutes = Timer.PlannedMinutes;
            switch (Timer.State)
            {
                case TimerState.Completed: FinishCompleted(minutes); break;
                case TimerState.FailedFocus: FinishFailed(SessionOutcomeKind.FailedFocus,
                    "You left the kitchen too long — the food spoiled and the cats went hungry."); break;
                case TimerState.FailedGiveUp: FinishFailed(SessionOutcomeKind.FailedGiveUp,
                    "Session abandoned. The cats understand… but they are hungry."); break;
            }
        }

        private void FinishCompleted(int minutes)
        {
            var reward = PreviewReward(minutes);
            State.Kibbles += reward.Kibbles;
            State.TotalKibblesEarned += reward.Kibbles;
            State.Sparkles += reward.Sparkles;
            State.FoodStock = Math.Min(999, State.FoodStock + reward.FoodUnits);
            State.TotalFoodProduced += reward.FoodUnits;
            State.TotalFocusMinutes += minutes;
            State.CompletedSessions++;
            int streakSparkles = Progression.RecordFocusDay(State, _wall.TodayLocal, Data.Economy);
            State.Sparkles += streakSparkles;

            // Daily / weekly progression
            Progression.EnsureDailyQuests(State, _wall.TodayLocal, Data);
            AddQuestProgress("minutes", minutes);
            AddQuestProgress("sessions", 1);
            AddQuestProgress("food", reward.FoodUnits);
            if (minutes >= 60) AddQuestProgress("long_session", 1);
            string week = Progression.WeekKey(_wall.TodayLocal);
            if (State.WeekKey != week) { State.WeekKey = week; State.WeeklyFocusMinutes = 0; State.WeeklySparkleClaimed = 0; }
            State.WeeklyFocusMinutes += minutes;
            if (State.WeeklyFocusMinutes >= Data.Economy.WeeklyGoalMinutes && State.WeeklySparkleClaimed == 0)
            {
                State.WeeklySparkleClaimed = 1;
                State.Sparkles += Data.Economy.WeeklySparkles;
                Toast?.Invoke($"Weekly goal complete! +{Data.Economy.WeeklySparkles} Sparkles");
            }

            foreach (var name in Progression.CheckAchievements(State, Data))
                Toast?.Invoke($"Achievement: {name}");

            State.ActiveSession = null;
            MaybeSpawnCat(); // a finished feast attracts visitors
            Save();
            SessionEnded?.Invoke(new SessionOutcome { Kind = SessionOutcomeKind.Completed, Reward = reward, Message = "The cats feast!" });
        }

        private void FinishFailed(SessionOutcomeKind kind, string message)
        {
            // Only THIS session's would-be rewards are lost; all prior progress stays (spec §6).
            State.FailedSessions++;
            Progression.BreakStreak(State);
            State.ActiveSession = null;
            State.LastSessionNotice = message;
            Save();
            SessionEnded?.Invoke(new SessionOutcome { Kind = kind, Reward = null, Message = message });
        }

        private void AddQuestProgress(string metric, int amount)
        {
            foreach (var id in State.DailyQuestIds)
            {
                var t = Data.QuestTemplates.Find(q => q.Id == id);
                if (t == null || t.Metric != metric) continue;
                State.DailyQuestProgress[id] = (State.DailyQuestProgress.TryGetValue(id, out var v) ? v : 0) + amount;
            }
        }

        // ---- cats ------------------------------------------------------------
        public void MaybeSpawnCat()
        {
            int target = CatLogic.TargetCatCount(State, Data);
            if (State.Cats.Count >= target || State.FoodStock <= 0) return;
            SpawnCat(null);
        }

        private CatInstance SpawnCat(CatTypeDef forced)
        {
            var def = forced ?? CatLogic.RollType(State, Data, _rng);
            string name = def.Name;
            int suffix = 2; string baseName = def.Name;
            while (State.Cats.Exists(c => c.Name == name)) name = baseName + " " + (suffix++);
            var cat = new CatInstance
            {
                InstanceId = Guid.NewGuid().ToString("N"), TypeId = def.Id, Name = name,
                Personality = def.Personality, Hunger = 30
            };
            State.Cats.Add(cat);
            if (!State.DiscoveredCatTypes.Contains(def.Id))
            {
                State.DiscoveredCatTypes.Add(def.Id);
                Toast?.Invoke($"New cat discovered: {def.Name}!");
            }
            return cat;
        }

        /// <summary>Periodic gentle check: hungry cats drift away one at a time.</summary>
        public void TickCats()
        {
            if (CatLogic.ShouldOneCatLeave(State) && State.Cats.Count > 0)
            {
                var gone = State.Cats[State.Cats.Count - 1];
                State.Cats.RemoveAt(State.Cats.Count - 1);
                Toast?.Invoke($"{gone.Name} wandered off looking for food. They can return later.");
                Save();
            }
        }

        // ---- shop & upgrades ---------------------------------------------------
        public bool CanAfford(ItemDef item) =>
            item != null && State.Kibbles >= item.PriceKibbles && State.Sparkles >= item.PriceSparkles;

        private bool AlreadyMaxedSpecial(string id)
        {
            switch (id)
            {
                case "kitchen_t2": return State.KitchenTier >= 2;
                case "kitchen_t3": return State.KitchenTier >= 3;
                case "house_t2": return State.HouseTier >= 2;
                case "house_t3": return State.HouseTier >= 3;
                case "perk_golden_whisk": return HasGoldenWhisk;
                default: return false;
            }
        }

        public bool Buy(string itemId, out string message)
        {
            var item = Data.Item(itemId);
            message = "";
            if (item == null) { message = "Unknown item."; return false; }
            if (AlreadyMaxedSpecial(itemId)) { message = "Already owned."; return false; }
            if (itemId == "kitchen_t3" && State.KitchenTier < 2) { message = "Needs Kitchen Tier 2 first."; return false; }
            if (itemId == "house_t3" && State.HouseTier < 2) { message = "Needs House Tier 2 first."; return false; }
            if (!CanAfford(item)) { message = "Not enough currency yet."; return false; }

            State.Kibbles -= item.PriceKibbles;
            State.Sparkles -= item.PriceSparkles;
            switch (item.Kind)
            {
                case "kitchen":
                    State.KitchenTier = itemId == "kitchen_t3" ? 3 : 2;
                    message = $"Kitchen upgraded to Tier {State.KitchenTier}!";
                    break;
                case "house":
                    State.HouseTier = itemId == "house_t3" ? 3 : 2;
                    message = $"House upgraded to Tier {State.HouseTier}!";
                    break;
                case "perk":
                    if (!State.GrantedPerks.Contains("golden_whisk")) State.GrantedPerks.Add("golden_whisk");
                    message = "Golden Whisk perk active: +15% Kibbles!";
                    break;
                case "wallpaper":
                    if (!State.OwnedItems.Contains(itemId)) State.OwnedItems.Add(itemId);
                    State.WallpaperId = itemId; message = "Wallpaper applied!";
                    break;
                case "floor":
                    if (!State.OwnedItems.Contains(itemId)) State.OwnedItems.Add(itemId);
                    State.FloorId = itemId; message = "Floor applied!";
                    break;
                case "outfit":
                    if (!State.OwnedItems.Contains(itemId)) State.OwnedItems.Add(itemId);
                    State.AvatarOutfit = itemId; message = "Outfit equipped!";
                    break;
                default:
                    State.OwnedItems.Add(itemId); // repeat buys allowed (multiple placements)
                    message = $"Bought {item.Name}! Place it in Edit Mode.";
                    break;
            }
            Save();
            return true;
        }

        /// <summary>Re-apply an already-owned wallpaper/floor/outfit without re-charging.</summary>
        public bool EquipStyle(string itemId, out string message)
        {
            message = "";
            var item = Data.Item(itemId);
            if (item == null || !State.OwnedItems.Contains(itemId)) { message = "You don't own that yet."; return false; }
            switch (item.Kind)
            {
                case "wallpaper": State.WallpaperId = itemId; message = "Wallpaper applied!"; break;
                case "floor": State.FloorId = itemId; message = "Floor applied!"; break;
                case "outfit": State.AvatarOutfit = itemId; message = "Outfit equipped!"; break;
                default: message = "That isn't a style item."; return false;
            }
            Save();
            return true;
        }

        // ---- decoration / edit mode --------------------------------------------
        public int GridSize => 8 + State.HouseTier * 2; // 10 / 12 / 14 (bigger rooms)

        public static (int W, int D) Footprint(ItemDef item, int rotationSteps) =>
            (rotationSteps % 2 == 0) ? (item.GridW, item.GridD) : (item.GridD, item.GridW);

        public bool CanPlaceAt(string itemId, int x, int z, int rot, int ignorePlacedIndex)
        {
            var item = Data.Item(itemId);
            if (item == null || string.IsNullOrEmpty(item.Mesh)) return false;
            if (x < 0 || z < 0) return false;
            var (w, d) = Footprint(item, rot);
            if (x + w > GridSize || z + d > GridSize) return false;
            for (int i = 0; i < State.PlacedItems.Count; i++)
            {
                if (i == ignorePlacedIndex) continue;
                var p = State.PlacedItems[i];
                var other = Data.Item(p.ItemId);
                if (other == null) continue;
                var (ow, od) = Footprint(other, p.RotationSteps);
                bool overlap = x < p.GridX + ow && x + w > p.GridX && z < p.GridZ + od && z + d > p.GridZ;
                if (overlap) return false;
            }
            return true;
        }

        /// <summary>Instances owned but not yet placed.</summary>
        public int InventoryCount(string itemId)
        {
            int owned = 0;
            foreach (var id in State.OwnedItems) if (id == itemId) owned++;
            int placed = 0;
            foreach (var p in State.PlacedItems) if (p.ItemId == itemId) placed++;
            return Math.Max(0, owned - placed);
        }

        public bool Place(string itemId, int x, int z, int rot, out string message)
        {
            message = "";
            if (InventoryCount(itemId) <= 0) { message = "You don't have one in storage."; return false; }
            if (!CanPlaceAt(itemId, x, z, rot, -1)) { message = "Can't place it there."; return false; }
            State.PlacedItems.Add(new PlacedItem { ItemId = itemId, GridX = x, GridZ = z, RotationSteps = rot });
            Save();
            return true;
        }

        public bool MovePlaced(int index, int x, int z, int rot)
        {
            if (index < 0 || index >= State.PlacedItems.Count) return false;
            var p = State.PlacedItems[index];
            if (!CanPlaceAt(p.ItemId, x, z, rot, index)) return false;
            p.GridX = x; p.GridZ = z; p.RotationSteps = rot;
            Save();
            return true;
        }

        public bool RemovePlaced(int index)
        {
            if (index < 0 || index >= State.PlacedItems.Count) return false;
            State.PlacedItems.RemoveAt(index);
            Save();
            return true;
        }

        public void RotatePlaced(int index)
        {
            if (index < 0 || index >= State.PlacedItems.Count) return;
            var p = State.PlacedItems[index];
            int next = (p.RotationSteps + 1) % 4;
            if (CanPlaceAt(p.ItemId, p.GridX, p.GridZ, next, index)) { p.RotationSteps = next; Save(); }
        }

        // ---- quests --------------------------------------------------------------
        public bool ClaimQuest(string templateId)
        {
            var t = Data.QuestTemplates.Find(q => q.Id == templateId);
            if (t == null || State.ClaimedQuests.Contains(templateId)) return false;
            int target = Progression.QuestTargetFor(State.DailyQuestDate, t);
            int prog = State.DailyQuestProgress.TryGetValue(templateId, out var v) ? v : 0;
            if (prog < target) return false;
            State.ClaimedQuests.Add(templateId);
            State.Kibbles += t.KibbleReward;
            State.TotalKibblesEarned += t.KibbleReward;
            State.Sparkles += t.SparkleReward;
            Progression.CheckAchievements(State, Data);
            Save();
            return true;
        }

        // ---- debug (dev builds only; UI gates this) ------------------------------
        public void DebugGrant(int kibbles, int sparkles, int food)
        {
            State.Kibbles += kibbles; State.Sparkles += sparkles;
            State.FoodStock = Math.Min(999, State.FoodStock + food);
            Save();
        }

        public void DebugSpawnRandomCat() { SpawnCat(null); Save(); }

        public void DebugResetSave()
        {
            var keep = State.Settings;
            State = new PlayerState { Settings = keep };
            GrantStarterKitIfFresh();
            Progression.EnsureDailyQuests(State, _wall.TodayLocal, Data);
            Save();
        }
    }
}
