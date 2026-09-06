using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EternalStew
{
    public enum EsStewState
    {
        Empty,
        Raw,
        Simmering,
        Cooked,
        KeptWarm,
        Cooling
    }

    /// <summary>
    /// Serializable stew payload that can live on ItemStack attributes or block entity trees.
    /// </summary>
    public class EsStewData
    {
        public const string AttributeKey = "esStew";
        private const int CurrentSchemaVersion = 5;
        private const string NutrientPoolsKey = "nutrientPools";
        private const string VisualIngredientsKey = "visualIngredients";
        private const string BrothMixtureKey = "brothMixture";
        private const string HasHydrationDataKey = "hasHydrationData";
        private const string SolidHydrationMassKey = "solidHydrationMass";
        private const string LiquidHydrationMassKey = "liquidHydrationMass";
        private const string LegacyServingContentsKey = "servingContents";
        private const string PortionKey = "es_portion";

        public const float LiquidEpsilon = 0.0001f;

        public string StewCode { get; set; } = "eternalstew.basic";
        public EsNutrientPoolSet NutrientPools { get; set; } = new EsNutrientPoolSet();
        public ItemStack[] VisualIngredients { get; set; } = Array.Empty<ItemStack>();
        public EsBrothMixture BrothMixture { get; set; } = new EsBrothMixture();
        public bool HasHydrationData { get; set; }
        public float SolidHydrationMass { get; set; }
        public float LiquidHydrationMass { get; set; }
        public float SimmerTimeSeconds { get; set; }
        public float RequiredSimmerTimeSeconds { get; set; } = 10f;
        public float WarmAgeHours { get; set; }
        public float CoolingHours { get; set; }
        public float BurnTimeSeconds { get; set; }
        public float CurrentTempF { get; set; }
        public float TargetTempF { get; set; }
        public bool IsHot { get; set; }
        public bool IsLit { get; set; }
        public bool HasBaseLiquid { get; set; }
        public bool IsRotten { get; set; }
        public EsStewState State { get; set; } = EsStewState.Empty;
        public bool HasCookedOnce { get; set; }
        public float CoolingPerishHoursAccum { get; set; }

        public bool HasServings => TotalSolidContentUnits > LiquidEpsilon;
        public float BaseLiquidLitres => Math.Max(0f, BrothMixture?.TotalLitres ?? 0f);
        public float SolidSatietyMass => Math.Max(0f, NutrientPools?.TotalSatiety ?? 0f);
        public float LiquidSatietyMass => Math.Max(0f, BrothMixture?.TotalNutrition.TotalSatiety ?? 0f);
        public bool HasNutritiousBroth => BaseLiquidLitres > LiquidEpsilon && LiquidSatietyMass > LiquidEpsilon;
        public bool HasBowlNutrition => HasServings || HasNutritiousBroth;
        public bool HasCookedContents => HasServings || (HasCookedOnce && HasNutritiousBroth);
        public float TotalSatietyMass => SolidSatietyMass + LiquidSatietyMass;
        public float TotalHealthMass => (NutrientPools?.TotalHealth ?? 0f)
            + (BrothMixture?.TotalNutrition.TotalHealth ?? 0f);
        public float TotalSolidContentUnits => Math.Max(0f, NutrientPools?.TotalSolidContentUnits ?? 0f);
        public float TotalIngredientUnits => TotalSolidContentUnits;
        public float TotalHydrationMass => HasHydrationData
            ? FiniteOrZero(SolidHydrationMass + LiquidHydrationMass)
            : 0f;
        public bool IsCooking => State == EsStewState.Simmering;
        public bool IsKeptWarm => State == EsStewState.KeptWarm;
        public bool IsCooling => State == EsStewState.Cooling;

        public EsStewData Clone()
        {
            return new EsStewData
            {
                StewCode = StewCode,
                NutrientPools = NutrientPools?.Clone() ?? new EsNutrientPoolSet(),
                VisualIngredients = EsStewServingMath.CloneStacks(VisualIngredients),
                BrothMixture = BrothMixture?.Clone() ?? new EsBrothMixture(),
                HasHydrationData = HasHydrationData,
                SolidHydrationMass = SolidHydrationMass,
                LiquidHydrationMass = LiquidHydrationMass,
                SimmerTimeSeconds = SimmerTimeSeconds,
                RequiredSimmerTimeSeconds = RequiredSimmerTimeSeconds,
                WarmAgeHours = WarmAgeHours,
                CoolingHours = CoolingHours,
                BurnTimeSeconds = BurnTimeSeconds,
                CurrentTempF = CurrentTempF,
                TargetTempF = TargetTempF,
                IsHot = IsHot,
                IsLit = IsLit,
                HasBaseLiquid = HasBaseLiquid,
                IsRotten = IsRotten,
                State = State,
                HasCookedOnce = HasCookedOnce,
                CoolingPerishHoursAccum = CoolingPerishHoursAccum
            };
        }

        public void Reset()
        {
            StewCode = "eternalstew.basic";
            NutrientPools = new EsNutrientPoolSet();
            VisualIngredients = Array.Empty<ItemStack>();
            BrothMixture = new EsBrothMixture();
            HasHydrationData = false;
            SolidHydrationMass = 0f;
            LiquidHydrationMass = 0f;
            SimmerTimeSeconds = 0f;
            RequiredSimmerTimeSeconds = 10f;
            WarmAgeHours = 0f;
            CoolingHours = 0f;
            BurnTimeSeconds = 0f;
            CurrentTempF = 0f;
            TargetTempF = 0f;
            IsHot = false;
            IsLit = false;
            HasBaseLiquid = false;
            IsRotten = false;
            State = EsStewState.Empty;
            HasCookedOnce = false;
            CoolingPerishHoursAccum = 0f;
        }

        public static EsStewData FromItem(ItemStack stack, ICoreAPI api)
        {
            EsStewData data = new EsStewData();
            if (stack == null)
            {
                return data;
            }

            ITreeAttribute attr = stack.Attributes.GetTreeAttribute(AttributeKey);
            TreeAttribute tree = attr as TreeAttribute ?? new TreeAttribute();
            if (stack.Attributes.GetTreeAttribute(AttributeKey) == null)
            {
                stack.Attributes[AttributeKey] = tree;
            }

            data.ReadFromTree(tree, api?.World);
            return data;
        }

        public void SaveToItem(ItemStack stack)
        {
            if (stack == null) return;
            TreeAttribute tree = stack.Attributes.GetTreeAttribute(AttributeKey) as TreeAttribute ?? new TreeAttribute();
            WriteToTree(tree);
            stack.Attributes[AttributeKey] = tree;
        }

        public void ReadFromTree(ITreeAttribute tree, IWorldAccessor world)
        {
            if (tree == null)
            {
                Reset();
                return;
            }

            int schemaVersion = tree.GetInt("schemaVersion", 0);
            StewCode = tree.GetString("stewCode", StewCode);
            float legacyBaseLiquidLitres = Math.Max(0f, tree.GetFloat("baseLiquidLitres2", 0f));
            SimmerTimeSeconds = tree.GetFloat("simmerTime", SimmerTimeSeconds);
            RequiredSimmerTimeSeconds = tree.GetFloat("requiredSimmerTime", RequiredSimmerTimeSeconds);
            WarmAgeHours = tree.GetFloat("warmAgeHours2", WarmAgeHours);
            CoolingHours = tree.GetFloat("coolingHours2", CoolingHours);
            BurnTimeSeconds = tree.GetFloat("burnTimeRemaining2", tree.GetFloat("burnTimeRemaining", BurnTimeSeconds));
            CurrentTempF = tree.GetFloat("currentTemp2", CurrentTempF);
            TargetTempF = tree.GetFloat("targetTemp2", TargetTempF);
            IsHot = tree.GetBool("isHot2", tree.GetBool("isHot", IsHot));
            IsLit = tree.GetBool("isLit2", IsLit);
            HasBaseLiquid = tree.GetBool("hasBaseLiquid2", HasBaseLiquid);
            IsRotten = tree.GetBool("isRotten2", IsRotten);
            State = (EsStewState)GameMath.Clamp(tree.GetInt("state2", (int)State), 0, (int)EsStewState.Cooling);
            HasCookedOnce = tree.GetBool("hasCookedOnce", HasCookedOnce);
            CoolingPerishHoursAccum = tree.GetFloat("coolingPerishAccum", CoolingPerishHoursAccum);
            HasHydrationData = tree.GetBool(HasHydrationDataKey, false);
            SolidHydrationMass = FiniteOrZero(tree.GetFloat(SolidHydrationMassKey, 0f));
            LiquidHydrationMass = FiniteOrZero(tree.GetFloat(LiquidHydrationMassKey, 0f));

            ITreeAttribute brothTree = tree.GetTreeAttribute(BrothMixtureKey);
            BrothMixture = brothTree != null
                ? EsBrothMixture.ReadFromTree(brothTree, world)
                : EsBrothMixture.FromLegacyWater(world, legacyBaseLiquidLitres);

            ITreeAttribute poolsTree = tree.GetTreeAttribute(NutrientPoolsKey);
            if (poolsTree != null)
            {
                NutrientPools = EsNutrientPoolSet.ReadFromTree(poolsTree);
                VisualIngredients = EsStewServingMath.DeserializeServingStacks(tree.GetTreeAttribute(VisualIngredientsKey), world);
            }
            else
            {
                int legacyServings = tree.GetInt("servingsRemaining2", tree.GetInt("servingsRemaining", 0));
                float legacyPartialServing = tree.GetFloat("partialServingAccum2", 0f);
                float legacySatiety = Math.Max(0f, tree.GetFloat("totalSatietyMass", 0f));
                float legacyHealth = tree.GetFloat("totalHealthMass", 0f);
                ItemStack[] legacyContents = EsStewServingMath.DeserializeServingStacks(
                    tree.GetTreeAttribute(LegacyServingContentsKey), world);
                MigrateLegacyNutrition(world, legacyContents, legacyServings, legacyPartialServing, legacySatiety, legacyHealth);
            }

            if (!HasBaseLiquid && BaseLiquidLitres > LiquidEpsilon)
            {
                HasBaseLiquid = true;
            }

            NutrientPools ??= new EsNutrientPoolSet();
            VisualIngredients ??= Array.Empty<ItemStack>();
            BrothMixture ??= new EsBrothMixture();

            if ((!HasHydrationData || schemaVersion < CurrentSchemaVersion)
                && EsHydrationCompat.Enabled)
            {
                SolidHydrationMass = EsHydrationCompat.CalculateSolidHydration(VisualIngredients);
                LiquidHydrationMass = EsHydrationCompat.CalculateLiquidHydration(BrothMixture);
                HasHydrationData = true;
            }
        }

        public void WriteToTree(ITreeAttribute tree)
        {
            if (tree == null) return;

            tree.SetInt("schemaVersion", CurrentSchemaVersion);
            tree.SetString("stewCode", StewCode ?? string.Empty);
            tree.SetFloat("baseLiquidLitres2", BaseLiquidLitres);
            tree.SetFloat("simmerTime", SimmerTimeSeconds);
            tree.SetFloat("requiredSimmerTime", RequiredSimmerTimeSeconds);
            tree.SetFloat("warmAgeHours2", WarmAgeHours);
            tree.SetFloat("coolingHours2", CoolingHours);
            tree.SetFloat("burnTimeRemaining2", BurnTimeSeconds);
            tree.SetFloat("currentTemp2", CurrentTempF);
            tree.SetFloat("targetTemp2", TargetTempF);
            tree.SetBool("isHot2", IsHot);
            tree.SetBool("isLit2", IsLit);
            tree.SetBool("hasBaseLiquid2", HasBaseLiquid || BaseLiquidLitres > LiquidEpsilon);
            tree.SetBool("isRotten2", IsRotten);
            tree.SetInt("state2", (int)State);
            tree.SetBool("hasCookedOnce", HasCookedOnce);
            tree.SetFloat("coolingPerishAccum", CoolingPerishHoursAccum);
            tree.SetBool(HasHydrationDataKey, HasHydrationData);
            if (HasHydrationData)
            {
                tree.SetFloat(SolidHydrationMassKey, FiniteOrZero(SolidHydrationMass));
                tree.SetFloat(LiquidHydrationMassKey, FiniteOrZero(LiquidHydrationMass));
            }
            else
            {
                tree.RemoveAttribute(SolidHydrationMassKey);
                tree.RemoveAttribute(LiquidHydrationMassKey);
            }

            TreeAttribute poolsTree = new TreeAttribute();
            (NutrientPools ?? new EsNutrientPoolSet()).WriteToTree(poolsTree);
            tree[NutrientPoolsKey] = poolsTree;

            TreeAttribute visualsTree = new TreeAttribute();
            EsStewServingMath.WriteServingStacks(visualsTree, VisualIngredients);
            tree[VisualIngredientsKey] = visualsTree;

            TreeAttribute brothTree = new TreeAttribute();
            (BrothMixture ?? new EsBrothMixture()).WriteToTree(brothTree);
            tree[BrothMixtureKey] = brothTree;

            tree.RemoveAttribute("servingsRemaining");
            tree.RemoveAttribute("servingsRemaining2");
            tree.RemoveAttribute("totalSatietyMass");
            tree.RemoveAttribute("totalHealthMass");
            tree.RemoveAttribute("partialServingAccum2");
            tree.RemoveAttribute("partialSatietyMass2");
            tree.RemoveAttribute("partialHealthMass2");
            tree.RemoveAttribute(LegacyServingContentsKey);
        }

        public void ApplyBowlAllocation(EsNutrientPoolSet allocation, float brothLitres)
        {
            if (allocation == null) return;
            NutrientPools ??= new EsNutrientPoolSet();
            BrothMixture ??= new EsBrothMixture();
            EsStewState previousState = State;
            float unitsBefore = TotalSolidContentUnits;
            float liquidLitresBefore = BaseLiquidLitres;
            NutrientPools.Subtract(allocation);
            ScaleVisualsToRemainingUnits(unitsBefore);

            if (HasHydrationData)
            {
                float solidFraction = unitsBefore > LiquidEpsilon
                    ? Math.Min(1f, Math.Max(0f, allocation.TotalSolidContentUnits / unitsBefore))
                    : 0f;
                float liquidFraction = liquidLitresBefore > LiquidEpsilon
                    ? Math.Min(1f, Math.Max(0f, brothLitres / liquidLitresBefore))
                    : 0f;
                SolidHydrationMass = FiniteOrZero(SolidHydrationMass * (1f - solidFraction));
                LiquidHydrationMass = FiniteOrZero(LiquidHydrationMass * (1f - liquidFraction));
            }

            BrothMixture.RemoveLitres(Math.Max(0f, brothLitres));

            if (!HasServings)
            {
                NutrientPools = new EsNutrientPoolSet();
                VisualIngredients = Array.Empty<ItemStack>();
                SolidHydrationMass = 0f;
                if (HasCookedOnce && HasNutritiousBroth)
                {
                    State = previousState == EsStewState.Cooling || !IsHot
                        ? EsStewState.Cooling
                        : EsStewState.KeptWarm;
                }
                else
                {
                    State = BaseLiquidLitres > LiquidEpsilon ? EsStewState.Raw : EsStewState.Empty;
                }
                HasBaseLiquid = BaseLiquidLitres > LiquidEpsilon;
                // Only reset stew age once the pot actually goes cold/empty
                bool becameCold = !IsHot && (BaseLiquidLitres <= LiquidEpsilon || State == EsStewState.Empty);
                if (becameCold)
                {
                    WarmAgeHours = 0f;
                    CoolingHours = 0f;
                }
            }
            else
            {
                HasBaseLiquid = BaseLiquidLitres > LiquidEpsilon || HasServings;
            }

            if (BaseLiquidLitres <= LiquidEpsilon)
            {
                LiquidHydrationMass = 0f;
            }
        }

        public void AddSolidContribution(EsNutrientPoolSet contribution)
        {
            if (contribution == null || !contribution.HasContents) return;

            NutrientPools ??= new EsNutrientPoolSet();
            BrothMixture ??= new EsBrothMixture();
            float infusionFraction = BaseLiquidLitres > LiquidEpsilon
                ? EsStewBalance.SolidNutritionInfusionFraction
                : 0f;

            EsNutrientPoolSet retained = contribution.Clone();
            retained.ScaleNutrition(1f - infusionFraction);
            for (int i = 0; i < retained.Pools.Length; i++)
            {
                NutrientPools.Add(retained.Pools[i]);
            }

            if (infusionFraction > 0f)
            {
                BrothMixture.AddInfusedNutrition(contribution.NutritionScaled(infusionFraction));
            }
        }

        public void AddHydrationContribution(float solidHydration, float liquidHydration)
        {
            HasHydrationData = true;
            SolidHydrationMass = FiniteOrZero(SolidHydrationMass + FiniteOrZero(solidHydration));
            LiquidHydrationMass = FiniteOrZero(LiquidHydrationMass + FiniteOrZero(liquidHydration));
        }

        public void InvalidateHydrationData()
        {
            HasHydrationData = false;
            SolidHydrationMass = 0f;
            LiquidHydrationMass = 0f;
        }

        public float PreviewSolidHydration(float solidContentUnits)
        {
            float availableUnits = TotalSolidContentUnits;
            if (!HasHydrationData || availableUnits <= LiquidEpsilon) return 0f;
            float fraction = Math.Min(1f, Math.Max(0f, solidContentUnits / availableUnits));
            return FiniteOrZero(SolidHydrationMass * fraction);
        }

        public float PreviewLiquidHydration(float liquidLitres)
        {
            float availableLitres = BaseLiquidLitres;
            if (!HasHydrationData || availableLitres <= LiquidEpsilon) return 0f;
            float fraction = Math.Min(1f, Math.Max(0f, liquidLitres / availableLitres));
            return FiniteOrZero(LiquidHydrationMass * fraction);
        }

        public bool ApplyPerishedSolidContentUnits(float solidContentUnits)
        {
            float availableUnits = TotalSolidContentUnits;
            if (solidContentUnits <= 0f || availableUnits <= LiquidEpsilon) return false;

            EsStewState previousState = State;
            float fraction = Math.Min(1f, solidContentUnits / availableUnits);
            NutrientPools.RemoveFraction(fraction);
            if (HasHydrationData)
            {
                SolidHydrationMass = FiniteOrZero(SolidHydrationMass * (1f - fraction));
            }
            ScaleVisualsToRemainingUnits(availableUnits);
            if (!HasServings)
            {
                NutrientPools = new EsNutrientPoolSet();
                VisualIngredients = Array.Empty<ItemStack>();
                SolidHydrationMass = 0f;
                if (HasCookedOnce && HasNutritiousBroth)
                {
                    State = previousState == EsStewState.Cooling || !IsHot
                        ? EsStewState.Cooling
                        : EsStewState.KeptWarm;
                }
                else
                {
                    State = BaseLiquidLitres > LiquidEpsilon ? EsStewState.Raw : EsStewState.Empty;
                }
                HasBaseLiquid = BaseLiquidLitres > LiquidEpsilon;
            }
            return true;
        }

        private static float FiniteOrZero(float value)
        {
            return float.IsFinite(value) ? value : 0f;
        }

        public bool ApplyCoolingPerish(float hours, float hoursPerServing)
        {
            if (hours <= 0f || hoursPerServing <= 1E-6f || !HasServings)
            {
                return false;
            }

            CoolingPerishHoursAccum += hours;
            int servingsLost = (int)(CoolingPerishHoursAccum / hoursPerServing);
            if (servingsLost <= 0)
            {
                return false;
            }

            CoolingPerishHoursAccum -= servingsLost * hoursPerServing;
            bool changed = ApplyPerishedSolidContentUnits(servingsLost * EsStewBalance.CoolingLossSolidContentUnits);
            if (changed)
            {
                IsRotten = true;
            }

            return changed;
        }

        public void ResetPerishAccumulator()
        {
            CoolingPerishHoursAccum = 0f;
        }

        private void ScaleVisualsToRemainingUnits(float unitsBefore)
        {
            if (unitsBefore <= LiquidEpsilon || VisualIngredients == null || VisualIngredients.Length == 0) return;
            float remainingFraction = Math.Max(0f, Math.Min(1f, TotalSolidContentUnits / unitsBefore));
            VisualIngredients = EsStewServingMath.ScaleVisualCatalog(VisualIngredients, remainingFraction);
        }

        private void MigrateLegacyNutrition(
            IWorldAccessor world,
            ItemStack[] legacyContents,
            int legacyServings,
            float legacyPartialServing,
            float legacySatiety,
            float legacyHealth)
        {
            NutrientPools = new EsNutrientPoolSet();
            float equivalentServings = Math.Max(0f, legacyServings - Math.Max(0f, legacyPartialServing));
            float fallbackUnits = equivalentServings * EsStewBalance.LegacyIngredientUnitsPerServing;

            if (world != null && legacyContents != null)
            {
                for (int i = 0; i < legacyContents.Length; i++)
                {
                    ItemStack stack = legacyContents[i];
                    if (stack == null || stack.Collectible == null) continue;

                    ItemStack probe = stack.Clone();
                    probe.StackSize = 1;
                    FoodNutritionProperties props = BlockMeal.GetIngredientStackNutritionProperties(world, probe, null);
                    if (props == null) continue;

                    float perServingUnits = Math.Max(0f, EsStewServingMath.GetLegacyPortion(stack));
                    float units = perServingUnits * equivalentServings;
                    if (units <= LiquidEpsilon) continue;
                    NutrientPools.Add(props, units);
                }
            }

            if (!NutrientPools.HasContents && (legacySatiety > LiquidEpsilon || Math.Abs(legacyHealth) > LiquidEpsilon || fallbackUnits > LiquidEpsilon))
            {
                EsNutrientPool unknown = NutrientPools.Get(EnumFoodCategory.Unknown);
                unknown.Satiety = legacySatiety;
                unknown.Health = legacyHealth;
                unknown.SolidContentUnits = fallbackUnits;
            }
            else
            {
                ScaleLegacyTotal(pool => pool.Satiety, (pool, value) => pool.Satiety = value, legacySatiety);
                ScaleLegacyTotal(pool => pool.Health, (pool, value) => pool.Health = value, legacyHealth);
            }

            VisualIngredients = EsStewServingMath.CreateVisualCatalogFromLegacy(legacyContents, Math.Max(1f, equivalentServings));
        }

        private void ScaleLegacyTotal(System.Func<EsNutrientPool, float> getter, System.Action<EsNutrientPool, float> setter, float target)
        {
            float current = 0f;
            for (int i = 0; i < NutrientPools.Pools.Length; i++) current += getter(NutrientPools.Pools[i]);
            if (Math.Abs(current) <= LiquidEpsilon)
            {
                setter(NutrientPools.Get(EnumFoodCategory.Unknown), target);
                return;
            }

            float factor = target / current;
            for (int i = 0; i < NutrientPools.Pools.Length; i++)
            {
                EsNutrientPool pool = NutrientPools.Pools[i];
                setter(pool, getter(pool) * factor);
            }
        }
    }

    public static class EsStewServingMath
    {
        private const string PortionKey = "es_portion";
        private const string VisualWeightKey = "es_visualWeight";

        public static ItemStack[] CloneStacks(ItemStack[] stacks)
        {
            if (stacks == null || stacks.Length == 0) return Array.Empty<ItemStack>();
            ItemStack[] clone = new ItemStack[stacks.Length];
            for (int i = 0; i < stacks.Length; i++)
            {
                clone[i] = stacks[i]?.Clone();
                StripSpoilageMetadata(clone[i]);
            }
            return clone;
        }

        public static ItemStack[] BlendVisualCatalog(ItemStack[] existing, IEnumerable<ItemStack> additions, int maxStacks = 16)
        {
            Dictionary<string, ItemStack> templates = new Dictionary<string, ItemStack>(StringComparer.Ordinal);
            Dictionary<string, float> weights = new Dictionary<string, float>(StringComparer.Ordinal);

            void Accumulate(IEnumerable<ItemStack> stacks, bool useStackSize)
            {
                if (stacks == null) return;
                foreach (ItemStack stack in stacks)
                {
                    if (stack == null || stack.Collectible == null || stack.StackSize <= 0) continue;
                    string key = GetServingStackKey(stack);
                    bool hasExplicitWeight = stack.Attributes?.HasAttribute(VisualWeightKey) == true;
                    float weight = useStackSize && !hasExplicitWeight
                        ? stack.StackSize
                        : GetVisualWeight(stack);
                    if (weight <= EsStewData.LiquidEpsilon) continue;

                    weights[key] = weights.TryGetValue(key, out float current) ? current + weight : weight;
                    if (!templates.ContainsKey(key))
                    {
                        ItemStack clone = stack.Clone();
                        StripSpoilageMetadata(clone);
                        clone.StackSize = 1;
                        templates[key] = clone;
                    }
                }
            }

            Accumulate(existing, false);
            Accumulate(additions, true);

            return weights
                .OrderByDescending(entry => entry.Value)
                .Take(Math.Max(1, maxStacks))
                .Select(entry =>
                {
                    ItemStack clone = templates[entry.Key].Clone();
                    SetVisualWeight(clone, entry.Value);
                    clone.StackSize = 1;
                    return clone;
                })
                .ToArray();
        }

        public static ItemStack[] CreateVisualCatalogFromLegacy(ItemStack[] legacyContents, float servingMultiplier)
        {
            if (legacyContents == null || legacyContents.Length == 0) return Array.Empty<ItemStack>();
            List<ItemStack> converted = new List<ItemStack>();
            for (int i = 0; i < legacyContents.Length; i++)
            {
                ItemStack source = legacyContents[i];
                if (source == null || source.Collectible == null) continue;
                ItemStack clone = source.Clone();
                StripSpoilageMetadata(clone);
                float weight = Math.Max(0.05f, GetLegacyPortion(source) * Math.Max(0f, servingMultiplier));
                clone.Attributes?.RemoveAttribute(PortionKey);
                clone.StackSize = 1;
                SetVisualWeight(clone, weight);
                converted.Add(clone);
            }
            return BlendVisualCatalog(converted.ToArray(), null, 16);
        }

        public static ItemStack[] SelectVisualIngredients(IWorldAccessor world, ItemStack[] catalog, int maxStacks = 4)
        {
            if (catalog == null || catalog.Length == 0 || maxStacks <= 0) return Array.Empty<ItemStack>();
            List<ItemStack> candidates = catalog.Where(stack => stack != null && stack.Collectible != null).Select(stack => stack.Clone()).ToList();
            List<ItemStack> selected = new List<ItemStack>();

            while (candidates.Count > 0 && selected.Count < maxStacks)
            {
                float totalWeight = candidates.Sum(stack => Math.Max(0.001f, GetVisualWeight(stack)));
                double roll = (world?.Rand.NextDouble() ?? 0d) * totalWeight;
                int chosen = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    roll -= Math.Max(0.001f, GetVisualWeight(candidates[i]));
                    if (roll <= 0d)
                    {
                        chosen = i;
                        break;
                    }
                }

                selected.Add(candidates[chosen]);
                candidates.RemoveAt(chosen);
            }

            return selected.ToArray();
        }

        public static ItemStack[] ScaleVisualCatalog(ItemStack[] catalog, float factor)
        {
            if (catalog == null || catalog.Length == 0 || factor <= EsStewData.LiquidEpsilon)
            {
                return Array.Empty<ItemStack>();
            }

            List<ItemStack> scaled = new List<ItemStack>();
            for (int i = 0; i < catalog.Length; i++)
            {
                ItemStack source = catalog[i];
                if (source == null) continue;
                float weight = GetVisualWeight(source) * factor;
                if (weight <= EsStewData.LiquidEpsilon) continue;
                ItemStack clone = source.Clone();
                SetVisualWeight(clone, weight);
                clone.StackSize = 1;
                scaled.Add(clone);
            }
            return scaled.ToArray();
        }

        public static float GetVisualWeight(ItemStack stack)
        {
            if (stack?.Attributes == null) return Math.Max(0f, stack?.StackSize ?? 0);
            return stack.Attributes.GetFloat(VisualWeightKey, Math.Max(0f, stack.StackSize));
        }

        public static void SetVisualWeight(ItemStack stack, float weight)
        {
            if (stack == null) return;
            stack.Attributes ??= new TreeAttribute();
            stack.Attributes.SetFloat(VisualWeightKey, Math.Max(0f, weight));
        }

        public static float GetLegacyPortion(ItemStack stack)
        {
            if (stack == null) return 0f;
            return stack.Attributes?.GetFloat(PortionKey, stack.StackSize) ?? stack.StackSize;
        }

        public static void StripSpoilageMetadata(ItemStack stack)
        {
            if (stack?.Attributes == null) return;
            // Drop any existing spoilage timers so cooked stew portions won't inherit near-rot states.
            stack.Attributes.RemoveAttribute("transitionstate");
        }

        public static void StripSpoilageMetadata(ItemStack[] stacks)
        {
            if (stacks == null) return;
            for (int i = 0; i < stacks.Length; i++)
            {
                StripSpoilageMetadata(stacks[i]);
            }
        }

        public static ItemStack[] DeserializeServingStacks(ITreeAttribute tree, IWorldAccessor world)
        {
            if (tree == null) return Array.Empty<ItemStack>();
            int len = tree.GetInt("len", 0);
            if (len <= 0) return Array.Empty<ItemStack>();

            ItemStack[] stacks = new ItemStack[len];
            for (int i = 0; i < len; i++)
            {
                TreeAttribute entry = tree[$"item{i}"] as TreeAttribute;
                ItemStack stack = entry?.GetItemstack("stack");
                stack?.ResolveBlockOrItem(world);
                StripSpoilageMetadata(stack);
                stacks[i] = stack;
            }

            return stacks;
        }

        public static void WriteServingStacks(TreeAttribute intoTree, ItemStack[] stacks)
        {
            if (intoTree == null) return;
            int len = stacks?.Length ?? 0;
            intoTree.SetInt("len", len);
            for (int i = 0; i < len; i++)
            {
                TreeAttribute entry = new TreeAttribute();
                entry.SetItemstack("stack", stacks[i]);
                intoTree[$"item{i}"] = entry;
            }
        }

        public static string GetServingStackKey(ItemStack stack)
        {
            if (stack == null) return string.Empty;

            string code = stack.Collectible?.Code?.ToString() ?? stack.Block?.Code?.ToString() ?? string.Empty;
            string attrsJson = string.Empty;

            if (stack.Attributes is TreeAttribute attrTree)
            {
                TreeAttribute cloneAttr = attrTree.Clone() as TreeAttribute ?? new TreeAttribute();
                cloneAttr.RemoveAttribute(PortionKey);
                cloneAttr.RemoveAttribute(VisualWeightKey);
                cloneAttr.RemoveAttribute(EsStewBalance.IngredientBroadCategoryKey);
                cloneAttr.RemoveAttribute(EsStewBalance.IngredientVisualTokenKey);
                attrsJson = cloneAttr.ToJsonToken()?.ToString() ?? string.Empty;
            }
            else if (stack.Attributes != null)
            {
                attrsJson = stack.Attributes.ToJsonToken()?.ToString() ?? string.Empty;
            }

            return $"{code}|{attrsJson}";
        }

    }
}
