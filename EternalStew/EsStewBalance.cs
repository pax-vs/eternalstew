using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace EternalStew
{
    /// <summary>
    /// Shared stew constants and ingredient validation used by the active stove/pot pipeline.
    /// </summary>
    public static class EsStewBalance
    {
        public const float LegacyIngredientUnitsPerServing = 2f;
        public const float BrothLitresPerSolidContentUnit = 0.078125f;
        public const float CoolingLossSolidContentUnits = 2f;
        public const float SolidNutritionInfusionFraction = 0.10f;
        public const float BrothOnlyMaxLitresPerBowl = 1f;
        public const float BrothFloorLitres = 0.5f;
        public const float StarterBrothLitres = 1f;
        public const float StarterMaturityTransferFraction = 0.5f;
        public const float StarterMaxUsefulAgeMonths = 18.5f;
        public const float MaxReintegrationSpoilageLevel = 0.25f;
        public const string IngredientBroadCategoryKey = "es_ingBroadCategory";
        public const string IngredientVisualTokenKey = "es_ingVisualToken";

        public static float ComputeStarterMaturityFloorHours(
            float destinationAgeHours,
            float donorAgeHours,
            float maximumUsefulAgeHours)
        {
            destinationAgeHours = float.IsFinite(destinationAgeHours)
                ? Math.Max(0f, destinationAgeHours)
                : 0f;
            donorAgeHours = float.IsFinite(donorAgeHours)
                ? Math.Max(0f, donorAgeHours)
                : 0f;
            maximumUsefulAgeHours = float.IsFinite(maximumUsefulAgeHours)
                ? Math.Max(0f, maximumUsefulAgeHours)
                : 0f;

            float starterFloor = Math.Min(donorAgeHours, maximumUsefulAgeHours)
                * StarterMaturityTransferFraction;
            return Math.Max(destinationAgeHours, starterFloor);
        }

        public static bool TryResolveMealNutrition(ItemStack stack, IWorldAccessor world, EntityAgent eater, out FoodNutritionProperties props, out string reasonCode)
        {
            return TryResolveStewIngredient(stack, world, eater, out props, out _, out reasonCode);
        }

        public static bool TryResolveStewIngredient(ItemStack stack, IWorldAccessor world, EntityAgent eater, out FoodNutritionProperties props, out EsResolvedIngredient resolved, out string reasonCode)
        {
            props = null;
            resolved = EsResolvedIngredient.Rejected("null-stack");
            reasonCode = resolved.ReasonCode;

            if (stack == null || stack.StackSize <= 0 || stack.Collectible == null)
            {
                return false;
            }

            resolved = EsIngredientResolver.Current.Resolve(stack);
            if (resolved == null || !resolved.Accepted)
            {
                reasonCode = resolved?.ReasonCode ?? "not-accepted";
                return false;
            }

            ItemStack probe = stack.Clone();
            probe.StackSize = 1;
            if (world == null)
            {
                reasonCode = "no-world";
                return false;
            }

            props = BlockMeal.GetIngredientStackNutritionProperties(world, probe, eater);
            if (props == null)
            {
                reasonCode = "no-nutrition";
                return false;
            }

            if (props.Health < 0f)
            {
                reasonCode = "harmful";
                return false;
            }

            if (props.Satiety <= 0f && props.Health <= 0f)
            {
                reasonCode = "no-nutrition";
                return false;
            }

            reasonCode = "ok";
            return true;
        }

        public static void ApplyResolvedMetadata(ItemStack stack, EsResolvedIngredient resolved)
        {
            if (stack == null)
            {
                return;
            }

            ITreeAttribute attrs = EnsureAttributes(stack);
            SetOptionalString(attrs, IngredientBroadCategoryKey, resolved?.Accepted == true ? resolved.BroadCategory : null);
            SetOptionalString(attrs, IngredientVisualTokenKey, resolved?.Accepted == true ? resolved.VisualToken : null);
        }

        public static void CopyResolvedMetadata(ItemStack source, ItemStack target)
        {
            if (source?.Attributes == null || target == null)
            {
                return;
            }

            string broadCategory = source.Attributes.GetString(IngredientBroadCategoryKey, null);
            string visualToken = source.Attributes.GetString(IngredientVisualTokenKey, null);
            if (string.IsNullOrWhiteSpace(broadCategory) && string.IsNullOrWhiteSpace(visualToken))
            {
                return;
            }

            ITreeAttribute attrs = EnsureAttributes(target);
            if (string.IsNullOrWhiteSpace(attrs.GetString(IngredientBroadCategoryKey, null)))
            {
                SetOptionalString(attrs, IngredientBroadCategoryKey, broadCategory);
            }

            if (string.IsNullOrWhiteSpace(attrs.GetString(IngredientVisualTokenKey, null)))
            {
                SetOptionalString(attrs, IngredientVisualTokenKey, visualToken);
            }
        }

        private static ITreeAttribute EnsureAttributes(ItemStack stack)
        {
            if (stack.Attributes != null)
            {
                return stack.Attributes;
            }

            TreeAttribute attrs = new TreeAttribute();
            stack.Attributes = attrs;
            return attrs;
        }

        private static void SetOptionalString(ITreeAttribute attrs, string key, string value)
        {
            if (attrs == null || string.IsNullOrWhiteSpace(key))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                attrs.RemoveAttribute(key);
                return;
            }

            attrs.SetString(key, value);
        }
    }
}
