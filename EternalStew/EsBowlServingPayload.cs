using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    public sealed class EsBowlServingPayload
    {
        public const string AttributeKey = "esServingPayload";
        public const int CurrentVersion = 3;
        private const int MinimumSupportedVersion = 1;
        private const int MaxVisualEntries = 16;
        private const int MaxBrothComponents = 64;
        private const float StarterLitresTolerance = 0.001f;

        public int Version { get; private set; } = CurrentVersion;
        public EsNutrientPoolSet SolidNutrition { get; private set; } = new EsNutrientPoolSet();
        public EsBrothMixture Broth { get; private set; } = new EsBrothMixture();
        public ItemStack[] VisualCatalog { get; private set; } = Array.Empty<ItemStack>();
        public bool HasHydrationData { get; private set; }
        public float SolidHydrationMass { get; private set; }
        public float LiquidHydrationMass { get; private set; }
        public bool IsStarterBroth { get; private set; }
        public float StarterMaturityHours { get; private set; }

        public float SolidContentUnits => SolidNutrition?.TotalSolidContentUnits ?? 0f;
        public float LiquidLitres => Broth?.TotalLitres ?? 0f;
        public float TotalHydrationMass => HasHydrationData
            ? FiniteOrZero(SolidHydrationMass + LiquidHydrationMass)
            : 0f;

        public EsNutrientPoolSet TotalNutrition
        {
            get
            {
                EsNutrientPoolSet total = SolidNutrition?.NutritionScaled(1f) ?? new EsNutrientPoolSet();
                EsNutrientPoolSet brothNutrition = Broth?.TotalNutrition ?? new EsNutrientPoolSet();
                for (int i = 0; i < brothNutrition.Pools.Length; i++)
                {
                    total.Add(brothNutrition.Pools[i]);
                }
                return total;
            }
        }

        public EsBowlServingPayload()
        {
        }

        public EsBowlServingPayload(
            EsNutrientPoolSet solidNutrition,
            EsBrothMixture broth,
            ItemStack[] visualCatalog,
            bool isStarterBroth = false,
            float starterMaturityHours = 0f,
            float solidHydrationMass = 0f,
            float liquidHydrationMass = 0f,
            bool hasHydrationData = false)
        {
            SolidNutrition = solidNutrition?.Clone() ?? new EsNutrientPoolSet();
            Broth = broth?.Clone() ?? new EsBrothMixture();
            VisualCatalog = EsStewServingMath.CloneStacks(visualCatalog);
            IsStarterBroth = isStarterBroth;
            StarterMaturityHours = isStarterBroth ? Math.Max(0f, starterMaturityHours) : 0f;
            HasHydrationData = hasHydrationData;
            SolidHydrationMass = hasHydrationData ? FiniteOrZero(solidHydrationMass) : 0f;
            LiquidHydrationMass = hasHydrationData ? FiniteOrZero(liquidHydrationMass) : 0f;
        }

        public EsBowlServingPayload Clone()
        {
            return new EsBowlServingPayload(
                SolidNutrition,
                Broth,
                VisualCatalog,
                IsStarterBroth,
                StarterMaturityHours,
                SolidHydrationMass,
                LiquidHydrationMass,
                HasHydrationData)
            {
                Version = Version
            };
        }

        public EsBowlServingPayload Scaled(float factor)
        {
            factor = Math.Max(0f, factor);
            bool preserveStarter = IsStarterBroth
                && Math.Abs(factor - 1f) <= EsStewData.LiquidEpsilon;
            return new EsBowlServingPayload(
                SolidNutrition?.Scaled(factor),
                Broth?.Scaled(factor),
                EsStewServingMath.ScaleVisualCatalog(VisualCatalog, factor),
                preserveStarter,
                preserveStarter ? StarterMaturityHours : 0f,
                SolidHydrationMass * factor,
                LiquidHydrationMass * factor,
                HasHydrationData)
            {
                Version = Version
            };
        }

        public static EsBowlServingPayload Merge(
            EsBowlServingPayload existing,
            EsBowlServingPayload addition)
        {
            bool hadExisting = existing != null;
            EsBowlServingPayload merged = existing?.Clone() ?? new EsBowlServingPayload();
            if (addition == null) return merged;

            for (int i = 0; i < addition.SolidNutrition.Pools.Length; i++)
            {
                merged.SolidNutrition.Add(addition.SolidNutrition.Pools[i]);
            }
            merged.Broth.Add(addition.Broth);
            merged.VisualCatalog = EsStewServingMath.BlendVisualCatalog(
                merged.VisualCatalog,
                addition.VisualCatalog,
                MaxVisualEntries);
            if (!hadExisting)
            {
                merged.HasHydrationData = addition.HasHydrationData;
                merged.SolidHydrationMass = addition.SolidHydrationMass;
                merged.LiquidHydrationMass = addition.LiquidHydrationMass;
            }
            else
            {
                merged.HasHydrationData = merged.HasHydrationData && addition.HasHydrationData;
                merged.SolidHydrationMass = FiniteOrZero(merged.SolidHydrationMass + addition.SolidHydrationMass);
                merged.LiquidHydrationMass = FiniteOrZero(merged.LiquidHydrationMass + addition.LiquidHydrationMass);
            }
            merged.IsStarterBroth = false;
            merged.StarterMaturityHours = 0f;
            return merged;
        }

        public bool IsStructurallyValid(float maxSolidUnits, float maxLiquidLitres, out string reasonCode)
        {
            reasonCode = "invalid-payload";
            if (Version < MinimumSupportedVersion
                || Version > CurrentVersion
                || SolidNutrition == null
                || Broth == null
                || VisualCatalog == null)
            {
                return false;
            }
            if (!float.IsFinite(SolidContentUnits) || SolidContentUnits < 0f
                || SolidContentUnits > maxSolidUnits + EsStewData.LiquidEpsilon)
            {
                reasonCode = "invalid-solid-capacity";
                return false;
            }
            if (!float.IsFinite(LiquidLitres) || LiquidLitres < 0f
                || LiquidLitres > maxLiquidLitres + EsStewData.LiquidEpsilon)
            {
                reasonCode = "invalid-liquid-capacity";
                return false;
            }
            if (Broth.Components.Count > MaxBrothComponents || VisualCatalog.Length > MaxVisualEntries)
            {
                reasonCode = "payload-too-large";
                return false;
            }
            if (!float.IsFinite(StarterMaturityHours) || StarterMaturityHours < 0f)
            {
                reasonCode = "invalid-starter-maturity";
                return false;
            }
            if (HasHydrationData
                && (!float.IsFinite(SolidHydrationMass) || !float.IsFinite(LiquidHydrationMass)))
            {
                reasonCode = "invalid-hydration";
                return false;
            }
            if (IsStarterBroth
                && (Math.Abs(LiquidLitres - EsStewBalance.StarterBrothLitres) > StarterLitresTolerance
                    || SolidNutrition.HasContents
                    || VisualCatalog.Length > 0))
            {
                reasonCode = "invalid-starter-payload";
                return false;
            }
            if (!IsStarterBroth && StarterMaturityHours > EsStewData.LiquidEpsilon)
            {
                reasonCode = "unexpected-starter-maturity";
                return false;
            }

            for (int i = 0; i < SolidNutrition.Pools.Length; i++)
            {
                if (!IsValidPool(SolidNutrition.Pools[i], true))
                {
                    reasonCode = "invalid-solid-nutrition";
                    return false;
                }
            }
            for (int i = 0; i < Broth.Components.Count; i++)
            {
                EsBrothComponent component = Broth.Components[i];
                if (component == null
                    || !float.IsFinite(component.Litres)
                    || component.Litres < 0f
                    || !IsValidPool(component.NutritionMass, false))
                {
                    reasonCode = "invalid-broth-component";
                    return false;
                }
            }
            for (int i = 0; i < Broth.InfusedNutrition.Pools.Length; i++)
            {
                if (!IsValidPool(Broth.InfusedNutrition.Pools[i], false))
                {
                    reasonCode = "invalid-infused-nutrition";
                    return false;
                }
            }
            for (int i = 0; i < VisualCatalog.Length; i++)
            {
                float weight = EsStewServingMath.GetVisualWeight(VisualCatalog[i]);
                if (!float.IsFinite(weight) || weight < 0f)
                {
                    reasonCode = "invalid-visual-catalog";
                    return false;
                }
            }

            EsNutrientPoolSet total = TotalNutrition;
            for (int i = 0; i < total.Pools.Length; i++)
            {
                EsNutrientPool pool = total.Pools[i];
                if (!IsFiniteNonNegative(pool.Satiety)
                    || !IsFiniteAllowedHealth(pool.Health)
                    || !IsFiniteNonNegative(pool.Intoxication)
                    || !IsFiniteNonNegative(pool.Psychedelic))
                {
                    reasonCode = "invalid-nutrition";
                    return false;
                }
            }

            if (total.TotalSatiety <= EsStewData.LiquidEpsilon
                && total.TotalHealth <= EsStewData.LiquidEpsilon)
            {
                reasonCode = "no-nutrition";
                return false;
            }

            reasonCode = "ok";
            return true;
        }

        public bool NutritionMatches(EsNutrientPoolSet expected)
        {
            if (expected == null) return false;
            EsNutrientPoolSet actual = TotalNutrition;
            for (int i = 0; i < actual.Pools.Length; i++)
            {
                EsNutrientPool left = actual.Pools[i];
                EsNutrientPool right = expected.Get(left.Category);
                if (!NearlyEqual(left.Satiety, right.Satiety)
                    || !NearlyEqual(left.Health, right.Health)
                    || !NearlyEqual(left.Intoxication, right.Intoxication)
                    || !NearlyEqual(left.Psychedelic, right.Psychedelic))
                {
                    return false;
                }
            }
            return true;
        }

        public bool TryApplyNutritionTarget(EsNutrientPoolSet target, out string reasonCode)
        {
            reasonCode = "invalid-spoilage-nutrition";
            if (target == null) return false;

            EsNutrientPoolSet current = TotalNutrition;
            for (int i = 0; i < current.Pools.Length; i++)
            {
                EsNutrientPool source = current.Pools[i];
                EsNutrientPool desired = target.Get(source.Category);
                if (!TryGetReductionFactor(source.Satiety, desired.Satiety, out float satietyFactor)
                    || !TryGetSignedReductionFactor(source.Health, desired.Health, out float healthFactor)
                    || !TryGetReductionFactor(source.Intoxication, desired.Intoxication, out float intoxicationFactor)
                    || !TryGetReductionFactor(source.Psychedelic, desired.Psychedelic, out float psychedelicFactor))
                {
                    return false;
                }

                ScaleCategoryNutrition(
                    source.Category,
                    satietyFactor,
                    healthFactor,
                    intoxicationFactor,
                    psychedelicFactor);
            }

            reasonCode = "ok";
            return true;
        }

        public void WriteToTree(ITreeAttribute tree)
        {
            if (tree == null) return;
            tree.SetInt("version", CurrentVersion);
            tree.SetBool("starterBroth", IsStarterBroth);
            tree.SetFloat("starterMaturityHours", IsStarterBroth ? StarterMaturityHours : 0f);
            tree.SetBool("hasHydrationData", HasHydrationData);
            if (HasHydrationData)
            {
                tree.SetFloat("solidHydrationMass", FiniteOrZero(SolidHydrationMass));
                tree.SetFloat("liquidHydrationMass", FiniteOrZero(LiquidHydrationMass));
            }
            else
            {
                tree.RemoveAttribute("solidHydrationMass");
                tree.RemoveAttribute("liquidHydrationMass");
            }

            TreeAttribute solidTree = new TreeAttribute();
            SolidNutrition.WriteToTree(solidTree);
            tree["solidNutrition"] = solidTree;

            TreeAttribute brothTree = new TreeAttribute();
            Broth.WriteToTree(brothTree);
            tree["broth"] = brothTree;

            TreeAttribute visualsTree = new TreeAttribute();
            EsStewServingMath.WriteServingStacks(visualsTree, VisualCatalog);
            tree["visualCatalog"] = visualsTree;
        }

        public static EsBowlServingPayload ReadFromTree(ITreeAttribute tree, IWorldAccessor world)
        {
            if (tree == null) return null;
            int version = tree.GetInt("version", 0);
            if (version < MinimumSupportedVersion || version > CurrentVersion) return null;
            bool isStarterBroth = version >= 2 && tree.GetBool("starterBroth", false);
            EsBowlServingPayload payload = new EsBowlServingPayload
            {
                Version = version,
                SolidNutrition = EsNutrientPoolSet.ReadFromTree(tree.GetTreeAttribute("solidNutrition")),
                Broth = EsBrothMixture.ReadFromTree(tree.GetTreeAttribute("broth"), world),
                VisualCatalog = EsStewServingMath.DeserializeServingStacks(
                    tree.GetTreeAttribute("visualCatalog"),
                    world),
                IsStarterBroth = isStarterBroth,
                StarterMaturityHours = isStarterBroth
                    ? Math.Max(0f, tree.GetFloat("starterMaturityHours", 0f))
                    : 0f,
                HasHydrationData = version >= 3 && tree.GetBool("hasHydrationData", false),
                SolidHydrationMass = version >= 3
                    ? FiniteOrZero(tree.GetFloat("solidHydrationMass", 0f))
                    : 0f,
                LiquidHydrationMass = version >= 3
                    ? FiniteOrZero(tree.GetFloat("liquidHydrationMass", 0f))
                    : 0f
            };

            if (!payload.HasHydrationData && EsHydrationCompat.Enabled)
            {
                payload.SolidHydrationMass = EsHydrationCompat.CalculateSolidHydration(payload.VisualCatalog);
                payload.LiquidHydrationMass = EsHydrationCompat.CalculateLiquidHydration(payload.Broth);
                payload.HasHydrationData = true;
            }

            return payload;
        }

        private static float FiniteOrZero(float value)
        {
            return float.IsFinite(value) ? value : 0f;
        }

        public static EsBowlServingPayload FromAttributes(ItemStack stack, IWorldAccessor world)
        {
            return ReadFromTree(stack?.Attributes?.GetTreeAttribute(AttributeKey), world);
        }

        public static void SaveToAttributes(ItemStack stack, EsBowlServingPayload payload)
        {
            if (stack == null) return;
            stack.Attributes ??= new TreeAttribute();
            if (payload == null)
            {
                stack.Attributes.RemoveAttribute(AttributeKey);
                return;
            }

            TreeAttribute tree = new TreeAttribute();
            payload.WriteToTree(tree);
            stack.Attributes[AttributeKey] = tree;
        }

        private void ScaleCategoryNutrition(
            EnumFoodCategory category,
            float satietyFactor,
            float healthFactor,
            float intoxicationFactor,
            float psychedelicFactor)
        {
            ScalePool(
                SolidNutrition.Get(category),
                satietyFactor,
                healthFactor,
                intoxicationFactor,
                psychedelicFactor);

            for (int i = 0; i < Broth.Components.Count; i++)
            {
                EsBrothComponent component = Broth.Components[i];
                if (component?.NutritionMass == null
                    || EsNutrientPoolSet.NormalizeCategory(component.NutritionMass.Category) != category)
                {
                    continue;
                }
                ScalePool(
                    component.NutritionMass,
                    satietyFactor,
                    healthFactor,
                    intoxicationFactor,
                    psychedelicFactor);
            }

            ScalePool(
                Broth.InfusedNutrition.Get(category),
                satietyFactor,
                healthFactor,
                intoxicationFactor,
                psychedelicFactor);
        }

        private static void ScalePool(
            EsNutrientPool pool,
            float satietyFactor,
            float healthFactor,
            float intoxicationFactor,
            float psychedelicFactor)
        {
            if (pool == null) return;
            pool.Satiety *= satietyFactor;
            pool.Health *= healthFactor;
            pool.Intoxication *= intoxicationFactor;
            pool.Psychedelic *= psychedelicFactor;
        }

        private static bool TryGetReductionFactor(float current, float target, out float factor)
        {
            factor = 0f;
            if (!IsFiniteNonNegative(current) || !IsFiniteNonNegative(target)) return false;
            float tolerance = NutritionTolerance(current, target);
            if (target > current + tolerance) return false;
            if (current <= EsStewData.LiquidEpsilon)
            {
                return target <= tolerance;
            }

            factor = Math.Max(0f, Math.Min(1f, target / current));
            return true;
        }

        private static bool TryGetSignedReductionFactor(float current, float target, out float factor)
        {
            factor = 0f;
            if (!float.IsFinite(current) || !float.IsFinite(target)) return false;

            float tolerance = NutritionTolerance(current, target);
            if (Math.Abs(current) <= EsStewData.LiquidEpsilon)
            {
                return Math.Abs(target) <= tolerance;
            }

            if (current > 0f && (target < -tolerance || target > current + tolerance))
            {
                return false;
            }
            if (current < 0f && (target > tolerance || target < current - tolerance))
            {
                return false;
            }

            factor = Math.Max(0f, Math.Min(1f, target / current));
            return true;
        }

        private static bool NearlyEqual(float left, float right)
        {
            return float.IsFinite(left)
                && float.IsFinite(right)
                && Math.Abs(left - right) <= NutritionTolerance(left, right);
        }

        private static float NutritionTolerance(float left, float right)
        {
            return Math.Max(0.02f, Math.Max(Math.Abs(left), Math.Abs(right)) * 0.001f);
        }

        private static bool IsFiniteNonNegative(float value)
        {
            return float.IsFinite(value) && value >= -EsStewData.LiquidEpsilon;
        }

        private static bool IsFiniteAllowedHealth(float value)
        {
            return float.IsFinite(value)
                && (value >= -EsStewData.LiquidEpsilon
                    || EsConfig.Current?.AllowPoisonousMushrooms == true);
        }

        private static bool IsValidPool(EsNutrientPool pool, bool allowSolidUnits)
        {
            if (pool == null
                || !IsFiniteNonNegative(pool.Satiety)
                || !IsFiniteAllowedHealth(pool.Health)
                || !IsFiniteNonNegative(pool.Intoxication)
                || !IsFiniteNonNegative(pool.Psychedelic)
                || !float.IsFinite(pool.SolidContentUnits)
                || pool.SolidContentUnits < 0f)
            {
                return false;
            }

            return allowSolidUnits || pool.SolidContentUnits <= EsStewData.LiquidEpsilon;
        }
    }
}
