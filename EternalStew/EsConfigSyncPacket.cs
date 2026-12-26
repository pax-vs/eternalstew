using ProtoBuf;

namespace EternalStew
{
    [ProtoContract]
    public class EsConfigSyncPacket
    {
        [ProtoMember(1)]
        public float SimmerBurnRateMult { get; set; }

        [ProtoMember(2)]
        public float KeepWarmBurnRateMult { get; set; }

        [ProtoMember(3)]
        public int MaxFuelItems { get; set; }

        [ProtoMember(4)]
        public int MaxIngredientItems { get; set; }

        [ProtoMember(5)]
        public float SimmerDurationMult { get; set; }

        [ProtoMember(6)]
        public float BowlSatietyTarget { get; set; }

        [ProtoMember(7)]
        public float BowlFreshHours { get; set; }

        [ProtoMember(8)]
        public float BowlRotHours { get; set; }

        [ProtoMember(9)]
        public bool ShowStewAgeInPotInfo { get; set; }

        [ProtoMember(10)]
        public bool AllowPoisonousMushrooms { get; set; }

        [ProtoMember(11)]
        public bool EnableAgeBonuses { get; set; }

        [ProtoMember(12)]
        public float WarmthBonusScale { get; set; }

        [ProtoMember(13)]
        public float HungerRateBonusScale { get; set; }

        [ProtoMember(14)]
        public bool EnableCookedMealMultiplier { get; set; }

        [ProtoMember(15)]
        public int SchemaVersion { get; set; }

        [ProtoMember(16)]
        public float BowlSatietyOutputScale { get; set; }

        [ProtoMember(17)]
        public bool EnableBowlNutrition { get; set; }

        public static EsConfigSyncPacket FromConfig(EsConfig cfg)
        {
            cfg ??= new EsConfig();
            return new EsConfigSyncPacket
            {
                SimmerBurnRateMult = cfg.SimmerBurnRateMult,
                KeepWarmBurnRateMult = cfg.KeepWarmBurnRateMult,
                MaxFuelItems = cfg.MaxFuelItems,
                MaxIngredientItems = cfg.MaxIngredientItems,
                SimmerDurationMult = cfg.SimmerDurationMult,
                BowlSatietyTarget = cfg.BowlSatietyTarget,
                BowlFreshHours = cfg.BowlFreshHours,
                BowlRotHours = cfg.BowlRotHours,
                ShowStewAgeInPotInfo = cfg.ShowStewAgeInPotInfo,
                AllowPoisonousMushrooms = cfg.AllowPoisonousMushrooms,
                EnableAgeBonuses = cfg.EnableAgeBonuses,
                WarmthBonusScale = cfg.WarmthBonusScale,
                HungerRateBonusScale = cfg.HungerRateBonusScale,
                EnableCookedMealMultiplier = cfg.EnableCookedMealMultiplier,
                BowlSatietyOutputScale = cfg.BowlSatietyOutputScale,
                EnableBowlNutrition = cfg.EnableBowlNutrition,
                SchemaVersion = 3
            };
        }

        public EsConfig ToConfig()
        {
            return new EsConfig
            {
                SimmerBurnRateMult = SimmerBurnRateMult,
                KeepWarmBurnRateMult = KeepWarmBurnRateMult,
                MaxFuelItems = MaxFuelItems,
                MaxIngredientItems = MaxIngredientItems,
                SimmerDurationMult = SimmerDurationMult,
                BowlSatietyTarget = BowlSatietyTarget,
                BowlFreshHours = BowlFreshHours,
                BowlRotHours = BowlRotHours,
                ShowStewAgeInPotInfo = SchemaVersion >= 1 ? ShowStewAgeInPotInfo : true,
                AllowPoisonousMushrooms = AllowPoisonousMushrooms,
                EnableAgeBonuses = SchemaVersion >= 1 ? EnableAgeBonuses : true,
                WarmthBonusScale = SchemaVersion >= 1 ? WarmthBonusScale : 1f,
                HungerRateBonusScale = SchemaVersion >= 1 ? HungerRateBonusScale : 1f,
                EnableCookedMealMultiplier = SchemaVersion >= 1 ? EnableCookedMealMultiplier : true,
                BowlSatietyOutputScale = SchemaVersion >= 2 ? BowlSatietyOutputScale : 1f,
                EnableBowlNutrition = SchemaVersion >= 3 ? EnableBowlNutrition : true
            };
        }
    }
}
