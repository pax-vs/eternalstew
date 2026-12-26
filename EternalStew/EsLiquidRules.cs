using System;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace EternalStew
{
    internal sealed class EsResolvedLiquid
    {
        public ItemStack ContentStack { get; set; }
        public WaterTightContainableProps ContainableProps { get; set; }
        public EsNutrientPoolSet NutritionPerLitre { get; set; }
        public bool IsWater { get; set; }
    }

    internal static class EsLiquidRules
    {
        private static readonly AssetLocation[] AcceptedWaterCodes =
        {
            new AssetLocation("game", "freshwater")
        };

        public static bool IsDisallowedLiquidIngredient(ItemStack stack)
        {
            if (stack?.Collectible == null) return false;
            if (TryGetProvidedContent(stack, out _)) return true;
            if (BlockLiquidContainerBase.GetContainableProps(stack) != null) return true;
            if (TryGetLiquidCode(stack, out _)) return true;
            return IsKnownLiquidCode(stack.Collectible.Code);
        }

        public static bool CanDrainProvidedLiquid(ItemStack stack)
        {
            if (stack?.Collectible == null) return false;

            WaterTightContainableProps directProps = BlockLiquidContainerBase.GetContainableProps(stack);
            if (directProps != null && !(stack.Collectible is ILiquidInterface))
            {
                return true;
            }

            return stack.Collectible is BlockLiquidContainerBase
                || stack.Collectible is ILiquidSource;
        }

        public static bool TryResolveProvidedLiquid(
            IWorldAccessor world,
            ItemStack providerStack,
            out EsResolvedLiquid resolved)
        {
            resolved = null;
            if (!CanDrainProvidedLiquid(providerStack)
                || !TryGetProvidedContent(providerStack, out ItemStack content))
            {
                return false;
            }

            return TryResolveContent(world, content, out resolved);
        }

        public static bool TryResolveContent(
            IWorldAccessor world,
            ItemStack content,
            out EsResolvedLiquid resolved)
        {
            resolved = null;
            if (content?.Collectible == null) return false;

            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(content);
            if (props == null || !props.Containable || props.ItemsPerLitre <= 0f)
            {
                return false;
            }

            bool isWater = IsAcceptedWater(content);
            EsLiquidRuleMatch rule = EsLiquidRuleResolver.Current.Resolve(content);
            if (rule?.Accepted == false) return false;
            EsNutrientPoolSet perLitre = ResolveEffectiveMealNutritionPerLitre(world, content, props);
            float satiety = perLitre?.TotalSatiety ?? 0f;
            if (!isWater
                && rule?.Accepted != true
                && (!float.IsFinite(satiety) || satiety <= EsStewData.LiquidEpsilon))
            {
                return false;
            }

            resolved = new EsResolvedLiquid
            {
                ContentStack = EsBrothMixture.CloneSourceStack(content),
                ContainableProps = props,
                NutritionPerLitre = perLitre,
                IsWater = isWater
            };
            return true;
        }

        public static bool TryGetProvidedContent(ItemStack stack, out ItemStack content)
        {
            content = null;
            if (stack?.Collectible == null) return false;

            if (stack.Collectible is BlockLiquidContainerBase containerBlock)
            {
                content = containerBlock.GetContent(stack);
            }
            else if (stack.Collectible is ILiquidInterface liquidInterface)
            {
                content = liquidInterface.GetContent(stack);
            }
            else if (BlockLiquidContainerBase.GetContainableProps(stack) != null)
            {
                content = stack;
            }

            return content?.Collectible != null && content.StackSize > 0;
        }

        public static bool IsAcceptedWater(ItemStack stack)
        {
            if (stack == null) return false;
            if (IsAcceptedWater(stack.Collectible?.Code)) return true;

            if (TryGetLiquidCode(stack, out AssetLocation liquidCode) && IsAcceptedWater(liquidCode))
            {
                return true;
            }

            return TryGetProvidedContent(stack, out ItemStack content)
                && !ReferenceEquals(content, stack)
                && IsAcceptedWater(content);
        }

        public static bool IsAcceptedWater(AssetLocation containableCode)
        {
            if (containableCode == null) return false;

            foreach (AssetLocation code in AcceptedWaterCodes)
            {
                if (containableCode.Equals(code))
                {
                    return true;
                }
            }

            string path = containableCode.Path ?? string.Empty;
            return Contains(path, "freshwater")
                || Contains(path, "saltwater")
                || Contains(path, "mineralwater")
                || Contains(path, "waterportion");
        }

        private static EsNutrientPoolSet ResolveEffectiveMealNutritionPerLitre(
            IWorldAccessor world,
            ItemStack content,
            WaterTightContainableProps props)
        {
            if (world == null || content == null || props?.ItemsPerLitre <= 0f) return null;

            try
            {
                ItemStack probe = content.Clone();
                bool hasPerLitreNutrition = props.NutritionPropsPerLitreWhenInMeal != null
                    || props.NutritionPropsPerLitre != null;
                bool hasMealOverride = content.Collectible.Attributes?["nutritionPropsWhenInMeal"]?.Exists == true;
                probe.StackSize = hasPerLitreNutrition || hasMealOverride
                    ? Math.Max(1, (int)Math.Round(props.ItemsPerLitre, MidpointRounding.AwayFromZero))
                    : 1;
                float probeLitres = probe.StackSize / props.ItemsPerLitre;
                if (probeLitres <= 0f || !float.IsFinite(probeLitres)) return null;

                FoodNutritionProperties[] nutrition = EsMealMultiplier.GetIngredientNutrition(
                    world, probe, null);
                if (nutrition.Length == 0) return null;

                EsNutrientPoolSet perLitre = new EsNutrientPoolSet();
                for (int i = 0; i < nutrition.Length; i++)
                {
                    FoodNutritionProperties effective = nutrition[i];
                    perLitre.AddNutritionMass(new FoodNutritionProperties
                    {
                        FoodCategory = EsNutrientPoolSet.NormalizeCategory(effective.FoodCategory),
                        Satiety = Math.Max(0f, FiniteOrZero(effective.Satiety / probeLitres)),
                        Health = FiniteOrZero(effective.Health / probeLitres),
                        Intoxication = FiniteOrZero(effective.Intoxication / probeLitres),
                        Psychedelic = FiniteOrZero(effective.Psychedelic / probeLitres)
                    }, 1f);
                }
                return perLitre;
            }
            catch
            {
                return null;
            }
        }

        internal static bool TryGetLiquidCode(ItemStack stack, out AssetLocation liquidCode)
        {
            liquidCode = null;
            if (stack?.Collectible == null) return false;

            string rawCode = stack.Attributes?.GetString("liquidCode", null)
                ?? stack.Collectible.Attributes?["liquidCode"]?.AsString(null);
            if (string.IsNullOrWhiteSpace(rawCode)) return false;

            liquidCode = AssetLocation.Create(rawCode, stack.Collectible.Code?.Domain ?? "game");
            return liquidCode != null;
        }

        private static bool IsKnownLiquidCode(AssetLocation code)
        {
            if (code == null) return false;

            string path = code.Path ?? string.Empty;
            return Contains(path, "waterportion")
                || Contains(path, "honeyportion")
                || Contains(path, "milkportion")
                || Contains(path, "brothportion")
                || Contains(path, "syrup")
                || Contains(path, "wineportion")
                || Contains(path, "juiceportion")
                || Contains(path, "oilportion")
                || Contains(path, "foodoil")
                || Contains(path, "nettleteaportion")
                || Contains(path, "liquid");
        }

        private static float FiniteOrZero(float value)
        {
            return float.IsFinite(value) ? value : 0f;
        }

        private static bool Contains(string value, string needle)
        {
            return value?.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
