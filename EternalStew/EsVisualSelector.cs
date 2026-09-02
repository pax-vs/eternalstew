using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace EternalStew
{
    public static class EsVisualSelector
    {
        private const int MaxIngredients = 4;

        public static EsVisualDescriptor BuildDescriptor(
            IEnumerable<ItemStack> stacks,
            bool hasBroth,
            bool isRotten = false,
            AssetLocation brothTexture = null)
        {
            if (isRotten)
            {
                return new EsVisualDescriptor(EsMealVisualLayout.Rot, hasBroth, true, Array.Empty<EsVisualIngredient>(), brothTexture);
            }

            if (stacks == null)
            {
                return hasBroth
                    ? new EsVisualDescriptor(EsMealVisualLayout.Soup, true, false, Array.Empty<EsVisualIngredient>(), brothTexture)
                    : EsVisualDescriptor.Empty;
            }

            List<ItemStack> stackList = stacks
                .Where(stack => stack != null && stack.StackSize > 0 && stack.Collectible != null)
                .ToList();

            if (stackList.Count == 0)
            {
                return hasBroth
                    ? new EsVisualDescriptor(EsMealVisualLayout.Soup, true, false, Array.Empty<EsVisualIngredient>(), brothTexture)
                    : EsVisualDescriptor.Empty;
            }

            Dictionary<string, AggregateVisual> aggregates = new Dictionary<string, AggregateVisual>(StringComparer.OrdinalIgnoreCase);

            foreach (ItemStack stack in stackList)
            {
                if (!TryResolveVisual(stack, out string broadCategory, out string visualToken, out AssetLocation sourceCode))
                {
                    continue;
                }

                float weight = Math.Max(0.05f, EsStewServingMath.GetVisualWeight(stack));
                string key = !string.IsNullOrWhiteSpace(visualToken)
                    ? visualToken
                    : sourceCode?.ToShortString() ?? broadCategory ?? "unknown";

                if (aggregates.TryGetValue(key, out AggregateVisual aggregate))
                {
                    aggregate.Weight += weight;
                    if (aggregate.SourceCode == null && sourceCode != null)
                    {
                        aggregate.SourceCode = sourceCode.Clone();
                    }
                }
                else
                {
                    aggregates[key] = new AggregateVisual
                    {
                        BroadCategory = broadCategory ?? string.Empty,
                        VisualToken = visualToken ?? string.Empty,
                        SourceCode = sourceCode?.Clone(),
                        Weight = weight
                    };
                }
            }

            EsVisualIngredient[] ingredients = aggregates.Values
                .OrderByDescending(val => val.Weight)
                .ThenBy(val => val.VisualToken ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(val => new EsVisualIngredient(val.BroadCategory, val.VisualToken, val.SourceCode, val.Weight))
                .Take(MaxIngredients)
                .ToArray();

            if (ingredients.Length == 0)
            {
                return hasBroth
                    ? new EsVisualDescriptor(EsMealVisualLayout.Soup, true, false, Array.Empty<EsVisualIngredient>())
                    : EsVisualDescriptor.Empty;
            }

            EsMealVisualLayout layout = ChooseLayout(ingredients, hasBroth);
            return new EsVisualDescriptor(layout, hasBroth, false, ingredients, brothTexture);
        }

        private static EsMealVisualLayout ChooseLayout(EsVisualIngredient[] ingredients, bool hasBroth)
        {
            if (ingredients == null || ingredients.Length == 0)
            {
                return hasBroth ? EsMealVisualLayout.Soup : EsMealVisualLayout.None;
            }

            float meatWeight = SumByCategory(ingredients, "meat");
            float grainWeight = SumByCategory(ingredients, "grain");
            float eggWeight = SumByCategory(ingredients, "egg");
            float vegWeight = SumByCategory(ingredients, "vegetable");
            float fruitWeight = SumByCategory(ingredients, "fruit");
            float toppingWeight = SumByCategory(ingredients, "topping");

            if (eggWeight > 0f && meatWeight <= 0f && grainWeight <= 0f && eggWeight >= vegWeight)
            {
                return EsMealVisualLayout.ScrambledEggs;
            }

            if (grainWeight > 0f && (grainWeight >= meatWeight && grainWeight >= vegWeight))
            {
                return EsMealVisualLayout.Porridge;
            }

            if (meatWeight > 0f)
            {
                return EsMealVisualLayout.MeatyStew;
            }

            if (grainWeight > 0f || fruitWeight > 0f || toppingWeight > 0f)
            {
                return EsMealVisualLayout.Porridge;
            }

            if (hasBroth && ingredients.Length <= 3 && vegWeight > 0f)
            {
                return EsMealVisualLayout.Soup;
            }

            return EsMealVisualLayout.VegetableStew;
        }

        private static float SumByCategory(IEnumerable<EsVisualIngredient> ingredients, string broadCategory)
        {
            if (ingredients == null || string.IsNullOrWhiteSpace(broadCategory))
            {
                return 0f;
            }

            return ingredients
                .Where(ingredient => broadCategory.Equals(ingredient?.BroadCategory, StringComparison.OrdinalIgnoreCase))
                .Sum(ingredient => ingredient?.Weight ?? 0f);
        }

        private static bool TryResolveVisual(ItemStack stack, out string broadCategory, out string visualToken, out AssetLocation sourceCode)
        {
            broadCategory = null;
            visualToken = null;
            sourceCode = stack?.Collectible?.Code?.Clone();

            if (stack?.Collectible == null)
            {
                return false;
            }

            broadCategory = stack.Attributes?.GetString(EsStewBalance.IngredientBroadCategoryKey, null);
            visualToken = stack.Attributes?.GetString(EsStewBalance.IngredientVisualTokenKey, null);

            if (string.IsNullOrWhiteSpace(broadCategory) || string.IsNullOrWhiteSpace(visualToken))
            {
                EsResolvedIngredient resolved = EsIngredientResolver.Current.Resolve(stack);
                if (resolved == null || !resolved.Accepted || !resolved.HasVisual)
                {
                    return false;
                }

                broadCategory = string.IsNullOrWhiteSpace(broadCategory) ? resolved.BroadCategory : broadCategory;
                visualToken = string.IsNullOrWhiteSpace(visualToken) ? resolved.VisualToken : visualToken;
            }

            return !string.IsNullOrWhiteSpace(visualToken);
        }

        private sealed class AggregateVisual
        {
            public string BroadCategory;
            public string VisualToken;
            public AssetLocation SourceCode;
            public float Weight;
        }
    }
}
