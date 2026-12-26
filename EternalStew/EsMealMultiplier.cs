using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace EternalStew
{
    internal static class EsMealMultiplier
    {
        private const float VanillaCookedMealMultiplier = 1.3f;
        private const string BalancedDietModId = "balanceddiet";
        private const string BalancedDietCalculatorTypeName = "BalancedDiet.BalancedDiet";
        private const string BalancedDietCalculatorMethodName = "CalculateSatietyBonus";

        private static MethodInfo balancedDietCalculator;
        private static ILogger logger;
        private static bool balancedDietEnabled;
        private static bool invocationFailureLogged;

        public static bool Neutralize => EsConfig.Current?.EnableCookedMealMultiplier == false;

        public static void Initialize(ICoreAPI api)
        {
            balancedDietEnabled = false;
            balancedDietCalculator = null;
            logger = api?.Logger;
            invocationFailureLogged = false;

            if (api?.ModLoader?.GetMod(BalancedDietModId) is not Mod balancedDietMod)
            {
                return;
            }

            try
            {
                Type calculatorType = FindBalancedDietCalculatorType(balancedDietMod);
                balancedDietCalculator = calculatorType?.GetMethod(
                    BalancedDietCalculatorMethodName,
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(FoodNutritionProperties[]) },
                    null);

                if (balancedDietCalculator == null)
                {
                    api.Logger.Warning(
                        "[EternalStew] Balanced Diet is installed, but its satiety multiplier API was not found.");
                    return;
                }

                balancedDietEnabled = true;
                api.Logger.Notification("[EternalStew] Balanced Diet meal-target compatibility enabled.");
            }
            catch (Exception ex)
            {
                balancedDietCalculator = null;
                api.Logger.Warning(
                    "[EternalStew] Could not initialize Balanced Diet compatibility: {0}",
                    Unwrap(ex).Message);
            }
        }

        private static bool RemoveIngredientCookedFactor(IWorldAccessor world)
        {
            return Neutralize
                || ItemEternalStewNutritionPortion.GetMealSatietyMultiplier(world) <= 1f;
        }

        public static FoodNutritionProperties NormalizeIngredient(
            IWorldAccessor world,
            ItemStack source,
            FoodNutritionProperties nutrition)
        {
            if (!RemoveIngredientCookedFactor(world) || nutrition == null) return nutrition;

            nutrition.Satiety /= GetIngredientCookedMultiplier(source);
            return nutrition;
        }

        public static FoodNutritionProperties[] GetIngredientNutrition(
            IWorldAccessor world,
            ItemStack source,
            EntityAgent eater)
        {
            if (world == null || source?.Collectible == null || source.StackSize <= 0)
            {
                return Array.Empty<FoodNutritionProperties>();
            }

            FoodNutritionProperties ordinary = BlockMeal.GetIngredientStackNutritionProperties(
                world, source, eater);
            NormalizeIngredient(world, source, ordinary);

            List<FoodNutritionProperties> nutrition = new List<FoodNutritionProperties>();
            float[] expanded = GetAcaExpandedSatieties(source);
            if (expanded != null)
            {
                for (int i = 0; i < expanded.Length; i++)
                {
                    if (!float.IsFinite(expanded[i]))
                    {
                        return Array.Empty<FoodNutritionProperties>();
                    }
                }

                float multiplier = GetAcaExpandedSatietyMultiplier(source);
                float satietyMultiplier = Neutralize ? 1f : multiplier;
                float stackSize = source.StackSize;
                for (int i = 1; i <= 5; i++)
                {
                    if (expanded[i] == 0f) continue;

                    FoodNutritionProperties extra = new FoodNutritionProperties
                    {
                        FoodCategory = (EnumFoodCategory)(i - 1),
                        Satiety = expanded[i] * satietyMultiplier * stackSize
                    };
                    if (nutrition.Count == 0)
                    {
                        extra.Health = expanded[0] * multiplier * stackSize;
                    }
                    nutrition.Add(extra);
                }
            }

            if (ordinary != null) nutrition.Add(ordinary);
            return nutrition.ToArray();
        }

        public static void NormalizePreparedMeal(
            IWorldAccessor world,
            ItemSlot mealSlot,
            IReadOnlyList<ItemStack> contents,
            EntityAgent eater,
            bool multiplyWithStackSize,
            float nutritionMul,
            float healthMul,
            FoodNutritionProperties[] nutrition)
        {
            if (nutrition == null || nutrition.Length == 0) return;

            float balancedDietMultiplier = GetBalancedDietMultiplier(nutrition);
            for (int i = 0; i < nutrition.Length; i++)
            {
                if (nutrition[i] != null)
                {
                    nutrition[i].Satiety /= balancedDietMultiplier;
                }
            }

            if (!Neutralize) return;

            bool removeCookedFactor =
                ItemEternalStewNutritionPortion.GetMealSatietyMultiplier(world) > 1f;

            int nutritionIndex = 0;
            if (contents == null) return;
            for (int i = 0; i < contents.Count && nutritionIndex < nutrition.Length; i++)
            {
                ItemStack content = contents[i];
                if (content?.Collectible == null) continue;

                FoodNutritionProperties[] componentNutrition;
                try
                {
                    componentNutrition = BlockMeal.GetContentNutritionProperties(
                        world,
                        mealSlot,
                        new[] { content },
                        eater,
                        multiplyWithStackSize,
                        nutritionMul,
                        healthMul) ?? Array.Empty<FoodNutritionProperties>();
                }
                catch
                {
                    componentNutrition = Array.Empty<FoodNutritionProperties>();
                }
                float cookedMultiplier = removeCookedFactor
                    ? GetIngredientCookedMultiplier(content)
                    : 1f;
                int expandedCategories = GetAcaExpandedCategoryCount(content);
                bool hasExpandedSatiety = expandedCategories > 0
                    && componentNutrition.Length == expandedCategories + 1;
                float expandedMultiplier = hasExpandedSatiety
                    ? GetAcaExpandedSatietyMultiplier(content)
                    : 1f;
                for (int j = 0; j < componentNutrition.Length && nutritionIndex < nutrition.Length; j++)
                {
                    if (nutrition[nutritionIndex] != null)
                    {
                        float multiplier = hasExpandedSatiety && j < expandedCategories
                            ? expandedMultiplier
                            : cookedMultiplier;
                        nutrition[nutritionIndex].Satiety /= multiplier;
                    }
                    nutritionIndex++;
                }
            }
        }

        private static float GetIngredientCookedMultiplier(ItemStack source)
        {
            if (source?.Collectible == null) return 1f;

            WaterTightContainableProps liquid = BlockLiquidContainerBase.GetContainableProps(source);
            if (liquid?.NutritionPropsPerLitreWhenInMeal != null
                || source.Collectible.Attributes?["nutritionPropsWhenInMeal"]?.Exists == true)
            {
                return 1f;
            }

            return VanillaCookedMealMultiplier;
        }

        private static int GetAcaExpandedCategoryCount(ItemStack source)
        {
            float[] expanded = GetAcaExpandedSatieties(source);
            if (expanded == null) return 0;

            int count = 0;
            for (int i = 1; i <= 5; i++)
            {
                if (expanded[i] != 0f) count++;
            }
            return count;
        }

        private static float[] GetAcaExpandedSatieties(ItemStack source)
        {
            Type type = source?.Collectible?.GetType();
            while (type != null && type.FullName != "ACulinaryArtillery.ItemExpandedRawFood")
            {
                type = type.BaseType;
            }
            if (type == null
                || source.Attributes?["expandedSats"] is not FloatArrayAttribute satieties
                || satieties.value?.Length != 6)
            {
                return null;
            }

            return satieties.value;
        }

        private static float GetAcaExpandedSatietyMultiplier(ItemStack source)
        {
            float multiplier = source?.Collectible?.Attributes?["satMult"]?.AsFloat(1f) ?? 1f;
            return float.IsFinite(multiplier) && multiplier > 0f ? multiplier : 1f;
        }

        public static float GetBalancedDietMultiplier(
            EsNutrientPoolSet nutrition,
            bool noNutrition = false)
        {
            if (!balancedDietEnabled || balancedDietCalculator == null || nutrition == null)
            {
                return 1f;
            }

            List<FoodNutritionProperties> properties = new List<FoodNutritionProperties>();
            for (int i = 0; i < nutrition.Pools.Length; i++)
            {
                EsNutrientPool pool = nutrition.Pools[i];
                if (pool == null || !pool.HasNutrition) continue;

                properties.Add(new FoodNutritionProperties
                {
                    FoodCategory = noNutrition ? EnumFoodCategory.NoNutrition : pool.Category,
                    Satiety = pool.Satiety,
                    Health = pool.Health,
                    Intoxication = pool.Intoxication,
                    Psychedelic = pool.Psychedelic
                });
            }

            return GetBalancedDietMultiplier(properties.ToArray());
        }

        public static float GetBalancedDietMultiplier(FoodNutritionProperties[] properties)
        {
            if (!balancedDietEnabled || balancedDietCalculator == null || properties == null)
            {
                return 1f;
            }

            try
            {
                object value = balancedDietCalculator.Invoke(
                    null,
                    new object[] { properties });
                if (value is float multiplier && float.IsFinite(multiplier) && multiplier > 0f)
                {
                    return multiplier;
                }
            }
            catch (Exception ex)
            {
                if (!invocationFailureLogged)
                {
                    invocationFailureLogged = true;
                    logger?.Warning(
                        "[EternalStew] Balanced Diet multiplier lookup failed: {0}",
                        Unwrap(ex).Message);
                }
            }

            return 1f;
        }

        private static Type FindBalancedDietCalculatorType(Mod balancedDietMod)
        {
            if (balancedDietMod?.Systems != null)
            {
                foreach (ModSystem system in balancedDietMod.Systems)
                {
                    Type found = system?.GetType().Assembly.GetType(
                        BalancedDietCalculatorTypeName, false);
                    if (found != null) return found;
                }
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type found = assemblies[i].GetType(BalancedDietCalculatorTypeName, false);
                if (found != null) return found;
            }

            return null;
        }

        private static Exception Unwrap(Exception ex)
        {
            return ex is TargetInvocationException invocation && invocation.InnerException != null
                ? invocation.InnerException
                : ex;
        }
    }
}
