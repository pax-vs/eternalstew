using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace EternalStew
{
    internal enum EsPreparedMealKind
    {
        MealServing,
        PieSlice
    }

    internal sealed class EsPreparedMealContribution
    {
        public EsPreparedMealKind Kind { get; set; }
        public float SourceServings { get; set; }
        public EsNutrientPoolSet SolidNutrition { get; } = new EsNutrientPoolSet();
        public EsBrothMixture Broth { get; } = new EsBrothMixture();
        public List<ItemStack> VisualIngredients { get; } = new List<ItemStack>();
        public bool HasHydrationData { get; set; }
        public float SolidHydrationMass { get; set; }
        public float LiquidHydrationMass { get; set; }

        public float SolidContentUnits => SolidNutrition.TotalSolidContentUnits;
        public float LiquidLitres => Broth.TotalLitres;
        public float TotalSatiety => SolidNutrition.TotalSatiety + Broth.TotalNutrition.TotalSatiety;
        public float TotalHealth => SolidNutrition.TotalHealth + Broth.TotalNutrition.TotalHealth;
    }

    internal static class EsPreparedMealResolver
    {
        public static bool IsCandidate(ItemStack stack)
        {
            return stack?.Collectible is IBlockMealContainer
                && stack.Collectible is not BlockCrock
                && !IsEternalStewBowl(stack);
        }

        public static bool TryResolve(
            IWorldAccessor world,
            ItemSlot sourceSlot,
            EntityAgent eater,
            out EsPreparedMealContribution contribution,
            out string reasonCode)
        {
            contribution = null;
            reasonCode = "not-prepared-meal";

            ItemStack heldStack = sourceSlot?.Itemstack;
            if (world == null || heldStack?.Collectible is not IBlockMealContainer)
            {
                return false;
            }

            if (heldStack.Collectible is BlockCrock)
            {
                reasonCode = "unsupported-crock";
                return false;
            }

            if (IsEternalStewBowl(heldStack))
            {
                reasonCode = "eternal-stew-bowl";
                return false;
            }

            ItemStack mealStack = heldStack.Clone();
            mealStack.StackSize = 1;
            EsPreparedMealContribution resolved = new EsPreparedMealContribution
            {
                HasHydrationData = EsHydrationCompat.Enabled
            };

            if (mealStack.Collectible is BlockPie pie)
            {
                string state = pie.State ?? string.Empty;
                if (!state.Equals("perfect", StringComparison.OrdinalIgnoreCase)
                    && !state.Equals("charred", StringComparison.OrdinalIgnoreCase))
                {
                    reasonCode = "not-cooked";
                    return false;
                }

                ItemStack pieRemainder = mealStack.Clone();
                ItemStack slice = BlockPie.TakeSlice(ref pieRemainder);
                if (slice == null)
                {
                    reasonCode = "empty";
                    return false;
                }

                slice.StackSize = 1;
                mealStack = slice;
                resolved.Kind = EsPreparedMealKind.PieSlice;
                resolved.SourceServings = 0.25f;
            }
            else
            {
                IBlockMealContainer heldContainer = (IBlockMealContainer)mealStack.Collectible;
                float servings;
                try
                {
                    servings = heldContainer.GetQuantityServings(world, mealStack);
                }
                catch
                {
                    reasonCode = "invalid-container";
                    return false;
                }

                if (!float.IsFinite(servings) || servings <= EsStewData.LiquidEpsilon)
                {
                    reasonCode = "empty";
                    return false;
                }

                resolved.Kind = EsPreparedMealKind.MealServing;
                resolved.SourceServings = Math.Min(1f, servings);
            }

            IBlockMealContainer mealContainer = mealStack.Collectible as IBlockMealContainer;
            ItemStack[] contents;
            string recipeCode;
            try
            {
                contents = mealContainer?.GetNonEmptyContents(world, mealStack) ?? Array.Empty<ItemStack>();
                recipeCode = mealContainer?.GetRecipeCode(world, mealStack);
            }
            catch
            {
                reasonCode = "invalid-container";
                return false;
            }

            if (contents.Length == 0)
            {
                reasonCode = "empty";
                return false;
            }

            if (!TryGetHighestPerishTransitionLevel(
                world,
                sourceSlot.Inventory,
                contents,
                out float spoilageLevel))
            {
                reasonCode = "invalid-spoilage-data";
                return false;
            }
            if (spoilageLevel > EsStewBalance.MaxReintegrationSpoilageLevel)
            {
                reasonCode = "too-spoiled";
                return false;
            }

            try
            {
                if (MealMeshCache.ContentsRotten(contents))
                {
                    reasonCode = "rotten";
                    return false;
                }
            }
            catch
            {
                reasonCode = "invalid-container";
                return false;
            }

            DummySlot mealSlot = new DummySlot(mealStack, sourceSlot.Inventory);
            float nutritionMul = 1f;
            float healthMul = 1f;
            if (mealStack.Collectible is BlockMeal blockMeal)
            {
                float[] multipliers;
                try
                {
                    multipliers = blockMeal.GetNutritionHealthMul(null, mealSlot, eater);
                }
                catch
                {
                    reasonCode = "invalid-nutrition";
                    return false;
                }
                if (multipliers != null && multipliers.Length > 0) nutritionMul = multipliers[0];
                if (multipliers != null && multipliers.Length > 1) healthMul = multipliers[1];
                if (!float.IsFinite(nutritionMul) || !float.IsFinite(healthMul))
                {
                    reasonCode = "invalid-nutrition";
                    return false;
                }
            }

            bool multiplyWithStackSize = string.IsNullOrEmpty(recipeCode);
            List<ItemStack> solidContents = new List<ItemStack>();
            List<ItemStack> liquidContents = new List<ItemStack>();
            for (int i = 0; i < contents.Length; i++)
            {
                ItemStack content = contents[i];
                if (content == null || content.Collectible == null || content.StackSize <= 0) continue;
                if (BlockLiquidContainerBase.GetContainableProps(content) != null)
                {
                    liquidContents.Add(content);
                }
                else
                {
                    solidContents.Add(content);
                }
            }

            if (!TryAddSolidContribution(
                world,
                mealSlot,
                eater,
                solidContents,
                resolved.SourceServings,
                multiplyWithStackSize,
                nutritionMul,
                healthMul,
                resolved,
                out reasonCode))
            {
                return false;
            }

            if (!TryAddLiquidContribution(
                world,
                mealSlot,
                eater,
                liquidContents,
                resolved.SourceServings,
                multiplyWithStackSize,
                nutritionMul,
                healthMul,
                resolved,
                out reasonCode))
            {
                return false;
            }

            if (resolved.SolidContentUnits <= EsStewData.LiquidEpsilon)
            {
                reasonCode = "no-solid-content";
                return false;
            }

            if (resolved.TotalHealth < 0f)
            {
                reasonCode = "harmful";
                return false;
            }

            if (resolved.TotalSatiety <= EsStewData.LiquidEpsilon
                && resolved.TotalHealth <= EsStewData.LiquidEpsilon)
            {
                reasonCode = "no-nutrition";
                return false;
            }

            contribution = resolved;
            reasonCode = "ok";
            return true;
        }

        private static bool TryGetHighestPerishTransitionLevel(
            IWorldAccessor world,
            InventoryBase inventory,
            ItemStack[] contents,
            out float highestLevel)
        {
            highestLevel = 0f;
            if (world == null || contents == null) return false;

            try
            {
                for (int i = 0; i < contents.Length; i++)
                {
                    ItemStack content = contents[i];
                    if (content?.Collectible == null) continue;

                    TransitionState state = content.Collectible.UpdateAndGetTransitionState(
                        world,
                        new DummySlot(content, inventory),
                        EnumTransitionType.Perish);
                    if (state == null) continue;
                    if (!float.IsFinite(state.TransitionLevel)) return false;

                    highestLevel = Math.Max(highestLevel, Math.Max(0f, state.TransitionLevel));
                }
            }
            catch
            {
                return false;
            }

            return true;
        }

        private static bool TryAddSolidContribution(
            IWorldAccessor world,
            ItemSlot mealSlot,
            EntityAgent eater,
            List<ItemStack> contents,
            float transferFraction,
            bool multiplyWithStackSize,
            float nutritionMul,
            float healthMul,
            EsPreparedMealContribution contribution,
            out string reasonCode)
        {
            reasonCode = "ok";
            if (contents.Count == 0) return true;

            FoodNutritionProperties[] nutrition;
            try
            {
                nutrition = BlockMeal.GetContentNutritionProperties(
                    world,
                    mealSlot,
                    contents.ToArray(),
                    eater,
                    multiplyWithStackSize,
                    nutritionMul,
                    healthMul) ?? Array.Empty<FoodNutritionProperties>();
            }
            catch
            {
                reasonCode = "invalid-nutrition";
                return false;
            }

            for (int i = 0; i < nutrition.Length; i++)
            {
                FoodNutritionProperties props = nutrition[i];
                if (props == null) continue;
                if (!HasFiniteNutrition(props))
                {
                    reasonCode = "invalid-nutrition";
                    return false;
                }
                if (props.Health < 0f)
                {
                    reasonCode = "harmful";
                    return false;
                }
                contribution.SolidNutrition.AddNutritionMass(props, transferFraction);
            }

            for (int i = 0; i < contents.Count; i++)
            {
                ItemStack content = contents[i];
                float units = Math.Max(0f, content.StackSize * transferFraction);
                if (!float.IsFinite(units) || units <= EsStewData.LiquidEpsilon) continue;

                ItemStack probe = content.Clone();
                probe.StackSize = 1;
                FoodNutritionProperties unitProps = null;
                try
                {
                    unitProps = BlockMeal.GetIngredientStackNutritionProperties(world, probe, eater);
                }
                catch
                {
                    // The source still counts toward physical capacity even when a
                    // modded component cannot expose an individual food category.
                }
                EnumFoodCategory category = EsNutrientPoolSet.NormalizeCategory(
                    unitProps?.FoodCategory ?? EnumFoodCategory.Unknown);
                contribution.SolidNutrition.Get(category).SolidContentUnits += units;

                if (contribution.HasHydrationData)
                {
                    contribution.SolidHydrationMass += EsHydrationCompat.GetSourceHydration(content) * units;
                }

                EsResolvedIngredient visual;
                try
                {
                    visual = EsIngredientResolver.Current.Resolve(content);
                }
                catch
                {
                    visual = null;
                }
                if (visual?.Accepted != true && contribution.Kind == EsPreparedMealKind.PieSlice)
                {
                    visual = TryResolvePieCrustVisual(content);
                }
                if (visual?.Accepted != true) continue;

                ItemStack visualStack = content.Clone();
                visualStack.StackSize = 1;
                EsStewBalance.ApplyResolvedMetadata(visualStack, visual);
                EsStewServingMath.StripSpoilageMetadata(visualStack);
                EsStewServingMath.SetVisualWeight(visualStack, units);
                contribution.VisualIngredients.Add(visualStack);
            }

            return true;
        }

        private static bool TryAddLiquidContribution(
            IWorldAccessor world,
            ItemSlot mealSlot,
            EntityAgent eater,
            List<ItemStack> contents,
            float transferFraction,
            bool multiplyWithStackSize,
            float nutritionMul,
            float healthMul,
            EsPreparedMealContribution contribution,
            out string reasonCode)
        {
            reasonCode = "ok";
            for (int i = 0; i < contents.Count; i++)
            {
                ItemStack content = contents[i];
                WaterTightContainableProps containable = BlockLiquidContainerBase.GetContainableProps(content);
                if (containable == null || containable.ItemsPerLitre <= 0f)
                {
                    reasonCode = "unsupported-liquid";
                    return false;
                }

                EsResolvedLiquid liquid;
                try
                {
                    if (!EsLiquidRules.TryResolveContent(world, content, out liquid))
                    {
                        reasonCode = "unsupported-liquid";
                        return false;
                    }
                }
                catch
                {
                    reasonCode = "unsupported-liquid";
                    return false;
                }

                float litres = content.StackSize / containable.ItemsPerLitre * transferFraction;
                if (!float.IsFinite(litres) || litres <= EsStewData.LiquidEpsilon) continue;

                FoodNutritionProperties[] nutrition;
                try
                {
                    nutrition = BlockMeal.GetContentNutritionProperties(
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
                    reasonCode = "invalid-nutrition";
                    return false;
                }

                EsNutrientPool nutritionMass = new EsNutrientPool
                {
                    Category = EsNutrientPoolSet.NormalizeCategory(
                        liquid?.NutritionPerLitre?.FoodCategory ?? EnumFoodCategory.Unknown)
                };

                for (int j = 0; j < nutrition.Length; j++)
                {
                    FoodNutritionProperties props = nutrition[j];
                    if (props == null) continue;
                    if (!HasFiniteNutrition(props))
                    {
                        reasonCode = "invalid-nutrition";
                        return false;
                    }
                    if (props.Health < 0f)
                    {
                        reasonCode = "harmful";
                        return false;
                    }

                    nutritionMass.Category = EsNutrientPoolSet.NormalizeCategory(props.FoodCategory);
                    nutritionMass.Satiety += props.Satiety * transferFraction;
                    nutritionMass.Health += props.Health * transferFraction;
                    nutritionMass.Intoxication += props.Intoxication * transferFraction;
                    nutritionMass.Psychedelic += props.Psychedelic * transferFraction;
                }

                if (nutrition.Length == 0 && liquid?.NutritionPerLitre != null)
                {
                    nutritionMass.Satiety = liquid.NutritionPerLitre.Satiety * litres;
                    nutritionMass.Health = liquid.NutritionPerLitre.Health * litres;
                    nutritionMass.Intoxication = liquid.NutritionPerLitre.Intoxication * litres;
                    nutritionMass.Psychedelic = liquid.NutritionPerLitre.Psychedelic * litres;
                }

                contribution.Broth.AddNutritionMass(content, litres, nutritionMass);
                if (contribution.HasHydrationData)
                {
                    contribution.LiquidHydrationMass += EsHydrationCompat.GetSourceHydration(content) * litres;
                }
            }

            return true;
        }

        private static EsResolvedIngredient TryResolvePieCrustVisual(ItemStack content)
        {
            string partType = content?.ItemAttributes?["inPieProperties"]?["partType"]?.AsString(null);
            if (!"Crust".Equals(partType, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string grainType = content.Collectible.Variant?["type"];
            string visualToken = ResolvePieCrustVisualToken(grainType);
            return EsResolvedIngredient.AcceptedMatch(
                "prepared-pie-crust",
                "grain",
                visualToken,
                "pie-crust",
                "prepared-meal");
        }

        private static string ResolvePieCrustVisualToken(string grainType)
        {
            if (!string.IsNullOrWhiteSpace(grainType))
            {
                string candidate = "grain." + grainType.Trim().ToLowerInvariant();
                if (EsVisualTokenRegistry.Current.TryGetBroadCategory(candidate, out string broadCategory)
                    && broadCategory.Equals("grain", StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }

            return "grain.generic";
        }

        private static bool HasFiniteNutrition(FoodNutritionProperties props)
        {
            return props != null
                && float.IsFinite(props.Satiety)
                && float.IsFinite(props.Health)
                && float.IsFinite(props.Intoxication)
                && float.IsFinite(props.Psychedelic);
        }

        public static bool IsEternalStewBowl(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null || !code.Domain.Equals("eternalstew", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return code.Path.StartsWith("bowl-", StringComparison.OrdinalIgnoreCase)
                && code.Path.EndsWith("-meal", StringComparison.OrdinalIgnoreCase);
        }
    }
}
