using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    public sealed class EsBrothComponent
    {
        public string SourceCode { get; set; } = string.Empty;
        public ItemStack SourceStack { get; set; }
        public float Litres { get; set; }
        public EsNutrientPool NutritionMass { get; set; } = new EsNutrientPool
        {
            Category = EnumFoodCategory.Unknown
        };

        public EsBrothComponent Clone()
        {
            return new EsBrothComponent
            {
                SourceCode = SourceCode,
                SourceStack = EsBrothMixture.CloneSourceStack(SourceStack),
                Litres = Litres,
                NutritionMass = NutritionMass?.Clone() ?? new EsNutrientPool
                {
                    Category = EnumFoodCategory.Unknown
                }
            };
        }
    }

    public sealed class EsBrothMixture
    {
        private const string ComponentPrefix = "component";
        private const string InfusedNutritionKey = "infusedNutrition";
        private readonly List<EsBrothComponent> components = new List<EsBrothComponent>();
        private EsNutrientPoolSet infusedNutrition = new EsNutrientPoolSet();

        public IReadOnlyList<EsBrothComponent> Components => components;
        public EsNutrientPoolSet InfusedNutrition => infusedNutrition;
        public float TotalLitres => components.Sum(component => Math.Max(0f, component?.Litres ?? 0f));

        public EsNutrientPoolSet TotalNutrition
        {
            get
            {
                EsNutrientPoolSet total = new EsNutrientPoolSet();
                for (int i = 0; i < components.Count; i++)
                {
                    total.Add(components[i]?.NutritionMass);
                }
                for (int i = 0; i < infusedNutrition.Pools.Length; i++)
                {
                    total.Add(infusedNutrition.Pools[i]);
                }
                return total;
            }
        }

        public EsBrothMixture Clone()
        {
            return Scaled(1f);
        }

        public EsBrothMixture Scaled(float factor)
        {
            factor = Math.Max(0f, factor);
            EsBrothMixture clone = new EsBrothMixture();
            if (factor <= EsStewData.LiquidEpsilon) return clone;

            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] != null)
                {
                    EsBrothComponent component = components[i].Clone();
                    component.Litres *= factor;
                    component.NutritionMass = component.NutritionMass?.Scaled(factor)
                        ?? new EsNutrientPool { Category = EnumFoodCategory.Unknown };
                    clone.components.Add(component);
                }
            }
            clone.infusedNutrition = infusedNutrition?.Scaled(factor) ?? new EsNutrientPoolSet();
            return clone;
        }

        public EsBrothMixture PreviewSlice(float litres)
        {
            float totalLitres = TotalLitres;
            if (totalLitres <= EsStewData.LiquidEpsilon || litres <= EsStewData.LiquidEpsilon)
            {
                return new EsBrothMixture();
            }

            return Scaled(Math.Min(1f, Math.Max(0f, litres / totalLitres)));
        }

        public void Clear()
        {
            components.Clear();
            infusedNutrition = new EsNutrientPoolSet();
        }

        public void AddInfusedNutrition(EsNutrientPoolSet nutrition)
        {
            if (nutrition == null || TotalLitres <= EsStewData.LiquidEpsilon) return;
            infusedNutrition ??= new EsNutrientPoolSet();
            for (int i = 0; i < nutrition.Pools.Length; i++)
            {
                EsNutrientPool amount = nutrition.Pools[i];
                if (!amount.HasNutrition) continue;
                EsNutrientPool nutritionOnly = amount.Clone();
                nutritionOnly.SolidContentUnits = 0f;
                infusedNutrition.Add(nutritionOnly);
            }
        }

        public void Add(ItemStack sourceStack, float litres, FoodNutritionProperties nutritionPerLitre)
        {
            if (!float.IsFinite(litres) || litres <= EsStewData.LiquidEpsilon) return;

            EsNutrientPool nutritionMass = new EsNutrientPool
            {
                Category = EsNutrientPoolSet.NormalizeCategory(
                    nutritionPerLitre?.FoodCategory ?? EnumFoodCategory.Unknown)
            };
            if (nutritionPerLitre != null)
            {
                nutritionMass.Satiety = nutritionPerLitre.Satiety * litres;
                nutritionMass.Health = nutritionPerLitre.Health * litres;
                nutritionMass.Intoxication = nutritionPerLitre.Intoxication * litres;
                nutritionMass.Psychedelic = nutritionPerLitre.Psychedelic * litres;
            }

            AddNutritionMass(sourceStack, null, litres, nutritionMass);
        }

        public void AddCategoryNutrition(ItemStack sourceStack, float litres, EsNutrientPoolSet nutritionPerLitre)
        {
            if (!float.IsFinite(litres) || litres <= EsStewData.LiquidEpsilon) return;
            AddNutritionMass(sourceStack, litres, nutritionPerLitre?.Scaled(litres));
        }

        public void AddNutritionMass(ItemStack sourceStack, float litres, EsNutrientPool nutritionMass)
        {
            AddNutritionMass(sourceStack, null, litres, nutritionMass);
        }

        public void AddNutritionMass(ItemStack sourceStack, float litres, EsNutrientPoolSet nutritionMass)
        {
            if (!float.IsFinite(litres) || litres <= EsStewData.LiquidEpsilon) return;
            AddNutritionMass(sourceStack, litres, new EsNutrientPool
            {
                Category = EnumFoodCategory.Unknown
            });
            AddInfusedNutrition(nutritionMass);
        }

        private void AddNutritionMass(
            ItemStack sourceStack,
            string fallbackSourceCode,
            float litres,
            EsNutrientPool nutritionMass)
        {
            if (!float.IsFinite(litres) || litres <= EsStewData.LiquidEpsilon) return;

            ItemStack source = CloneSourceStack(sourceStack);
            string sourceCode = source?.Collectible?.Code?.ToString()
                ?? sourceStack?.Collectible?.Code?.ToString()
                ?? fallbackSourceCode
                ?? string.Empty;
            string key = BuildComponentKey(sourceCode, source);
            EnumFoodCategory category = EsNutrientPoolSet.NormalizeCategory(
                nutritionMass?.Category ?? EnumFoodCategory.Unknown);

            EsBrothComponent component = components.FirstOrDefault(existing =>
                existing != null
                && existing.NutritionMass?.Category == category
                && string.Equals(BuildComponentKey(existing.SourceCode, existing.SourceStack), key, StringComparison.Ordinal));

            if (component == null)
            {
                component = new EsBrothComponent
                {
                    SourceCode = sourceCode,
                    SourceStack = source,
                    NutritionMass = new EsNutrientPool { Category = category }
                };
                components.Add(component);
            }

            component.Litres += litres;
            if (nutritionMass != null)
            {
                component.NutritionMass.Satiety += nutritionMass.Satiety;
                component.NutritionMass.Health += nutritionMass.Health;
                component.NutritionMass.Intoxication += nutritionMass.Intoxication;
                component.NutritionMass.Psychedelic += nutritionMass.Psychedelic;
            }
        }

        public void Add(EsBrothMixture addition)
        {
            if (addition == null) return;
            for (int i = 0; i < addition.components.Count; i++)
            {
                EsBrothComponent component = addition.components[i];
                if (component == null) continue;
                AddNutritionMass(
                    component.SourceStack,
                    component.SourceCode,
                    component.Litres,
                    component.NutritionMass);
            }
            AddInfusedNutrition(addition.infusedNutrition);
        }

        public EsNutrientPoolSet PreviewNutrition(float litres)
        {
            float totalLitres = TotalLitres;
            if (totalLitres <= EsStewData.LiquidEpsilon || litres <= EsStewData.LiquidEpsilon)
            {
                return new EsNutrientPoolSet();
            }

            float fraction = Math.Min(1f, Math.Max(0f, litres / totalLitres));
            return TotalNutrition.Scaled(fraction);
        }

        public EsNutrientPoolSet RemoveLitres(float litres)
        {
            float totalLitres = TotalLitres;
            if (totalLitres <= EsStewData.LiquidEpsilon || litres <= EsStewData.LiquidEpsilon)
            {
                return new EsNutrientPoolSet();
            }

            float fraction = Math.Min(1f, Math.Max(0f, litres / totalLitres));
            EsNutrientPoolSet removed = TotalNutrition.Scaled(fraction);
            float remainingFactor = 1f - fraction;

            for (int i = components.Count - 1; i >= 0; i--)
            {
                EsBrothComponent component = components[i];
                if (component == null)
                {
                    components.RemoveAt(i);
                    continue;
                }

                component.Litres *= remainingFactor;
                component.NutritionMass = component.NutritionMass?.Scaled(remainingFactor)
                    ?? new EsNutrientPool { Category = EnumFoodCategory.Unknown };

                if (component.Litres <= EsStewData.LiquidEpsilon)
                {
                    components.RemoveAt(i);
                }
            }

            infusedNutrition?.RemoveFraction(fraction);
            if (components.Count == 0)
            {
                infusedNutrition = new EsNutrientPoolSet();
            }

            return removed;
        }

        public ItemStack GetDominantSourceStack()
        {
            EsBrothComponent dominant = components
                .Where(component => component != null)
                .OrderByDescending(component => component.Litres)
                .FirstOrDefault();
            return CloneSourceStack(dominant?.SourceStack);
        }

        public void WriteToTree(ITreeAttribute tree)
        {
            if (tree == null) return;

            tree.SetInt("len", components.Count);
            for (int i = 0; i < components.Count; i++)
            {
                EsBrothComponent component = components[i];
                TreeAttribute entry = new TreeAttribute();
                entry.SetString("sourceCode", component?.SourceCode ?? string.Empty);
                entry.SetFloat("litres", Math.Max(0f, component?.Litres ?? 0f));
                if (component?.SourceStack != null)
                {
                    entry.SetItemstack("sourceStack", component.SourceStack);
                }

                EsNutrientPool nutrition = component?.NutritionMass;
                entry.SetInt("category", (int)EsNutrientPoolSet.NormalizeCategory(
                    nutrition?.Category ?? EnumFoodCategory.Unknown));
                entry.SetFloat("satiety", nutrition?.Satiety ?? 0f);
                entry.SetFloat("health", nutrition?.Health ?? 0f);
                entry.SetFloat("intoxication", nutrition?.Intoxication ?? 0f);
                entry.SetFloat("psychedelic", nutrition?.Psychedelic ?? 0f);
                tree[$"{ComponentPrefix}{i}"] = entry;
            }

            TreeAttribute infusedTree = new TreeAttribute();
            (infusedNutrition ?? new EsNutrientPoolSet()).WriteToTree(infusedTree);
            tree[InfusedNutritionKey] = infusedTree;
        }

        public static EsBrothMixture ReadFromTree(ITreeAttribute tree, IWorldAccessor world)
        {
            EsBrothMixture mixture = new EsBrothMixture();
            if (tree == null) return mixture;

            int len = Math.Max(0, tree.GetInt("len", 0));
            for (int i = 0; i < len; i++)
            {
                ITreeAttribute entry = tree.GetTreeAttribute($"{ComponentPrefix}{i}");
                if (entry == null) continue;

                float litres = Math.Max(0f, entry.GetFloat("litres", 0f));
                if (!float.IsFinite(litres) || litres <= EsStewData.LiquidEpsilon) continue;

                ItemStack sourceStack = entry.GetItemstack("sourceStack");
                sourceStack?.ResolveBlockOrItem(world);
                sourceStack = CloneSourceStack(sourceStack);

                EsBrothComponent component = new EsBrothComponent
                {
                    SourceCode = entry.GetString("sourceCode", sourceStack?.Collectible?.Code?.ToString() ?? string.Empty),
                    SourceStack = sourceStack,
                    Litres = litres,
                    NutritionMass = new EsNutrientPool
                    {
                        Category = EsNutrientPoolSet.NormalizeCategory(
                            (EnumFoodCategory)entry.GetInt("category", (int)EnumFoodCategory.Unknown)),
                        Satiety = entry.GetFloat("satiety", 0f),
                        Health = entry.GetFloat("health", 0f),
                        Intoxication = entry.GetFloat("intoxication", 0f),
                        Psychedelic = entry.GetFloat("psychedelic", 0f)
                    }
                };
                mixture.components.Add(component);
            }

            mixture.infusedNutrition = EsNutrientPoolSet.ReadFromTree(
                tree.GetTreeAttribute(InfusedNutritionKey));
            if (mixture.TotalLitres <= EsStewData.LiquidEpsilon)
            {
                mixture.infusedNutrition = new EsNutrientPoolSet();
            }

            return mixture;
        }

        public static EsBrothMixture FromLegacyWater(IWorldAccessor world, float litres)
        {
            EsBrothMixture mixture = new EsBrothMixture();
            if (litres <= EsStewData.LiquidEpsilon) return mixture;

            Item water = world?.GetItem(new AssetLocation("game:waterportion"));
            ItemStack waterStack = water == null ? null : new ItemStack(water, 1);
            mixture.Add(waterStack, litres, null);
            if (mixture.components.Count > 0 && string.IsNullOrEmpty(mixture.components[0].SourceCode))
            {
                mixture.components[0].SourceCode = "game:waterportion";
            }
            return mixture;
        }

        internal static ItemStack CloneSourceStack(ItemStack stack)
        {
            if (stack == null) return null;
            ItemStack clone = stack.Clone();
            clone.StackSize = 1;
            EsStewServingMath.StripSpoilageMetadata(clone);
            return clone;
        }

        private static string BuildComponentKey(string sourceCode, ItemStack sourceStack)
        {
            return sourceStack?.Collectible != null
                ? EsStewServingMath.GetServingStackKey(sourceStack)
                : sourceCode ?? string.Empty;
        }
    }
}
