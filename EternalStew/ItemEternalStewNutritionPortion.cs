using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    public sealed class ItemEternalStewNutritionPortion : Item
    {
        public const string ItemCode = "eternalstew:nutritionportion";
        public const string AttributeKey = "esNutritionPortion";
        private const string HydrationKey = "hydration";
        private const string ParticleSourceKey = "esParticleSource";
        private const string BalancedDietMultiplierKey = "balancedDietMultiplier";
        private const string SatietyOutputScaleKey = "satietyOutputScale";
        private const string NoNutritionKey = "noNutrition";
        private const float VanillaMealSatietyMultiplier = 1.3f;
        private const string CulinaryArtilleryModId = "aculinaryartillery";
        private const string CulinaryArtilleryVanillaMealHelperVersion = "2.0.0-dev.22";

        public override FoodNutritionProperties GetNutritionProperties(IWorldAccessor world, ItemStack itemstack, Entity forEntity)
        {
            ITreeAttribute tree = itemstack?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null) return null;

            EnumFoodCategory category = EsNutrientPoolSet.NormalizeCategory(
                (EnumFoodCategory)tree.GetInt("category", (int)EnumFoodCategory.Unknown));

            return new FoodNutritionProperties
            {
                FoodCategory = tree.GetBool(NoNutritionKey, false)
                    ? EnumFoodCategory.NoNutrition
                    : category,
                Satiety = Math.Max(0f, tree.GetFloat("satiety", 0f))
                    * ReadSatietyOutputScale(tree)
                    / GetMealSatietyMultiplier(world)
                    / GetBalancedDietMultiplier(tree),
                Health = tree.GetFloat("health", 0f),
                Intoxication = tree.GetFloat("intoxication", 0f),
                Psychedelic = tree.GetFloat("psychedelic", 0f)
            };
        }

        internal static float GetMealSatietyMultiplier(IWorldAccessor world)
        {
            Mod culinaryArtillery = world?.Api?.ModLoader?.GetMod(CulinaryArtilleryModId);
            if (culinaryArtillery == null)
            {
                return VanillaMealSatietyMultiplier;
            }

            string version = culinaryArtillery.Info?.Version;
            if (string.IsNullOrWhiteSpace(version))
            {
                // Unknown builds should follow the current ACA evaluator contract.
                return VanillaMealSatietyMultiplier;
            }

            // ACA dev.21 and earlier evaluate the item's nutrition directly and
            // omit the vanilla meal bonus. ACA dev.22+ delegates to BlockMeal's
            // ingredient helper, which applies the same 1.3 multiplier as vanilla.
            return GameVersion.IsAtLeastVersion(
                version,
                CulinaryArtilleryVanillaMealHelperVersion)
                    ? VanillaMealSatietyMultiplier
                    : 1f;
        }

        public static ItemStack Create(IWorldAccessor world, EsNutrientPool amount)
        {
            Item item = world?.GetItem(new AssetLocation(ItemCode));
            if (item == null || amount == null || amount.IsEmpty) return null;

            ItemStack stack = new ItemStack(item, 1);
            TreeAttribute tree = new TreeAttribute();
            tree.SetInt("category", (int)EsNutrientPoolSet.NormalizeCategory(amount.Category));
            tree.SetFloat("satiety", Math.Max(0f, amount.Satiety));
            tree.SetFloat("health", amount.Health);
            tree.SetFloat("intoxication", amount.Intoxication);
            tree.SetFloat("psychedelic", amount.Psychedelic);
            stack.Attributes[AttributeKey] = tree;
            return stack;
        }

        public static bool TryReadExact(ItemStack stack, out EsNutrientPool amount)
        {
            amount = null;
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null) return false;

            amount = new EsNutrientPool
            {
                Category = EsNutrientPoolSet.NormalizeCategory(
                    (EnumFoodCategory)tree.GetInt("category", (int)EnumFoodCategory.Unknown)),
                Satiety = Math.Max(0f, tree.GetFloat("satiety", 0f)),
                Health = tree.GetFloat("health", 0f),
                Intoxication = tree.GetFloat("intoxication", 0f),
                Psychedelic = tree.GetFloat("psychedelic", 0f)
            };
            return true;
        }

        public static void SetHydration(ItemStack stack, float hydration)
        {
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null || !float.IsFinite(hydration)) return;

            if (Math.Abs(hydration) <= EsStewData.LiquidEpsilon)
            {
                tree.RemoveAttribute(HydrationKey);
            }
            else
            {
                tree.SetFloat(HydrationKey, hydration);
            }
        }

        public static void SetBalancedDietMultiplier(ItemStack stack, float multiplier)
        {
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null) return;

            if (!float.IsFinite(multiplier) || multiplier <= 0f || Math.Abs(multiplier - 1f) <= 0.0001f)
            {
                tree.RemoveAttribute(BalancedDietMultiplierKey);
                return;
            }

            tree.SetFloat(BalancedDietMultiplierKey, multiplier);
        }

        public static void SetSatietyOutputScale(ItemStack stack, float scale)
        {
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null) return;

            if (!float.IsFinite(scale) || Math.Abs(scale - 1f) <= 0.0001f)
            {
                tree.RemoveAttribute(SatietyOutputScaleKey);
                return;
            }

            tree.SetFloat(SatietyOutputScaleKey, Math.Clamp(scale, 0.5f, 2f));
        }

        public static void SetNoNutrition(ItemStack stack, bool noNutrition)
        {
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null) return;

            if (noNutrition)
            {
                tree.SetBool(NoNutritionKey, true);
            }
            else
            {
                tree.RemoveAttribute(NoNutritionKey);
            }
        }

        public static bool IsNoNutrition(ItemStack stack)
        {
            return stack?.Attributes?.GetTreeAttribute(AttributeKey)
                ?.GetBool(NoNutritionKey, false) == true;
        }

        public static bool TryGetSatietyOutputScale(ItemStack stack, out float scale)
        {
            ITreeAttribute tree = stack?.Attributes?.GetTreeAttribute(AttributeKey);
            scale = ReadSatietyOutputScale(tree);
            return tree != null;
        }

        private static float ReadSatietyOutputScale(ITreeAttribute tree)
        {
            float scale = tree?.GetFloat(SatietyOutputScaleKey, 1f) ?? 1f;
            return float.IsFinite(scale) && scale >= 0.5f && scale <= 2f ? scale : 1f;
        }

        public static float GetHydration(ItemStack stack)
        {
            float hydration = stack?.Attributes
                ?.GetTreeAttribute(AttributeKey)
                ?.GetFloat(HydrationKey, 0f) ?? 0f;
            return float.IsFinite(hydration) ? hydration : 0f;
        }

        private static float GetBalancedDietMultiplier(ITreeAttribute tree)
        {
            float multiplier = tree?.GetFloat(BalancedDietMultiplierKey, 1f) ?? 1f;
            return float.IsFinite(multiplier) && multiplier > 0f ? multiplier : 1f;
        }

        internal static float GetStoredBalancedDietMultiplier(ItemStack stack)
        {
            return GetBalancedDietMultiplier(stack?.Attributes?.GetTreeAttribute(AttributeKey));
        }

        public static void SetParticleSource(ItemStack portion, ItemStack visualSource)
        {
            if (portion == null || visualSource == null || visualSource.Collectible == null) return;
            ItemStack clone = visualSource.Clone();
            clone.StackSize = 1;
            EsStewServingMath.StripSpoilageMetadata(clone);
            portion.Attributes.SetItemstack(ParticleSourceKey, clone);
        }

        public override int GetRandomColor(ICoreClientAPI capi, ItemStack stack)
        {
            ItemStack source = stack?.Attributes?.GetItemstack(ParticleSourceKey);
            source?.ResolveBlockOrItem(capi?.World);
            if (source?.Collectible != null && source.Collectible != this)
            {
                return source.Collectible.GetRandomColor(capi, source);
            }
            return base.GetRandomColor(capi, stack);
        }
    }
}
