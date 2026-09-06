using System;
using System.Reflection;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace EternalStew
{
    /// <summary>
    /// Optional bridge to Hydrate Or Diedrate. HoD remains authoritative for
    /// source-stack hydration values; Eternal Stew only conserves those values
    /// while ingredients are mixed, served, and returned to the pot.
    /// </summary>
    internal static class EsHydrationCompat
    {
        private const string HydrateOrDiedrateModId = "hydrateordiedrate";
        private const string HydrationManagerTypeName = "HydrateOrDiedrate.HydrationManager";
        private static readonly string[] LegacyCompatModIds =
        {
            "eternalxhydratecompat",
            "eternalstewhydratecompat"
        };

        private static MethodInfo getHydrationMethod;
        private static ILogger logger;
        private static bool lookupFailureLogged;

        public static bool Enabled { get; private set; }

        public static void Initialize(ICoreAPI api)
        {
            Enabled = false;
            getHydrationMethod = null;
            logger = api?.Logger;
            lookupFailureLogged = false;

            if (api?.ModLoader?.GetMod(HydrateOrDiedrateModId) is not Mod hodMod)
            {
                return;
            }

            if (IsLegacyCompatLoaded(api))
            {
                api.Logger.Warning(
                    "[EternalStew] The external Eternal x Hydrate Compat mod is installed; " +
                    "native HoD integration is disabled to prevent duplicate hydration.");
                return;
            }

            try
            {
                Type hydrationManager = FindHydrationManagerType(hodMod);
                if (hydrationManager == null)
                {
                    api.Logger.Warning("[EternalStew] HoD is installed, but its HydrationManager API was not found.");
                    return;
                }

                getHydrationMethod = hydrationManager.GetMethod(
                    "GetHydration",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(ItemStack) },
                    null);

                MethodInfo registerMethod = null;
                MethodInfo[] publicStaticMethods = hydrationManager.GetMethods(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < publicStaticMethods.Length; i++)
                {
                    MethodInfo candidate = publicStaticMethods[i];
                    if (candidate.Name == "RegisterHydrationEvaluator"
                        && candidate.GetParameters().Length == 2)
                    {
                        registerMethod = candidate;
                        break;
                    }
                }

                if (getHydrationMethod == null || registerMethod == null)
                {
                    api.Logger.Warning("[EternalStew] HoD is installed, but its hydration evaluator API is incompatible.");
                    getHydrationMethod = null;
                    return;
                }

                Type evaluatorType = registerMethod.GetParameters()[1].ParameterType;
                MethodInfo evaluatorMethod = typeof(EsHydrationCompat).GetMethod(
                    nameof(GetNutritionPortionHydration),
                    BindingFlags.NonPublic | BindingFlags.Static);
                Delegate evaluator = Delegate.CreateDelegate(evaluatorType, evaluatorMethod);

                registerMethod.Invoke(null, new object[]
                {
                    new AssetLocation(ItemEternalStewNutritionPortion.ItemCode),
                    evaluator
                });

                Enabled = true;
                api.Logger.Notification("[EternalStew] Native Hydrate Or Diedrate integration enabled.");
            }
            catch (Exception ex)
            {
                getHydrationMethod = null;
                api.Logger.Warning(
                    "[EternalStew] Could not initialize native HoD integration: {0}",
                    Unwrap(ex).Message);
            }
        }

        public static float GetSourceHydration(ItemStack stack)
        {
            if (!Enabled || stack?.Collectible == null || getHydrationMethod == null)
            {
                return 0f;
            }

            try
            {
                object value = getHydrationMethod.Invoke(null, new object[] { stack });
                return value is float hydration && float.IsFinite(hydration) ? hydration : 0f;
            }
            catch (Exception ex)
            {
                if (!lookupFailureLogged)
                {
                    lookupFailureLogged = true;
                    logger?.Warning(
                        "[EternalStew] HoD hydration lookup failed; later failures will be suppressed: {0}",
                        Unwrap(ex).Message);
                }
                return 0f;
            }
        }

        public static float CalculateSolidHydration(ItemStack[] stacks)
        {
            if (!Enabled || stacks == null) return 0f;

            float total = 0f;
            for (int i = 0; i < stacks.Length; i++)
            {
                ItemStack stack = stacks[i];
                if (stack?.Collectible == null) continue;
                float units = Math.Max(0f, EsStewServingMath.GetVisualWeight(stack));
                total += GetSourceHydration(stack) * units;
            }
            return float.IsFinite(total) ? total : 0f;
        }

        public static void AppendPotHydration(StringBuilder dsc, float hydration)
        {
            if (!Enabled || dsc == null) return;

            int rounded = RoundHydration(hydration);
            if (rounded == 0) return;
            dsc.AppendLine(BuildHydrationLine(rounded, false));
        }

        public static void RewriteBowlHydrationLine(
            StringBuilder dsc,
            ItemStack[] contents,
            float servings)
        {
            if (!Enabled || dsc == null || contents == null) return;

            float fullServingHydration = CalculateContentHydration(contents);
            if (Math.Abs(fullServingHydration) <= EsStewData.LiquidEpsilon) return;

            // Eternal Stew content hydration is per serving. HoD assumes the
            // content value covers the whole container and divides it when the
            // bowl holds multiple servings. Its consumption patch uses the
            // per-serving value directly and is already correct.
            string hodLine = Lang.Get(
                "hydrateordiedrate:blockmeal-hydration",
                fullServingHydration);
            RemoveExactLine(dsc, hodLine);

            if (servings > 1f)
            {
                string dividedHodLine = Lang.Get(
                    "hydrateordiedrate:blockmeal-hydration",
                    fullServingHydration / servings);
                RemoveExactLine(dsc, dividedHodLine);
            }

            float remainingHydration = fullServingHydration
                * Math.Min(1f, Math.Max(0f, servings));
            int rounded = RoundHydration(remainingHydration);
            if (rounded != 0)
            {
                dsc.AppendLine(BuildHydrationLine(rounded, true));
            }
        }

        public static float CalculateContentHydration(ItemStack[] contents)
        {
            if (!Enabled || contents == null) return 0f;

            float total = 0f;
            for (int i = 0; i < contents.Length; i++)
            {
                total += GetSourceHydration(contents[i]);
            }
            return float.IsFinite(total) ? total : 0f;
        }

        public static float CalculateLiquidHydration(EsBrothMixture broth)
        {
            if (!Enabled || broth == null) return 0f;

            float total = 0f;
            for (int i = 0; i < broth.Components.Count; i++)
            {
                EsBrothComponent component = broth.Components[i];
                if (component?.SourceStack == null) continue;
                total += GetSourceHydration(component.SourceStack) * Math.Max(0f, component.Litres);
            }
            return float.IsFinite(total) ? total : 0f;
        }

        private static float GetNutritionPortionHydration(ItemStack stack)
        {
            return ItemEternalStewNutritionPortion.GetHydration(stack);
        }

        private static bool IsLegacyCompatLoaded(ICoreAPI api)
        {
            for (int i = 0; i < LegacyCompatModIds.Length; i++)
            {
                if (api?.ModLoader?.GetMod(LegacyCompatModIds[i]) != null)
                {
                    return true;
                }
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                string name = assemblies[i].GetName().Name;
                if (string.Equals(name, "eternalxhydratecompat", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static int RoundHydration(float hydration)
        {
            if (!float.IsFinite(hydration)) return 0;
            double rounded = Math.Round(hydration, MidpointRounding.AwayFromZero);
            if (rounded > int.MaxValue) return int.MaxValue;
            if (rounded < int.MinValue) return int.MinValue;
            return (int)rounded;
        }

        private static string BuildHydrationLine(int hydration, bool includeBullet)
        {
            string label = Lang.Get("hydrateordiedrate:characterextradialogs-hydration");
            string value = Lang.Get("hydrateordiedrate:hydrateordiedrate-hyd", hydration);
            return $"{(includeBullet ? "- " : string.Empty)}{label}: {value}.";
        }

        private static void RemoveExactLine(StringBuilder dsc, string line)
        {
            if (string.IsNullOrEmpty(line)) return;

            int start = dsc.ToString().IndexOf(line, StringComparison.Ordinal);
            if (start < 0) return;

            int length = line.Length;
            if (start + length < dsc.Length && dsc[start + length] == '\r') length++;
            if (start + length < dsc.Length && dsc[start + length] == '\n') length++;
            dsc.Remove(start, length);
        }

        private static Type FindHydrationManagerType(Mod hodMod)
        {
            if (hodMod?.Systems != null)
            {
                foreach (ModSystem system in hodMod.Systems)
                {
                    Type found = system?.GetType().Assembly.GetType(HydrationManagerTypeName, false);
                    if (found != null) return found;
                }
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type found = assemblies[i].GetType(HydrationManagerTypeName, false);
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
