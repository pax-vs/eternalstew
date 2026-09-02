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
                BowlRotHours = cfg.BowlRotHours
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
                BowlRotHours = BowlRotHours
            };
        }
    }
}
