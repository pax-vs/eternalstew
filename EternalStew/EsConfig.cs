using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EternalStew
{
    /// <summary>
    /// Global configuration loaded directly from the Eternal Stew file in ModConfig.
    /// </summary>
    public class EsConfig
    {
        private const string ConfigFileName = "eternalstew_config.json";
        private const string SimmerBurnRateMultKey = "simmer-burn-mult";
        private const string KeepWarmBurnRateMultKey = "keepwarm-burn-mult";
        private const string MaxFuelItemsKey = "max-fuel-items";
        private const string MaxIngredientItemsKey = "max-ingredient-items";
        private const string SimmerDurationMultKey = "simmer-duration-mult";
        private const string BowlSatietyTargetKey = "bowl-satiety-target";
        private const string BowlFreshHoursKey = "bowl-fresh-hours";
        private const string BowlRotHoursKey = "bowl-rot-hours";
        private const string ShowStewAgeInPotInfoKey = "show-stew-age-in-pot-info";
        private const string AllowPoisonousMushroomsKey = "allow-poisonous-mushrooms";
        private const string ShowBonusHudKey = "show-bonus-hud";
        private const string EnableAgeBonusesKey = "enable-age-bonuses";
        private const string WarmthBonusScaleKey = "warmth-bonus-scale";
        private const string HungerRateBonusScaleKey = "hunger-rate-bonus-scale";
        private const string EnableCookedMealMultiplierKey = "enable-cooked-meal-multiplier";
        private const string BowlSatietyOutputScaleKey = "bowl-satiety-output-scale";
        private const string EnableBowlNutritionKey = "enable-bowl-nutrition";

        private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public float SimmerBurnRateMult { get; set; } = 0.25f;

        public float KeepWarmBurnRateMult { get; set; } = 0.125f;

        public int MaxFuelItems { get; set; } = 32;

        public int MaxIngredientItems { get; set; } = 64;

        public float SimmerDurationMult { get; set; } = 3.0f; // default matches current release

        public float BowlSatietyTarget { get; set; } = 600f;

        public float BowlFreshHours { get; set; } = 21f;

        public float BowlRotHours { get; set; } = 3f;

        public bool ShowStewAgeInPotInfo { get; set; } = true;

        public bool AllowPoisonousMushrooms { get; set; } = false;

        public bool ShowBonusHud { get; set; } = true;

        public bool EnableAgeBonuses { get; set; } = true;

        public float WarmthBonusScale { get; set; } = 1f;

        public float HungerRateBonusScale { get; set; } = 1f;

        public bool EnableCookedMealMultiplier { get; set; } = true;

        public float BowlSatietyOutputScale { get; set; } = 1f;

        public bool EnableBowlNutrition { get; set; } = true;

        public static EsConfig Current { get; private set; } = new EsConfig();

        public static float ActiveBowlSatietyOutputScale => Current?.EnableCookedMealMultiplier == false
            ? Current.BowlSatietyOutputScale
            : 1f;

        public static void Load(ICoreAPI api)
        {
            string file = GetConfigFilePath(api);
            EsConfig cfg;
            bool loadedExistingConfig = false;

            if (string.IsNullOrEmpty(file))
            {
                api?.Logger.Warning("[EternalStew] Could not resolve ModConfig path. Using built-in defaults.");
                cfg = new EsConfig();
            }
            else if (!File.Exists(file))
            {
                cfg = new EsConfig();
                TryWriteDefaultConfig(api, file, cfg);
            }
            else
            {
                cfg = ReadFromConfigFile(api, file);
                loadedExistingConfig = cfg != null;
                cfg ??= new EsConfig();
            }

            Current = Clamp(api, cfg);
            if (loadedExistingConfig)
            {
                TryAddMissingConfigValues(api, file, Current);
            }
        }

        public static void ApplySyncedServerConfig(ICoreAPI api, EsConfigSyncPacket packet)
        {
            if (packet == null)
            {
                return;
            }

            EsConfig synced = packet.ToConfig();
            synced.ShowBonusHud = Current.ShowBonusHud;
            Current = Clamp(api, synced);
            if (EsDebugFlags.LogDebug)
            {
                api?.Logger.Notification("[EternalStew] Applied server config sync.");
            }
        }

        public static EsConfigSyncPacket ToSyncPacket()
        {
            return EsConfigSyncPacket.FromConfig(Current);
        }

        private static EsConfig Clamp(ICoreAPI api, EsConfig cfg)
        {
            cfg.SimmerBurnRateMult = ClampFloat(api, SimmerBurnRateMultKey, cfg.SimmerBurnRateMult, 0.05f, 2.0f);
            cfg.KeepWarmBurnRateMult = ClampFloat(api, KeepWarmBurnRateMultKey, cfg.KeepWarmBurnRateMult, 0.05f, 2.0f);
            cfg.MaxFuelItems = ClampInt(api, MaxFuelItemsKey, cfg.MaxFuelItems, 4, 128);
            cfg.MaxIngredientItems = ClampInt(api, MaxIngredientItemsKey, cfg.MaxIngredientItems, 8, 256);
            cfg.SimmerDurationMult = ClampFloat(api, SimmerDurationMultKey, cfg.SimmerDurationMult, 0.1f, 5.0f);
            cfg.BowlSatietyTarget = ClampFloat(api, BowlSatietyTargetKey, cfg.BowlSatietyTarget, 50f, 5000f);
            cfg.BowlSatietyOutputScale = ClampFloat(api, BowlSatietyOutputScaleKey, cfg.BowlSatietyOutputScale, 0.5f, 2f);
            cfg.BowlFreshHours = ClampFloat(api, BowlFreshHoursKey, cfg.BowlFreshHours, 0.1f, 720f);
            cfg.BowlRotHours = ClampFloat(api, BowlRotHoursKey, cfg.BowlRotHours, 0.1f, 720f);
            cfg.WarmthBonusScale = ClampFloat(api, WarmthBonusScaleKey, cfg.WarmthBonusScale, 0f, 3f);
            cfg.HungerRateBonusScale = ClampFloat(api, HungerRateBonusScaleKey, cfg.HungerRateBonusScale, 0f, 3f);
            return cfg;
        }

        private static string GetConfigFilePath(ICoreAPI api)
        {
            string path = api?.GetOrCreateDataPath("ModConfig");
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            return Path.Combine(path, ConfigFileName);
        }

        private static void TryWriteDefaultConfig(ICoreAPI api, string file, EsConfig cfg)
        {
            try
            {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(file, SerializeConfig(cfg) + Environment.NewLine);
                api?.Logger.Notification("[EternalStew] Created default config at {0}", file);
            }
            catch (Exception ex)
            {
                api?.Logger.Warning("[EternalStew] Failed to create default config at {0}: {1}", file, ex.Message);
            }
        }

        private static string SerializeConfig(EsConfig cfg)
        {
            return JsonSerializer.Serialize(GetConfigValues(cfg), WriteOptions);
        }

        private static Dictionary<string, object> GetConfigValues(EsConfig cfg)
        {
            return new Dictionary<string, object>
            {
                [SimmerBurnRateMultKey] = cfg.SimmerBurnRateMult,
                [KeepWarmBurnRateMultKey] = cfg.KeepWarmBurnRateMult,
                [MaxFuelItemsKey] = cfg.MaxFuelItems,
                [MaxIngredientItemsKey] = cfg.MaxIngredientItems,
                [SimmerDurationMultKey] = cfg.SimmerDurationMult,
                [BowlSatietyTargetKey] = cfg.BowlSatietyTarget,
                [BowlFreshHoursKey] = cfg.BowlFreshHours,
                [BowlRotHoursKey] = cfg.BowlRotHours,
                [ShowStewAgeInPotInfoKey] = cfg.ShowStewAgeInPotInfo,
                [AllowPoisonousMushroomsKey] = cfg.AllowPoisonousMushrooms,
                [ShowBonusHudKey] = cfg.ShowBonusHud,
                [EnableAgeBonusesKey] = cfg.EnableAgeBonuses,
                [WarmthBonusScaleKey] = cfg.WarmthBonusScale,
                [HungerRateBonusScaleKey] = cfg.HungerRateBonusScale,
                [EnableCookedMealMultiplierKey] = cfg.EnableCookedMealMultiplier,
                [BowlSatietyOutputScaleKey] = cfg.BowlSatietyOutputScale,
                [EnableBowlNutritionKey] = cfg.EnableBowlNutrition
            };
        }

        private static EsConfig ReadFromConfigFile(ICoreAPI api, string file)
        {
            try
            {
                string json = File.ReadAllText(file);
                if (string.IsNullOrWhiteSpace(json))
                {
                    api?.Logger.Warning("[EternalStew] Config file {0} is empty. Using built-in defaults.", file);
                    return null;
                }

                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    api?.Logger.Warning("[EternalStew] Config file {0} must contain a JSON object. Using built-in defaults.", file);
                    return null;
                }

                EsConfig cfg = new EsConfig();
                JsonElement root = doc.RootElement;

                float ReadFloat(string key, float def)
                {
                    if (root.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetSingle(out float f))
                    {
                        return f;
                    }
                    if (root.TryGetProperty(key, out prop))
                    {
                        api?.Logger.Warning("[EternalStew] Config value '{0}' must be a number. Using default value {1}.", key, def);
                    }
                    return def;
                }

                int ReadInt(string key, int def)
                {
                    if (root.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int v))
                    {
                        return v;
                    }
                    if (root.TryGetProperty(key, out prop))
                    {
                        api?.Logger.Warning("[EternalStew] Config value '{0}' must be an integer. Using default value {1}.", key, def);
                    }
                    return def;
                }

                bool ReadBool(string key, bool def)
                {
                    if (root.TryGetProperty(key, out var prop)
                        && (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False))
                    {
                        return prop.GetBoolean();
                    }
                    if (root.TryGetProperty(key, out prop))
                    {
                        api?.Logger.Warning("[EternalStew] Config value '{0}' must be true or false. Using default value {1}.", key, def);
                    }
                    return def;
                }

                cfg.SimmerBurnRateMult = ReadFloat(SimmerBurnRateMultKey, cfg.SimmerBurnRateMult);
                cfg.KeepWarmBurnRateMult = ReadFloat(KeepWarmBurnRateMultKey, cfg.KeepWarmBurnRateMult);
                cfg.MaxFuelItems = ReadInt(MaxFuelItemsKey, cfg.MaxFuelItems);
                cfg.MaxIngredientItems = ReadInt(MaxIngredientItemsKey, cfg.MaxIngredientItems);
                cfg.SimmerDurationMult = ReadFloat(SimmerDurationMultKey, cfg.SimmerDurationMult);
                cfg.BowlSatietyTarget = ReadFloat(BowlSatietyTargetKey, cfg.BowlSatietyTarget);
                cfg.BowlFreshHours = ReadFloat(BowlFreshHoursKey, cfg.BowlFreshHours);
                cfg.BowlRotHours = ReadFloat(BowlRotHoursKey, cfg.BowlRotHours);
                cfg.ShowStewAgeInPotInfo = ReadBool(ShowStewAgeInPotInfoKey, cfg.ShowStewAgeInPotInfo);
                cfg.AllowPoisonousMushrooms = ReadBool(AllowPoisonousMushroomsKey, cfg.AllowPoisonousMushrooms);
                cfg.ShowBonusHud = ReadBool(ShowBonusHudKey, cfg.ShowBonusHud);
                cfg.EnableAgeBonuses = ReadBool(EnableAgeBonusesKey, cfg.EnableAgeBonuses);
                cfg.WarmthBonusScale = ReadFloat(WarmthBonusScaleKey, cfg.WarmthBonusScale);
                cfg.HungerRateBonusScale = ReadFloat(HungerRateBonusScaleKey, cfg.HungerRateBonusScale);
                cfg.EnableCookedMealMultiplier = ReadBool(EnableCookedMealMultiplierKey, cfg.EnableCookedMealMultiplier);
                cfg.BowlSatietyOutputScale = ReadFloat(BowlSatietyOutputScaleKey, cfg.BowlSatietyOutputScale);
                cfg.EnableBowlNutrition = ReadBool(EnableBowlNutritionKey, cfg.EnableBowlNutrition);

                return cfg;
            }
            catch (Exception ex)
            {
                api?.Logger.Warning("[EternalStew] Failed to load config file {0}: {1}. Using built-in defaults.", file, ex.Message);
                return null;
            }
        }

        private static void TryAddMissingConfigValues(ICoreAPI api, string file, EsConfig cfg)
        {
            try
            {
                JsonObject root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
                if (root == null)
                {
                    return;
                }

                int added = 0;
                foreach (KeyValuePair<string, object> entry in GetConfigValues(cfg))
                {
                    if (root.ContainsKey(entry.Key))
                    {
                        continue;
                    }

                    root[entry.Key] = JsonSerializer.SerializeToNode(entry.Value, WriteOptions);
                    added++;
                }

                if (added == 0)
                {
                    return;
                }

                File.WriteAllText(file, root.ToJsonString(WriteOptions) + Environment.NewLine);
                api?.Logger.Notification(
                    "[EternalStew] Added {0} new setting(s) to existing config {1}.",
                    added,
                    file
                );
            }
            catch (Exception ex)
            {
                api?.Logger.Warning(
                    "[EternalStew] Could not add new settings to existing config {0}: {1}",
                    file,
                    ex.Message
                );
            }
        }

        private static float ClampFloat(ICoreAPI api, string key, float value, float min, float max)
        {
            if (!float.IsFinite(value))
            {
                api?.Logger.Warning("[EternalStew] Config value '{0}' must be finite. Using {1} for this session.", key, min);
                return min;
            }
            float clamped = GameMath.Clamp(value, min, max);
            if (Math.Abs(clamped - value) > 0.0001f)
            {
                api?.Logger.Warning("[EternalStew] Config value '{0}'={1} is outside the allowed range {2}-{3}. Using {4} for this session.", key, value, min, max, clamped);
            }

            return clamped;
        }

        private static int ClampInt(ICoreAPI api, string key, int value, int min, int max)
        {
            int clamped = GameMath.Clamp(value, min, max);
            if (clamped != value)
            {
                api?.Logger.Warning("[EternalStew] Config value '{0}'={1} is outside the allowed range {2}-{3}. Using {4} for this session.", key, value, min, max, clamped);
            }

            return clamped;
        }
    }
}
