using System;

namespace PurrKitchen.Core
{
    /// <summary>Balance numbers. Loaded from data/economy.json; defaults mirror that file.</summary>
    public sealed class EconomyConfig
    {
        public int KibblesPerMinute = 2;
        public double LongBonus60 = 1.25;   // >=60 min multiplier
        public double LongBonus90 = 1.50;   // >=90 min multiplier
        public double KitchenTierBonus = 0.25; // +25% per tier above 1
        public double StreakPerDay = 0.02;  // +2% per streak day
        public double StreakCapDays = 14;   // cap at +28%
        public double GoldenWhiskPerk = 0.15;
        public int FoodPer10Minutes = 1;
        public int SparklesPerHourSession = 1; // sessions >=60 min
        public int MinutesForStreakSparkles = 7; // every 7-day streak: +5 sparkles
        public int SparklesPerStreakMilestone = 5;
        public int WeeklyGoalMinutes = 300;
        public int WeeklySparkles = 10;
        public int StarterKibbles = 60;
        public double FoodHoursPerCatPerUnit = 8.0; // 1 food unit feeds 1 cat for 8h
    }

    /// <summary>Pure reward maths — unit-tested, no engine types.</summary>
    public static class Economy
    {
        public static SessionReward RewardFor(int minutes, int kitchenTier, int streakDays,
            bool hasGoldenWhisk, EconomyConfig cfg)
        {
            if (minutes <= 0) throw new ArgumentOutOfRangeException(nameof(minutes));
            cfg = cfg ?? new EconomyConfig();

            double mult = 1.0;
            if (minutes >= 90) mult *= cfg.LongBonus90;
            else if (minutes >= 60) mult *= cfg.LongBonus60;
            mult *= 1.0 + Math.Max(0, kitchenTier - 1) * cfg.KitchenTierBonus;
            mult *= 1.0 + Math.Min(streakDays, cfg.StreakCapDays) * cfg.StreakPerDay;
            if (hasGoldenWhisk) mult *= 1.0 + cfg.GoldenWhiskPerk;

            int kibbles = (int)Math.Round(minutes * cfg.KibblesPerMinute * mult);
            int food = Math.Max(1, minutes / 10) + (kitchenTier - 1) * Math.Max(1, minutes / 25);
            int sparkles = minutes >= 60 ? cfg.SparklesPerHourSession : 0;

            return new SessionReward
            {
                Minutes = minutes,
                Kibbles = kibbles,
                FoodUnits = food,
                Sparkles = sparkles,
                RecipeName = RecipeFor(minutes, kitchenTier)
            };
        }

        /// <summary>Higher-tier recipes unlock with longer timers and better kitchens.</summary>
        public static string RecipeFor(int minutes, int kitchenTier)
        {
            if (minutes >= 90 && kitchenTier >= 3) return "Lavish Starlight Banquet";
            if (minutes >= 90) return "Grand Fish Feast";
            if (minutes >= 60 && kitchenTier >= 2) return "Slow-Braised Salmon Platter";
            if (minutes >= 60) return "Herb-roasted Chicken Dinner";
            if (minutes >= 30) return "Warm Tuna & Veggie Bowls";
            if (minutes >= 15) return "Steamy Fish Broth";
            return "Quick Cat Snack Plate";
        }

        /// <summary>Streak multiplier preview used by the timer picker UI.</summary>
        public static double StreakMultiplier(int streakDays, EconomyConfig cfg)
        {
            cfg = cfg ?? new EconomyConfig();
            return 1.0 + Math.Min(Math.Max(0, streakDays), cfg.StreakCapDays) * cfg.StreakPerDay;
        }
    }
}
