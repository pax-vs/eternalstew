using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    public class BehaviorEternalStewBowlInfo : CollectibleBehavior
    {
        private const string WarmBonusAttrKey = "esWarmBonusC";
        private const string HungerRateBonusAttrKey = "esHungerRateBonus";
        private const string HungerRateDurationAttrKey = "esHungerRateDurationSec";

        public BehaviorEternalStewBowlInfo(CollectibleObject collObj) : base(collObj)
        {
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            ItemStack bowl = inSlot?.Itemstack;
            if (bowl?.Attributes == null || dsc == null) return;

            if (EsConfig.Current?.EnableAgeBonuses == false) return;

            float warmBonus = bowl.Attributes.GetFloat(WarmBonusAttrKey, 0f);
            float hungerBonus = bowl.Attributes.GetFloat(HungerRateBonusAttrKey, 0f);
            int durationSec = bowl.Attributes.GetInt(HungerRateDurationAttrKey, 0);

            List<string> parts = new List<string>();
            if (warmBonus > 0f)
            {
                parts.Add(EsLang.FormatWarmth(warmBonus));
            }
            if (Math.Abs(hungerBonus) > 0.0001f && durationSec > 0)
            {
                parts.Add(EsLang.FormatHungerRate(hungerBonus, durationSec));
            }

            if (parts.Count > 0)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:effect-age-bonuses",
                    string.Join("; ", parts)));
            }
        }
    }
}
