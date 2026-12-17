using System;
using System.Collections.Generic;
using System.Globalization;

namespace PurrKitchen.Core
{
    /// <summary>Streak, daily-quest and achievement rules (pure, date-injected).</summary>
    public static class Progression
    {
        public static string DateKey(DateTime d) => d.ToString("yyyy-MM-dd");

        /// <summary>
        /// Record a completed focus day. Returns sparkles earned from a
        /// 7-day milestone today (0 normally). Completing again the same day
        /// does not inflate the streak.
        /// </summary>
        public static int RecordFocusDay(PlayerState s, DateTime today, EconomyConfig cfg)
        {
            string key = DateKey(today.Date);
            if (s.LastFocusDate == key) return 0;
            var yesterday = today.Date.AddDays(-1);
            s.StreakDays = (s.LastFocusDate == DateKey(yesterday) && s.StreakDays > 0) ? s.StreakDays + 1 : 1;
            s.LastFocusDate = key;
            s.LongestStreak = Math.Max(s.LongestStreak, s.StreakDays);
            int milestone = cfg.SparklesPerStreakMilestone;
            return (cfg.MinutesForStreakSparkles > 0 && s.StreakDays % cfg.MinutesForStreakSparkles == 0)
                ? milestone : 0;
        }

        /// <summary>A failed/abandoned session breaks the current streak (longest is kept).</summary>
        public static void BreakStreak(PlayerState s) => s.StreakDays = 0;

        public static string WeekKey(DateTime d)
        {
            var cal = CultureInfo.InvariantCulture.Calendar;
            int week = cal.GetWeekOfYear(d.Date, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
            return $"{d.Year:0000}-W{week:00}";
        }

        /// <summary>Stable FNV-1a hash (string.GetHashCode is randomized per process in .NET).</summary>
        public static int StableHash(string text)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in text) { h ^= c; h *= 16777619; }
                return (int)h;
            }
        }

        /// <summary>Deterministic daily quest targets for a given date + template.</summary>
        public static int QuestTargetFor(string dateKey, QuestTemplateDef t)
        {
            var rng = new Random(StableHash(dateKey + "|" + t.Id));
            return t.MinTarget >= t.MaxTarget ? t.MinTarget : rng.Next(t.MinTarget, t.MaxTarget + 1);
        }

        public static void EnsureDailyQuests(PlayerState s, DateTime today, GameData data)
        {
            string key = DateKey(today.Date);
            if (s.DailyQuestDate == key && s.DailyQuestIds.Count > 0) return;
            s.DailyQuestDate = key;
            s.DailyQuestProgress = new Dictionary<string, int>();
            s.ClaimedQuests = new List<string>();
            s.DailyQuestIds = new List<string>();
            // Pick up to 3 templates deterministically (seed = date), stable across launches.
            var order = new List<QuestTemplateDef>(data.QuestTemplates);
            order.Sort((a, b) => StableHash(key + a.Id).CompareTo(StableHash(key + b.Id)));
            for (int i = 0; i < Math.Min(3, order.Count); i++)
            {
                s.DailyQuestIds.Add(order[i].Id);
                s.DailyQuestProgress[order[i].Id] = 0;
            }
        }

        public static int MetricValue(PlayerState s, string metric)
        {
            switch (metric)
            {
                case "sessions_completed": return s.CompletedSessions;
                case "total_minutes": return s.TotalFocusMinutes;
                case "streak_days": return s.LongestStreak;
                case "cats_discovered": return s.DiscoveredCatTypes.Count;
                case "food_produced": return s.TotalFoodProduced;
                case "kibbles_earned": return s.TotalKibblesEarned;
                default: return 0;
            }
        }

        /// <summary>Unlock any newly-earned achievements; returns their names for a toast.</summary>
        public static List<string> CheckAchievements(PlayerState s, GameData data)
        {
            var unlocked = new List<string>();
            foreach (var a in data.Achievements)
            {
                if (s.UnlockedAchievements.Contains(a.Id)) continue;
                if (MetricValue(s, a.Metric) >= a.Threshold)
                {
                    s.UnlockedAchievements.Add(a.Id);
                    s.Sparkles += a.Sparkles;
                    unlocked.Add(a.Name);
                }
            }
            return unlocked;
        }
    }
}
