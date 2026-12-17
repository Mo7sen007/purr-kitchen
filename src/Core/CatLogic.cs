using System;
using System.Collections.Generic;

namespace PurrKitchen.Core
{
    /// <summary>
    /// Cat visiting rules (spec §4): consistent players + enough food stock +
    /// comfort items attract more (and rarer) cats. Running out of food makes
    /// cats leave gently, one at a time — they stay in the collection book
    /// and can return later. Leaving is never punished beyond that.
    /// </summary>
    public static class CatLogic
    {
        public static bool Owns(PlayerState s, string itemId) => s.OwnedItems.Contains(itemId);

        public static int TargetCatCount(PlayerState s, GameData data)
        {
            int target = 1;
            if (s.FoodStock >= 5) target++;
            if (s.FoodStock >= 15) target++;
            target += Math.Max(0, s.HouseTier - 1);          // bigger house, more cats
            if (Owns(s, "cat_bed_deluxe")) target++;
            else if (Owns(s, "cat_bed")) target++;
            if (s.StreakDays >= 3) target++;
            int cap = 3 + s.HouseTier + (Owns(s, "cat_bed_deluxe") ? 1 : 0);
            return Math.Min(target, cap);
        }

        /// <summary>Weighted roll over cat types (rarity, streak and comfort items skew it).</summary>
        public static CatTypeDef RollType(PlayerState s, GameData data, Random rng)
        {
            double total = 0;
            var weights = new List<double>();
            foreach (var c in data.Cats)
            {
                double w = Math.Max(0.01, c.Weight);
                if (c.Rarity >= 2 && s.StreakDays >= 7) w *= 1.5;                       // loyal players see rarer cats
                if (!string.IsNullOrEmpty(c.ComfortItemId) && Owns(s, c.ComfortItemId)) w *= 3.0;
                if (c.Rarity >= 3 && s.HouseTier < 3) w *= 0.35;                        // legends need the garden cottage
                if (c.Rarity >= 2 && s.HouseTier < 2) w *= 0.6;
                weights.Add(w); total += w;
            }
            double roll = rng.NextDouble() * total;
            for (int i = 0; i < data.Cats.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0) return data.Cats[i];
            }
            return data.Cats[0];
        }

        /// <summary>
        /// Food-stock decay over elapsed hours: 1 unit feeds 1 cat for
        /// FoodHoursPerCatPerUnit hours. Returns units consumed (0 if no cats).
        /// </summary>
        public static int ConsumeForElapsed(PlayerState s, double hours, EconomyConfig cfg)
        {
            if (s.Cats.Count == 0 || hours <= 0) return 0;
            double consumed = s.Cats.Count * hours / Math.Max(0.1, cfg.FoodHoursPerCatPerUnit);
            int whole = (int)Math.Floor(consumed);
            int take = Math.Min(s.FoodStock, whole);
            s.FoodStock -= take;
            return take;
        }

        /// <summary>How many cats should drift away when food runs low (gentle: max 1 per call from here).</summary>
        public static bool ShouldOneCatLeave(PlayerState s)
        {
            if (s.Cats.Count == 0) return false;
            // Gentle rule (spec §4): cats drift away gradually when food runs out,
            // but one loyal cat always stays — a brand-new player must not lose
            // their first cat before their first cook.
            if (s.Cats.Count <= 1) return false;
            if (s.FoodStock <= 0) return true;
            return s.FoodStock < s.Cats.Count;
        }
    }
}
