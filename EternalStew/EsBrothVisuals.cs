using System.Linq;
using Vintagestory.API.Client;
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

                CompositeTexture texture = ResolveSourceTexture(source);
                if (texture?.Base != null)
                {
                    return texture.Base.Clone();
                }
            }

            return null;
        }

        public static CompositeTexture ResolveSourceTexture(ItemStack source)
        {
            if (source?.Collectible == null) return null;
            AssetLocation mapped = EsLiquidRuleResolver.Current.ResolveTexture(source);
            if (mapped != null) return new CompositeTexture(mapped);
            return BlockLiquidContainerBase.GetContainableProps(source)?.Texture?.Clone();
        }
    }
}
