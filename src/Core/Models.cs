using System.Collections.Generic;

namespace PurrKitchen.Core
{
    /// <summary>All persisted player progress in one DTO. Serialized to save.json.</summary>
    public sealed class PlayerState
    {
        public int Version = 1;
        public int Kibbles;
        public int Sparkles;
        public int FoodStock;
        public int KitchenTier = 1;   // 1..3
        public int HouseTier = 1;     // 1..3 (floor size / garden)
        public string AvatarOutfit = "lavender"; // cosmetic tint id

        // Streaks / stats
        public int StreakDays;
        public int LongestStreak;
        public string LastFocusDate = ""; // yyyy-MM-dd (local)
        public int TotalFocusMinutes;
        public int CompletedSessions;
        public int FailedSessions;
        public int TotalKibblesEarned;
        public int TotalFoodProduced;

        // Cats
        public List<CatInstance> Cats = new List<CatInstance>();
        public List<string> DiscoveredCatTypes = new List<string>();

        // Home decoration
        public List<string> OwnedItems = new List<string>();
        public List<PlacedItem> PlacedItems = new List<PlacedItem>();
        public string WallpaperId = "lavender";
        public string FloorId = "wood";

        // Progression
        public List<string> UnlockedAchievements = new List<string>();
        public List<string> GrantedPerks = new List<string>();
        public string DailyQuestDate = "";
        public Dictionary<string, int> DailyQuestProgress = new Dictionary<string, int>();
        public List<string> DailyQuestIds = new List<string>();
        public List<string> ClaimedQuests = new List<string>();
        public string WeekKey = "";
        public int WeeklyFocusMinutes;
        public int WeeklySparkleClaimed = 0; // 0/1

        public Settings Settings = new Settings();
        public ActiveSessionRecord ActiveSession; // non-null only mid-session (kill detection)
        public string LastSessionNotice = "";     // shown once on next launch
        public bool HasSeenOnboarding;
        public string LastSaveUtcIso = "";
    }

    public sealed class Settings
    {
        public bool KeepScreenOn = true;
        public int GraceSeconds = 5;          // 2..30, configurable
        public bool StrictLockTask = false;   // optional Android screen pinning
        public bool ExemptCalls = true;       // incoming call does not fail a session
        public bool ExemptNotifications = true; // notification shade peek does not fail
        public bool SoundOn = true;
        public bool ReducedMotion = false;
        public double MusicVolume = 0.5;
    }

    /// <summary>
    /// Written to disk the moment a session starts. If the process is killed
    /// or the device reboots mid-session, this record is still there on the
    /// next launch and the session is treated as failed (spec §3.6).
    /// ElapsedWallMs is deliberately NOT trusted for completion — monotonic
    /// time is used live; a leftover record always means "did not finish".
    /// </summary>
    public sealed class ActiveSessionRecord
    {
        public string Id;
        public int PlannedMinutes;
        public string StartedUtcIso;
        public long StartedElapsedMs; // monotonic at start (informational)
    }

    public sealed class CatInstance
    {
        public string InstanceId;
        public string TypeId;
        public string Name;
        public string Personality;
        public int Hunger; // 0 full .. 100 starving (presentation only)
    }

    public sealed class PlacedItem
    {
        public string ItemId;
        public int GridX;
        public int GridZ;
        public int RotationSteps; // 0..3 (90° steps)
    }

    // ---- Outcome of one focus session ------------------------------------
    public enum SessionOutcomeKind { Completed, FailedFocus, FailedGiveUp, FailedKilled }

    public sealed class SessionReward
    {
        public int Kibbles;
        public int FoodUnits;
        public int Sparkles;
        public string RecipeName;
        public int Minutes;
    }

    public sealed class SessionOutcome
    {
        public SessionOutcomeKind Kind;
        public SessionReward Reward; // null unless Completed
        public string Message;
    }
}
