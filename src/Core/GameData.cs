using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PurrKitchen.Core
{
    // ---- Data-driven definitions (data/*.json, parsed leniently) ----------

    public sealed class CatTypeDef
    {
        public string Id, Name, Mesh = "cat", Personality = "Curious", Description = "";
        public int Rarity;              // 0 common .. 3 legendary
        public double Weight = 10;      // spawn weight (before rarity/comfort modifiers)
        public string Tint = "#FFFFFF";
        public double Scale = 1.0;
        public string ComfortItemId = ""; // owning this item boosts this cat
    }

    public sealed class ItemDef
    {
        public string Id, Name, Kind, Description = ""; // Kind: furniture|decor|bed|toy|wallpaper|floor|outfit|kitchen|house|perk
        public string Mesh = "";        // asset-library key; "" = none (wallpaper/floor/...)
        public int PriceKibbles;
        public int PriceSparkles;
        public int GridW = 1, GridD = 1;
        public double TargetHeight;     // 0 = keep native size
        public string Tint = "#FFFFFF";
        public string SolidColor = ""; // when set, mesh is recolored flat to this hex
        public string UnlockNote = "";
    }

    public sealed class AchievementDef
    {
        public string Id, Name, Description, Metric;
        public int Threshold;
        public int Sparkles;
    }

    public sealed class QuestTemplateDef
    {
        public string Id, Name, Metric;
        public int MinTarget = 1, MaxTarget = 1;
        public int KibbleReward = 30;
        public int SparkleReward;
    }

    public sealed class GameData
    {
        public EconomyConfig Economy = new EconomyConfig();
        public List<CatTypeDef> Cats = new List<CatTypeDef>();
        public List<ItemDef> Items = new List<ItemDef>();
        public List<AchievementDef> Achievements = new List<AchievementDef>();
        public List<QuestTemplateDef> QuestTemplates = new List<QuestTemplateDef>();

        public CatTypeDef Cat(string id) => Cats.Find(c => c.Id == id);
        public ItemDef Item(string id) => Items.Find(i => i.Id == id);

        /// <summary>Parse one JSON document; unknown/missing fields keep defaults. Never throws.</summary>
        public static GameData FromJson(string json)
        {
            var data = new GameData();
            if (string.IsNullOrWhiteSpace(json)) return data.WithDefaults();
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("economy", out var eco))
                {
                    var c = data.Economy;
                    c.KibblesPerMinute = GetInt(eco, "kibblesPerMinute", c.KibblesPerMinute);
                    c.LongBonus60 = GetDouble(eco, "longBonus60", c.LongBonus60);
                    c.LongBonus90 = GetDouble(eco, "longBonus90", c.LongBonus90);
                    c.KitchenTierBonus = GetDouble(eco, "kitchenTierBonus", c.KitchenTierBonus);
                    c.StreakPerDay = GetDouble(eco, "streakPerDay", c.StreakPerDay);
                    c.StreakCapDays = GetDouble(eco, "streakCapDays", c.StreakCapDays);
                    c.GoldenWhiskPerk = GetDouble(eco, "goldenWhiskPerk", c.GoldenWhiskPerk);
                    c.FoodPer10Minutes = GetInt(eco, "foodPer10Minutes", c.FoodPer10Minutes);
                    c.SparklesPerHourSession = GetInt(eco, "sparklesPerHourSession", c.SparklesPerHourSession);
                    c.SparklesPerStreakMilestone = GetInt(eco, "sparklesPerStreakMilestone", c.SparklesPerStreakMilestone);
                    c.WeeklyGoalMinutes = GetInt(eco, "weeklyGoalMinutes", c.WeeklyGoalMinutes);
                    c.WeeklySparkles = GetInt(eco, "weeklySparkles", c.WeeklySparkles);
                    c.StarterKibbles = GetInt(eco, "starterKibbles", c.StarterKibbles);
                    c.FoodHoursPerCatPerUnit = GetDouble(eco, "foodHoursPerCatPerUnit", c.FoodHoursPerCatPerUnit);
                }
                if (root.TryGetProperty("cats", out var cats))
                    foreach (var e in cats.EnumerateArray())
                        data.Cats.Add(new CatTypeDef {
                            Id = GetStr(e, "id"), Name = GetStr(e, "name"), Mesh = GetStr(e, "mesh", "cat"),
                            Personality = GetStr(e, "personality", "Curious"), Description = GetStr(e, "description"),
                            Rarity = GetInt(e, "rarity"), Weight = GetDouble(e, "weight", 10),
                            Tint = GetStr(e, "tint", "#FFFFFF"), Scale = GetDouble(e, "scale", 1),
                            ComfortItemId = GetStr(e, "comfortItemId") });
                if (root.TryGetProperty("items", out var items))
                    foreach (var e in items.EnumerateArray())
                        data.Items.Add(new ItemDef {
                            Id = GetStr(e, "id"), Name = GetStr(e, "name"), Kind = GetStr(e, "kind", "furniture"),
                            Description = GetStr(e, "description"), Mesh = GetStr(e, "mesh"),
                            PriceKibbles = GetInt(e, "priceKibbles"), PriceSparkles = GetInt(e, "priceSparkles"),
                            GridW = Math.Max(1, GetInt(e, "gridW", 1)), GridD = Math.Max(1, GetInt(e, "gridD", 1)),
                            TargetHeight = GetDouble(e, "targetHeight"), Tint = GetStr(e, "tint", "#FFFFFF"),
                            SolidColor = GetStr(e, "solidColor"),
                            UnlockNote = GetStr(e, "unlockNote") });
                if (root.TryGetProperty("achievements", out var ach))
                    foreach (var e in ach.EnumerateArray())
                        data.Achievements.Add(new AchievementDef {
                            Id = GetStr(e, "id"), Name = GetStr(e, "name"), Description = GetStr(e, "description"),
                            Metric = GetStr(e, "metric"), Threshold = GetInt(e, "threshold"), Sparkles = GetInt(e, "sparkles") });
                if (root.TryGetProperty("questTemplates", out var q))
                    foreach (var e in q.EnumerateArray())
                        data.QuestTemplates.Add(new QuestTemplateDef {
                            Id = GetStr(e, "id"), Name = GetStr(e, "name"), Metric = GetStr(e, "metric"),
                            MinTarget = GetInt(e, "minTarget", 1), MaxTarget = GetInt(e, "maxTarget", 1),
                            KibbleReward = GetInt(e, "kibbleReward", 30), SparkleReward = GetInt(e, "sparkleReward") });
            }
            catch (Exception) { /* fall back to built-in defaults below */ }
            return data.WithDefaults();
        }

        /// <summary>Fill any empty section with built-in balance so the game always runs.</summary>
        public GameData WithDefaults()
        {
            if (Cats.Count == 0) Cats = DefaultCats();
            if (Items.Count == 0) Items = DefaultItems();
            if (Achievements.Count == 0) Achievements = DefaultAchievements();
            if (QuestTemplates.Count == 0) QuestTemplates = DefaultQuests();
            return this;
        }

        private static int GetInt(JsonElement e, string n, int def = 0) =>
            e.TryGetProperty(n, out var v) && v.TryGetInt32(out var i) ? i : def;
        private static double GetDouble(JsonElement e, string n, double def = 0) =>
            e.TryGetProperty(n, out var v) && v.TryGetDouble(out var d) ? d : def;
        private static string GetStr(JsonElement e, string n, string def = "") =>
            e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? def : def;

        // ---- Built-in fallbacks (kept in sync with data/*.json) -------------
        public static List<CatTypeDef> DefaultCats() => new List<CatTypeDef>
        {
            new CatTypeDef{Id="miso",Name="Miso",Rarity=0,Weight=20,Tint="#B9B3C7",Personality="Sleepy",Description="Naps in sunbeams, wakes for fish."},
            new CatTypeDef{Id="pudding",Name="Pudding",Rarity=0,Weight=20,Tint="#F3E2C7",Personality="Foodie",Description="First to the bowl, last to leave."},
            new CatTypeDef{Id="biscuit",Name="Biscuit",Rarity=0,Weight=18,Tint="#E8A06A",Personality="Curious",Description="Inspects every new chair personally."},
            new CatTypeDef{Id="olive",Name="Olive",Rarity=1,Weight=10,Tint="#9DB38A",Personality="Sleepy",Description="A calm little sage in fur.",ComfortItemId="cat_bed_deluxe"},
            new CatTypeDef{Id="sorbet",Name="Sorbet",Rarity=1,Weight=9,Tint="#F2B8D8",Personality="Zoomies",Description="Midnight laps, then instant naps.",ComfortItemId="toy_mouse"},
            new CatTypeDef{Id="mochi",Name="Mochi",Rarity=1,Weight=9,Tint="#FFF8EC",Mesh="cat",Personality="Foodie",Description="Soft, round, and permanently hopeful.",ComfortItemId="rug_round"},
            new CatTypeDef{Id="pepper",Name="Pepper",Rarity=2,Weight=4,Tint="#5B5468",Personality="Curious",Description="Appears exactly when the timer starts.",ComfortItemId="bookcase"},
            new CatTypeDef{Id="wasabi",Name="Wasabi",Rarity=2,Weight=3,Tint="#A8D8A8",Mesh="tiger",Personality="Zoomies",Description="Not a tiger. Very small. Very brave.",ComfortItemId="plant"},
            new CatTypeDef{Id="maple",Name="Maple",Rarity=2,Weight=3,Tint="#D98E4A",Personality="Royal",Description="Requires the good sofa. Always.",ComfortItemId="sofa_deluxe"},
            new CatTypeDef{Id="nebula",Name="Nebula",Rarity=3,Weight=1,Tint="#7B5EA7",Personality="Royal",Description="A cat made of dusk and secrets.",ComfortItemId="lamp_floor"},
            new CatTypeDef{Id="solstice",Name="Solstice",Rarity=3,Weight=1,Tint="#FFB88C",Mesh="lion",Scale=1.25,Personality="Royal",Description="A tiny sun who accepts treats as tribute.",ComfortItemId="house_garden"},
            new CatTypeDef{Id="liya",Name="Liya",Rarity=3,Weight=0.35,Tint="#FFFFFF",Scale=1.06,Personality="Royal",Description="White as fresh milk, with a black ring at her neck and a cap over her head between her ears. A legend among cats — she chooses her cooks carefully.",ComfortItemId="cat_bed_deluxe"},
            new CatTypeDef{Id="comet",Name="Comet",Rarity=3,Weight=1,Tint="#B8F0C0",Scale=0.8,Personality="Zoomies",Description="You hear the zoomies before you see Comet.",ComfortItemId="toy_mouse"},
        };

        public static List<ItemDef> DefaultItems() => new List<ItemDef>
        {
            new ItemDef{Id="sofa",Name="Cozy Sofa",Kind="furniture",Mesh="sofa",PriceKibbles=120,GridW=2,GridD=1,TargetHeight=0.85,SolidColor="#6FA08F"},
            new ItemDef{Id="sofa_deluxe",Name="Royal Velvet Sofa",Kind="furniture",Mesh="sofa_long",PriceKibbles=650,PriceSparkles=5,GridW=3,GridD=1,TargetHeight=0.9,Tint="#C9B8E8"},
            new ItemDef{Id="armchair",Name="Armchair",Kind="furniture",Mesh="lounge_chair",PriceKibbles=90,GridW=1,GridD=1,TargetHeight=0.85,Tint="#FFB88C"},
            new ItemDef{Id="table",Name="Wooden Table",Kind="furniture",Mesh="table",PriceKibbles=80,GridW=2,GridD=1,TargetHeight=0.75},
            new ItemDef{Id="chair",Name="Chair",Kind="furniture",Mesh="chair",PriceKibbles=40,GridW=1,GridD=1,TargetHeight=0.8},
            new ItemDef{Id="rug_round",Name="Round Rug",Kind="decor",Mesh="rug_round",PriceKibbles=60,GridW=2,GridD=2,TargetHeight=0.04,SolidColor="#EFE0C8"},
            new ItemDef{Id="rug_square",Name="Square Rug",Kind="decor",Mesh="rug_square",PriceKibbles=60,GridW=2,GridD=2,TargetHeight=0.04,SolidColor="#A8CDB5"},
            new ItemDef{Id="plant",Name="Potted Plant",Kind="decor",Mesh="plant",PriceKibbles=50,GridW=1,GridD=1,TargetHeight=0.7},
            new ItemDef{Id="lamp_floor",Name="Floor Lamp",Kind="decor",Mesh="lamp_floor",PriceKibbles=110,GridW=1,GridD=1,TargetHeight=1.4,Tint="#FFB88C"},
            new ItemDef{Id="bookcase",Name="Bookcase",Kind="furniture",Mesh="bookcase",PriceKibbles=150,GridW=2,GridD=1,TargetHeight=1.6},
            new ItemDef{Id="desk",Name="Study Desk",Kind="furniture",Mesh="desk",PriceKibbles=140,GridW=2,GridD=1,TargetHeight=0.78},
            new ItemDef{Id="cat_bed",Name="Cat Bed",Kind="bed",Mesh="cat_bed",PriceKibbles=70,GridW=1,GridD=1,TargetHeight=0.28,Tint="#FFF8EC"},
            new ItemDef{Id="cat_bed_deluxe",Name="Deluxe Cat Bed",Kind="bed",Mesh="cat_bed",PriceKibbles=300,PriceSparkles=3,GridW=1,GridD=1,TargetHeight=0.34,Tint="#C9B8E8"},
            new ItemDef{Id="toy_mouse",Name="Toy Mouse",Kind="toy",Mesh="",PriceKibbles=45,GridW=1,GridD=1,TargetHeight=0.18,Tint="#F2B8D8"},
            new ItemDef{Id="shelf_plant",Name="Tall Plant",Kind="decor",Mesh="plant_tall",PriceKibbles=95,GridW=1,GridD=1,TargetHeight=1.1},
            new ItemDef{Id="tv",Name="Reading Corner TV",Kind="furniture",Mesh="table_glass",PriceKibbles=260,GridW=2,GridD=1,TargetHeight=0.6,Tint="#1E1530"},
            new ItemDef{Id="wallpaper_mint",Name="Mint Wallpaper",Kind="wallpaper",PriceKibbles=180,Tint="#B8F0C0"},
            new ItemDef{Id="wallpaper_peach",Name="Peach Wallpaper",Kind="wallpaper",PriceKibbles=180,Tint="#FFB88C"},
            new ItemDef{Id="wallpaper_lavender",Name="Lavender Wallpaper",Kind="wallpaper",PriceKibbles=0,Tint="#C9B8E8"},
            new ItemDef{Id="floor_mint",Name="Mint Floor",Kind="floor",PriceKibbles=220,Tint="#9ADBB5"},
            new ItemDef{Id="floor_plum",Name="Plum Floor",Kind="floor",PriceKibbles=260,PriceSparkles=2,Tint="#7B5EA7"},
            new ItemDef{Id="floor_wood",Name="Wood Floor",Kind="floor",PriceKibbles=0,Tint="#C9A876"},
            new ItemDef{Id="outfit_peach",Name="Peach Hoodie",Kind="outfit",PriceKibbles=120,Tint="#FFB88C"},
            new ItemDef{Id="outfit_mint",Name="Mint Sweater",Kind="outfit",PriceKibbles=160,Tint="#7FD6A4"},
            new ItemDef{Id="outfit_royal",Name="Royal Purple Coat",Kind="outfit",PriceKibbles=400,PriceSparkles=4,Tint="#7B5EA7"},
            new ItemDef{Id="kitchen_t2",Name="Kitchen Tier 2: Pro Range",Kind="kitchen",PriceKibbles=800,UnlockNote="New appliances, recipes & +25% Kibbles"},
            new ItemDef{Id="kitchen_t3",Name="Kitchen Tier 3: Starlight Kitchen",Kind="kitchen",PriceKibbles=2000,PriceSparkles=15,UnlockNote="Lavish recipes & +50% Kibbles"},
            new ItemDef{Id="house_t2",Name="House Tier 2: Sunny Room",Kind="house",PriceKibbles=900,UnlockNote="Bigger floor, more cats"},
            new ItemDef{Id="house_t3",Name="House Tier 3: Garden Cottage",Kind="house",PriceKibbles=2500,PriceSparkles=20,UnlockNote="Garden, biggest floor, most cats"},
            new ItemDef{Id="perk_golden_whisk",Name="Golden Whisk Perk",Kind="perk",PriceKibbles=600,PriceSparkles=5,UnlockNote="+15% Kibbles on every session"},
        };

        public static List<AchievementDef> DefaultAchievements() => new List<AchievementDef>
        {
            new AchievementDef{Id="first_session",Name="First Bake",Description="Complete your first focus session",Metric="sessions_completed",Threshold=1,Sparkles=2},
            new AchievementDef{Id="ten_sessions",Name="Steady Paws",Description="Complete 10 sessions",Metric="sessions_completed",Threshold=10,Sparkles=5},
            new AchievementDef{Id="fifty_sessions",Name="Kitchen Regular",Description="Complete 50 sessions",Metric="sessions_completed",Threshold=50,Sparkles=15},
            new AchievementDef{Id="hour_power",Name="Deep Focus",Description="Focus for 60 minutes in total",Metric="total_minutes",Threshold=60,Sparkles=3},
            new AchievementDef{Id="marathon10",Name="Marathon Baker",Description="Focus for 600 minutes in total",Metric="total_minutes",Threshold=600,Sparkles=15},
            new AchievementDef{Id="streak3",Name="Day Three",Description="Reach a 3-day streak",Metric="streak_days",Threshold=3,Sparkles=3},
            new AchievementDef{Id="streak7",Name="A Whole Week",Description="Reach a 7-day streak",Metric="streak_days",Threshold=7,Sparkles=10},
            new AchievementDef{Id="streak30",Name="Unbroken Month",Description="Reach a 30-day streak",Metric="streak_days",Threshold=30,Sparkles=40},
            new AchievementDef{Id="cat_friend",Name="Cat Friend",Description="Meet 3 different cats",Metric="cats_discovered",Threshold=3,Sparkles=3},
            new AchievementDef{Id="cat_everywhere",Name="Cat Café",Description="Meet 8 different cats",Metric="cats_discovered",Threshold=8,Sparkles=12},
            new AchievementDef{Id="feast",Name="Head Chef",Description="Produce 100 food units",Metric="food_produced",Threshold=100,Sparkles=8},
            new AchievementDef{Id="rich",Name="Kibble Tycoon",Description="Earn 5,000 Kibbles in total",Metric="kibbles_earned",Threshold=5000,Sparkles=10},
        };

        public static List<QuestTemplateDef> DefaultQuests() => new List<QuestTemplateDef>
        {
            new QuestTemplateDef{Id="q_minutes",Name="Daily Cooking",Metric="minutes",MinTarget=25,MaxTarget=75,KibbleReward=40},
            new QuestTemplateDef{Id="q_sessions",Name="Double Shift",Metric="sessions",MinTarget=2,MaxTarget=3,KibbleReward=50},
            new QuestTemplateDef{Id="q_food",Name="Full Bowls",Metric="food",MinTarget=5,MaxTarget=15,KibbleReward=40},
            new QuestTemplateDef{Id="q_long",Name="Slow Simmer",Metric="long_session",MinTarget=1,MaxTarget=1,KibbleReward=60,SparkleReward=2},
        };
    }
}
