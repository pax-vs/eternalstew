using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    public sealed class EsNutrientPool
    {
        public EnumFoodCategory Category { get; set; }
        public float Satiety { get; set; }
        public float Health { get; set; }
        public float Intoxication { get; set; }
        public float Psychedelic { get; set; }
        public float SolidContentUnits { get; set; }

        // Keep the persisted model compatible with existing saves and callers while
        // treating this value as physical solid content rather than a bowl serving.
        public float IngredientUnits
        {
            get => SolidContentUnits;
            set => SolidContentUnits = value;
        }

        public bool HasNutrition => Math.Abs(Satiety) > EsStewData.LiquidEpsilon
            || Math.Abs(Health) > EsStewData.LiquidEpsilon
            || Math.Abs(Intoxication) > EsStewData.LiquidEpsilon
            || Math.Abs(Psychedelic) > EsStewData.LiquidEpsilon;

        public bool IsEmpty => Math.Abs(Satiety) <= EsStewData.LiquidEpsilon
            && Math.Abs(Health) <= EsStewData.LiquidEpsilon
            && Math.Abs(Intoxication) <= EsStewData.LiquidEpsilon
            && Math.Abs(Psychedelic) <= EsStewData.LiquidEpsilon
            && SolidContentUnits <= EsStewData.LiquidEpsilon;

        public EsNutrientPool Clone()
        {
            return new EsNutrientPool
            {
                Category = Category,
                Satiety = Satiety,
                Health = Health,
                Intoxication = Intoxication,
                Psychedelic = Psychedelic,
                SolidContentUnits = SolidContentUnits
            };
        }

        public EsNutrientPool Scaled(float factor)
        {
            factor = Math.Max(0f, factor);
            EsNutrientPool clone = Clone();
            clone.Satiety *= factor;
            clone.Health *= factor;
            clone.Intoxication *= factor;
            clone.Psychedelic *= factor;
            clone.SolidContentUnits *= factor;
            return clone;
        }
    }

    public sealed class EsNutrientPoolSet
    {
        public static readonly EnumFoodCategory[] SupportedCategories =
        {
            EnumFoodCategory.Fruit,
            EnumFoodCategory.Vegetable,
            EnumFoodCategory.Protein,
            EnumFoodCategory.Grain,
            EnumFoodCategory.Dairy,
            EnumFoodCategory.Unknown,
            EnumFoodCategory.NoNutrition
        };

        private readonly EsNutrientPool[] pools;

        public EsNutrientPoolSet()
        {
            pools = new EsNutrientPool[SupportedCategories.Length];
            for (int i = 0; i < SupportedCategories.Length; i++)
            {
                pools[i] = new EsNutrientPool { Category = SupportedCategories[i] };
            }
        }

        public EsNutrientPool[] Pools => pools;

        public float TotalSatiety => Sum(pool => pool.Satiety);
        public float TotalHealth => Sum(pool => pool.Health);
        public float TotalIntoxication => Sum(pool => pool.Intoxication);
        public float TotalPsychedelic => Sum(pool => pool.Psychedelic);
        public float TotalSolidContentUnits => Sum(pool => pool.SolidContentUnits);
        public float TotalIngredientUnits => TotalSolidContentUnits;
        public bool HasContents => Array.Exists(pools, pool => !pool.IsEmpty);

        public EsNutrientPoolSet Clone()
        {
            EsNutrientPoolSet clone = new EsNutrientPoolSet();
            for (int i = 0; i < pools.Length; i++)
            {
                CopyPool(pools[i], clone.pools[i]);
            }
            return clone;
        }

        public EsNutrientPool Get(EnumFoodCategory category)
        {
            return pools[CategoryIndex(NormalizeCategory(category))];
        }

        public void Add(FoodNutritionProperties props, float solidContentUnits)
        {
            AddNutritionMass(props, solidContentUnits, solidContentUnits);
        }

        public void AddNutritionMass(FoodNutritionProperties props, float multiplier, float solidContentUnits = 0f)
        {
            if (props == null || multiplier <= 0f) return;

            EsNutrientPool pool = Get(props.FoodCategory);
            pool.Satiety += props.Satiety * multiplier;
            pool.Health += props.Health * multiplier;
            pool.Intoxication += props.Intoxication * multiplier;
            pool.Psychedelic += props.Psychedelic * multiplier;
            pool.SolidContentUnits += Math.Max(0f, solidContentUnits);
        }

        public void Add(EsNutrientPool amount)
        {
            if (amount == null || amount.IsEmpty) return;
            EsNutrientPool pool = Get(amount.Category);
            pool.Satiety += amount.Satiety;
            pool.Health += amount.Health;
            pool.Intoxication += amount.Intoxication;
            pool.Psychedelic += amount.Psychedelic;
            pool.SolidContentUnits += amount.SolidContentUnits;
        }

        public EsNutrientPoolSet AllocateProportional(float targetSatiety)
        {
            EsNutrientPoolSet allocation = new EsNutrientPoolSet();
            float available = Math.Max(0f, TotalSatiety);
            if (available <= EsStewData.LiquidEpsilon || targetSatiety <= 0f)
            {
                return allocation;
            }

            float fraction = Math.Min(1f, targetSatiety / available);
            for (int i = 0; i < pools.Length; i++)
            {
                CopyPool(pools[i].Scaled(fraction), allocation.pools[i]);
            }

            float correction = Math.Min(targetSatiety, available) - allocation.TotalSatiety;
            if (Math.Abs(correction) > 0.00001f)
            {
                EsNutrientPool largest = null;
                for (int i = 0; i < allocation.pools.Length; i++)
                {
                    if (largest == null || allocation.pools[i].Satiety > largest.Satiety)
                    {
                        largest = allocation.pools[i];
                    }
                }
                if (largest != null) largest.Satiety += correction;
            }

            return allocation;
        }

        public EsNutrientPoolSet Scaled(float factor)
        {
            factor = Math.Max(0f, factor);
            EsNutrientPoolSet scaled = new EsNutrientPoolSet();
            for (int i = 0; i < pools.Length; i++)
            {
                CopyPool(pools[i].Scaled(factor), scaled.pools[i]);
            }
            return scaled;
        }

        public EsNutrientPoolSet NutritionScaled(float factor)
        {
            factor = Math.Max(0f, factor);
            EsNutrientPoolSet scaled = new EsNutrientPoolSet();
            for (int i = 0; i < pools.Length; i++)
            {
                EsNutrientPool source = pools[i];
                EsNutrientPool target = scaled.pools[i];
                target.Satiety = source.Satiety * factor;
                target.Health = source.Health * factor;
                target.Intoxication = source.Intoxication * factor;
                target.Psychedelic = source.Psychedelic * factor;
            }
            return scaled;
        }

        public void ScaleNutrition(float factor)
        {
            factor = Math.Max(0f, factor);
            for (int i = 0; i < pools.Length; i++)
            {
                pools[i].Satiety *= factor;
                pools[i].Health *= factor;
                pools[i].Intoxication *= factor;
                pools[i].Psychedelic *= factor;
            }
        }

        public void Subtract(EsNutrientPoolSet allocation)
        {
            if (allocation == null) return;
            for (int i = 0; i < pools.Length; i++)
            {
                EsNutrientPool source = pools[i];
                EsNutrientPool removed = allocation.Get(source.Category);
                source.Satiety = SubtractTowardZero(source.Satiety, removed.Satiety);
                source.Health = SubtractTowardZero(source.Health, removed.Health);
                source.Intoxication = SubtractTowardZero(source.Intoxication, removed.Intoxication);
                source.Psychedelic = SubtractTowardZero(source.Psychedelic, removed.Psychedelic);
                source.SolidContentUnits = Math.Max(0f, source.SolidContentUnits - Math.Max(0f, removed.SolidContentUnits));
            }
        }

        public EsNutrientPoolSet RemoveFraction(float fraction)
        {
            fraction = Math.Max(0f, Math.Min(1f, fraction));
            EsNutrientPoolSet removed = new EsNutrientPoolSet();
            for (int i = 0; i < pools.Length; i++)
            {
                CopyPool(pools[i].Scaled(fraction), removed.pools[i]);
            }
            Subtract(removed);
            return removed;
        }

        public void WriteToTree(ITreeAttribute tree)
        {
            if (tree == null) return;
            tree.SetInt("len", pools.Length);
            for (int i = 0; i < pools.Length; i++)
            {
                EsNutrientPool pool = pools[i];
                TreeAttribute entry = new TreeAttribute();
                entry.SetInt("category", (int)pool.Category);
                entry.SetFloat("satiety", pool.Satiety);
                entry.SetFloat("health", pool.Health);
                entry.SetFloat("intoxication", pool.Intoxication);
                entry.SetFloat("psychedelic", pool.Psychedelic);
                entry.SetFloat("ingredientUnits", pool.SolidContentUnits);
                tree[$"pool{i}"] = entry;
            }
        }

        public static EsNutrientPoolSet ReadFromTree(ITreeAttribute tree)
        {
            EsNutrientPoolSet result = new EsNutrientPoolSet();
            if (tree == null) return result;

            int len = Math.Max(0, tree.GetInt("len", 0));
            for (int i = 0; i < len; i++)
            {
                ITreeAttribute entry = tree.GetTreeAttribute($"pool{i}");
                if (entry == null) continue;

                EnumFoodCategory category = NormalizeCategory((EnumFoodCategory)entry.GetInt("category", (int)EnumFoodCategory.Unknown));
                EsNutrientPool pool = result.Get(category);
                pool.Satiety += entry.GetFloat("satiety", 0f);
                pool.Health += entry.GetFloat("health", 0f);
                pool.Intoxication += entry.GetFloat("intoxication", 0f);
                pool.Psychedelic += entry.GetFloat("psychedelic", 0f);
                pool.SolidContentUnits += Math.Max(0f, entry.GetFloat("ingredientUnits", 0f));
            }
            return result;
        }

        public static EnumFoodCategory NormalizeCategory(EnumFoodCategory category)
        {
            return (category == EnumFoodCategory.NoNutrition
                || category >= EnumFoodCategory.Fruit && category <= EnumFoodCategory.Unknown)
                ? category
                : EnumFoodCategory.Unknown;
        }

        private static int CategoryIndex(EnumFoodCategory category)
        {
            if (category == EnumFoodCategory.NoNutrition)
            {
                return SupportedCategories.Length - 1;
            }

            int index = (int)category;
            return index >= 0 && index <= (int)EnumFoodCategory.Unknown
                ? index
                : (int)EnumFoodCategory.Unknown;
        }

        private float Sum(System.Func<EsNutrientPool, float> selector)
        {
            float total = 0f;
            for (int i = 0; i < pools.Length; i++) total += selector(pools[i]);
            return total;
        }

        private static void CopyPool(EsNutrientPool source, EsNutrientPool target)
        {
            target.Category = source.Category;
            target.Satiety = source.Satiety;
            target.Health = source.Health;
            target.Intoxication = source.Intoxication;
            target.Psychedelic = source.Psychedelic;
            target.SolidContentUnits = source.SolidContentUnits;
        }

        private static float SubtractTowardZero(float current, float removed)
        {
            float value = current - removed;
            if (current >= 0f) return Math.Max(0f, value);
            return Math.Min(0f, value);
        }
    }
}
