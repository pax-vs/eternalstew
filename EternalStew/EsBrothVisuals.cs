using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace EternalStew
{
    internal static class EsBrothVisuals
    {
        public static readonly AssetLocation DefaultTexture = new AssetLocation("game:block/liquid/weaktannin");

        public static AssetLocation SelectBowlTexture(EsBrothMixture mixture)
        {
            if (mixture?.Components == null) return null;

            foreach (EsBrothComponent component in mixture.Components
                .Where(component => component?.SourceStack != null && component.Litres > EsStewData.LiquidEpsilon)
                .OrderByDescending(component => component.Litres))
            {
                ItemStack source = component.SourceStack;
                if (EsLiquidRules.IsAcceptedWater(source)) continue;

                WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(source);
                if (props?.Texture?.Base != null)
                {
                    return props.Texture.Base.Clone();
                }
            }

            return null;
        }
    }
}
