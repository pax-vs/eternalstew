using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace EternalStew
{
    public class BlockMealStewBonus : BlockMeal
    {
        private EsMealMeshBuilder mealMeshBuilder;
        private const string WarmBonusAttrKey = "esWarmBonusC";
        private const string HungerRateBonusAttrKey = "esHungerRateBonus";
        private const string HungerRateDurationAttrKey = "esHungerRateDurationSec";
        private const string HungerRateStatKey = "hungerrate";
        private const string HungerRateModKey = "eternalstew";
        private const string WarmHudBonusAttrKey = "esStewWarmBonusC";
        private const string WarmHudExpiryAttrKey = "esStewWarmExpiryMs";
        private const string HungerHudBonusAttrKey = "esStewHungerRateBonus";
        private const string HungerHudExpiryAttrKey = "esStewHungerRateExpiryMs";
        private const int WarmHudDurationSec = 30;
        private const float MaxBodyTemperatureC = 45f;
        private const float MinimumEffectiveHungerRate = 0.1f;

        internal static void ClearActiveAgeBonuses(EntityPlayer entity)
        {
            entity?.Stats?.Remove(HungerRateStatKey, HungerRateModKey);
            entity?.WatchedAttributes?.RemoveAttribute(WarmHudBonusAttrKey);
            entity?.WatchedAttributes?.RemoveAttribute(WarmHudExpiryAttrKey);
            entity?.WatchedAttributes?.RemoveAttribute(HungerHudBonusAttrKey);
            entity?.WatchedAttributes?.RemoveAttribute(HungerHudExpiryAttrKey);
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            if (api.Side == EnumAppSide.Client)
            {
                mealMeshBuilder = api.ModLoader.GetModSystem<EsMealMeshBuilder>(true);
            }
        }

        private static string BuildServingsLine(IWorldAccessor world, CookingRecipe recipe, ItemStack[] stacks, float servings)
        {
            if (recipe == null || world == null) return null;
            ItemStack[] safeStacks = stacks ?? Array.Empty<ItemStack>();
            if (Math.Round((double)servings, 1) < 0.05)
            {
                return Lang.Get("{1}% serving of {0}", new object[]
                {
                    StringUtil.UcFirst(recipe.GetOutputName(world, safeStacks)),
                    Math.Round((double)(servings * 100f), 0)
                });
            }

            return Lang.Get("{0} serving of {1}", new object[]
            {
                Math.Round((double)servings, 1),
                StringUtil.UcFirst(recipe.GetOutputName(world, safeStacks))
            });
        }

        private static string BuildServingsLine(string mealName, float servings)
        {
            if (string.IsNullOrWhiteSpace(mealName))
            {
                return null;
            }

            mealName = StringUtil.UcFirst(mealName);
            if (Math.Round((double)servings, 1) < 0.05)
            {
                return Lang.Get("{1}% serving of {0}", mealName, Math.Round((double)(servings * 100f), 0));
            }

            return Lang.Get("{0} serving of {1}", Math.Round((double)servings, 1), mealName);
        }

        private static string BuildVanillaFallbackServingsLine(float servings)
        {
            if (Math.Round((double)servings, 1) < 0.05)
            {
                return Lang.Get("meal-servingsleft-percent", Math.Round((double)(servings * 100f), 0));
            }

            return Lang.Get("{0} servings left", Math.Round((double)servings, 1));
        }

        private static EsVisualDescriptor ReadVisualDescriptor(ItemStack bowl)
        {
            return EsVisualDescriptor.FromAttributes(bowl?.Attributes);
        }

        private static EsVisualDescriptor ResolveVisualDescriptor(ItemStack bowl, ItemStack[] contents)
        {
            bool contentsRotten = MealMeshCache.ContentsRotten(contents);
            return contentsRotten
                ? EsVisualSelector.BuildDescriptor(contents, true, true)
                : ReadVisualDescriptor(bowl) ?? EsVisualSelector.BuildDescriptor(contents, true);
        }

        private Block ResolveContainerBlock(IWorldAccessor world, ItemStack bowl)
        {
            EsBowlContainerData container = EsBowlContainerData.FromAttributes(bowl, world);
            return container?.ResolveMealBlock(world) ?? this;
        }

        private static ModelTransform ResolveContainerTransform(Block containerBlock, EnumItemRenderTarget target)
        {
            if (containerBlock == null) return null;
            switch (target)
            {
                case EnumItemRenderTarget.Gui:
                    return containerBlock.GuiTransform;
#pragma warning disable CS0618
                case EnumItemRenderTarget.HandFp:
                    return containerBlock.FpHandTransform;
#pragma warning restore CS0618
                case EnumItemRenderTarget.HandTp:
                    return containerBlock.TpHandTransform;
                case EnumItemRenderTarget.HandTpOff:
                    return containerBlock.TpOffHandTransform ?? containerBlock.TpHandTransform;
                case EnumItemRenderTarget.Ground:
                    return containerBlock.GroundTransform;
                default:
                    return null;
            }
        }

        public override string GetContentNutritionFacts(
            IWorldAccessor world,
            ItemSlot inSlotorFirstSlot,
            ItemStack[] contentStacks,
            EntityAgent forEntity,
            bool mulWithStacksize = false,
            float nutritionMul = 1f,
            float healthMul = 1f)
        {
            if (world?.Api?.ModLoader?.GetMod("aculinaryartillery") != null)
            {
                FoodNutritionProperties[] evaluated = BlockMeal.GetContentNutritionProperties(
                    world,
                    inSlotorFirstSlot,
                    contentStacks,
                    forEntity,
                    mulWithStacksize,
                    nutritionMul,
                    healthMul);
                if (evaluated == null) return string.Empty;

                Dictionary<EnumFoodCategory, float> categorySatiety = new Dictionary<EnumFoodCategory, float>();
                float totalSatiety = 0f;
                float totalHealth = 0f;
                for (int i = 0; i < evaluated.Length; i++)
                {
                    FoodNutritionProperties properties = evaluated[i];
                    if (properties == null) continue;
                    categorySatiety.TryGetValue(properties.FoodCategory, out float existing);
                    categorySatiety[properties.FoodCategory] = existing + properties.Satiety;
                    totalSatiety += properties.Satiety;
                    totalHealth += properties.Health;
                }

                StringBuilder corrected = new StringBuilder();
                corrected.AppendLine(Lang.Get("When eaten: {0} sat", Math.Round(totalSatiety)));
                corrected.AppendLine(Lang.Get("Nutrition Facts"));
                foreach (KeyValuePair<EnumFoodCategory, float> category in categorySatiety)
                {
                    string categoryName = Lang.Get(
                        "game:foodcategory-" + category.Key.ToString().ToLowerInvariant());
                    corrected.AppendLine(Lang.Get(
                        "efrecipes:- {0} {1} sat",
                        Math.Round(category.Value, 1),
                        categoryName));
                }
                if (totalHealth != 0f)
                {
                    corrected.AppendLine("- " + Lang.Get(
                        "Health: {0}{1} hp",
                        totalHealth > 0f ? "+" : string.Empty,
                        totalHealth));
                }
                return FormatHealthToTwoDecimals(corrected.ToString());
            }

            string facts = base.GetContentNutritionFacts(
                world,
                inSlotorFirstSlot,
                contentStacks,
                forEntity,
                mulWithStacksize,
                nutritionMul,
                healthMul);

            return FormatHealthToTwoDecimals(facts);
        }

        private static string FormatHealthToTwoDecimals(string facts)
        {
            if (string.IsNullOrEmpty(facts)) return facts;

            const string valueMarker = "__ETERNALSTEW_HEALTH__";
            return FormatHealthToTwoDecimals(
                facts,
                valueMarker,
                Lang.Get("Health: {0}{1} hp", "+", valueMarker),
                Lang.Get("Health: {0}{1} hp", string.Empty, valueMarker));
        }

        private static string FormatHealthToTwoDecimals(
            string facts,
            string valueMarker,
            params string[] templates)
        {
            if (string.IsNullOrEmpty(facts)) return facts;

            for (int i = 0; i < templates.Length; i++)
            {
                string template = templates[i];
                int markerIndex = template.IndexOf(valueMarker, StringComparison.Ordinal);
                if (markerIndex < 0) continue;

                string prefix = template.Substring(0, markerIndex);
                string suffix = template.Substring(markerIndex + valueMarker.Length);
                int prefixIndex = facts.IndexOf(prefix, StringComparison.Ordinal);
                if (prefixIndex < 0) continue;

                int valueStart = prefixIndex + prefix.Length;
                int valueEnd = suffix.Length == 0
                    ? FindLineEnd(facts, valueStart)
                    : facts.IndexOf(suffix, valueStart, StringComparison.Ordinal);
                if (valueEnd < valueStart) continue;

                string valueText = facts.Substring(valueStart, valueEnd - valueStart);
                if (!float.TryParse(valueText, NumberStyles.Float, CultureInfo.CurrentCulture, out float health)
                    && !float.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out health))
                {
                    continue;
                }

                string rounded = health.ToString("0.##", CultureInfo.CurrentCulture);
                return facts.Remove(valueStart, valueText.Length).Insert(valueStart, rounded);
            }

            return facts;
        }

        private static int FindLineEnd(string text, int startIndex)
        {
            int lineEnd = text.IndexOfAny(new[] { '\r', '\n' }, startIndex);
            return lineEnd >= 0 ? lineEnd : text.Length;
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            ItemStack mealStack = inSlot?.Itemstack;
            if (mealStack == null || dsc == null || world == null) return;

            CookingRecipe recipe = GetCookingRecipe(world, mealStack);
            ItemStack[] stacks = GetNonEmptyContents(world, mealStack) ?? Array.Empty<ItemStack>();
            float servings = GetQuantityServings(world, mealStack);
            EsVisualDescriptor descriptor = ReadVisualDescriptor(mealStack);

            string oldLine = recipe != null
                ? BuildServingsLine(world, recipe, stacks, servings)
                : BuildVanillaFallbackServingsLine(servings);

            if (descriptor?.HasRenderableContents != true)
            {
                base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
                EsHydrationCompat.RewriteBowlHydrationLine(dsc, stacks, servings);
                return;
            }

            string newLine = BuildServingsLine(GetHeldItemName(mealStack), servings);

            int beforeLen = dsc.Length;
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);

            if (!string.IsNullOrEmpty(oldLine) && !string.IsNullOrEmpty(newLine) && !oldLine.Equals(newLine, StringComparison.Ordinal))
            {
                string appended = dsc.ToString(beforeLen, dsc.Length - beforeLen);
                int idx = appended.IndexOf(oldLine, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    dsc.Remove(beforeLen + idx, oldLine.Length);
                    dsc.Insert(beforeLen + idx, newLine);
                }
            }

            EsHydrationCompat.RewriteBowlHydrationLine(dsc, stacks, servings);
        }

        public override void OnBeforeRender(
            ICoreClientAPI capi,
            ItemStack itemstack,
            EnumItemRenderTarget target,
            ref ItemRenderInfo renderinfo)
        {
            mealMeshBuilder ??= capi.ModLoader.GetModSystem<EsMealMeshBuilder>(true);

            ItemStack[] contents = GetNonEmptyContents(capi.World, itemstack);
            EsVisualDescriptor descriptor = ResolveVisualDescriptor(itemstack, contents);
            Block containerBlock = ResolveContainerBlock(capi.World, itemstack);
            MultiTextureMeshRef meshref = mealMeshBuilder?.GetOrCreateMealInContainerMeshRef(containerBlock, descriptor, null);
            if (meshref != null)
            {
                renderinfo.ModelRef = meshref;
                ModelTransform transform = ResolveContainerTransform(containerBlock, target);
                if (transform != null)
                {
                    renderinfo.Transform = transform.Clone();
                }
                return;
            }

            base.OnBeforeRender(capi, itemstack, target, ref renderinfo);
        }

        public override MeshData GenMesh(ItemSlot slot, ITextureAtlasAPI targetAtlas, BlockPos forBlockPos = null)
        {
            ICoreClientAPI capi = api as ICoreClientAPI;
            if (capi == null || slot?.Itemstack == null)
            {
                return null;
            }

            ItemStack itemstack = slot.Itemstack;
            mealMeshBuilder ??= capi.ModLoader.GetModSystem<EsMealMeshBuilder>(true);
            ItemStack[] contents = GetNonEmptyContents(capi.World, itemstack);
            EsVisualDescriptor descriptor = ResolveVisualDescriptor(itemstack, contents);
            Block containerBlock = ResolveContainerBlock(capi.World, itemstack);
            MeshData mesh = mealMeshBuilder?.GenMealInContainerMesh(containerBlock, descriptor, null);
            return mesh ?? base.GenMesh(slot, targetAtlas, forBlockPos);
        }

        public override string GetMeshCacheKey(ItemSlot slot)
        {
            ItemStack itemstack = slot?.Itemstack;
            if (api?.World == null || itemstack == null)
            {
                return base.GetMeshCacheKey(slot);
            }

            ItemStack[] contents = GetNonEmptyContents(api.World, itemstack);
            EsVisualDescriptor descriptor = ResolveVisualDescriptor(itemstack, contents);
            if (descriptor?.HasRenderableContents != true)
            {
                return base.GetMeshCacheKey(slot);
            }

            return string.Concat(
                ResolveContainerBlock(api.World, itemstack)?.Code?.ToShortString()
                    ?? itemstack.Collectible?.Code?.ToShortString()
                    ?? "eternalstew:bowl",
                "|",
                descriptor.GetCacheKey()
            );
        }

        public override float Consume(IWorldAccessor world, IPlayer eatingPlayer, ItemSlot inSlot, ItemStack[] contentStacks, float remainingServings, bool mulwithStackSize)
        {
            float remainingAfter = base.Consume(world, eatingPlayer, inSlot, contentStacks, remainingServings, mulwithStackSize);
            float consumedServings = Math.Max(0f, remainingServings - remainingAfter);
            if (consumedServings <= 0f)
            {
                return remainingAfter;
            }

            ApplyStewBonusesOnConsume(eatingPlayer, inSlot?.Itemstack);
            return remainingAfter;
        }

        private void ApplyStewBonusesOnConsume(IPlayer eatingPlayer, ItemStack bowlStack)
        {
            if (api?.Side != EnumAppSide.Server) return;
            if (EsConfig.Current?.EnableAgeBonuses == false) return;
            if (eatingPlayer?.Entity == null || bowlStack?.Attributes == null) return;

            ITreeAttribute attrs = bowlStack.Attributes;
            float warmBonus = attrs.GetFloat(WarmBonusAttrKey, 0f);
            float hungerBonus = attrs.GetFloat(HungerRateBonusAttrKey, 0f);
            int durationSec = attrs.GetInt(HungerRateDurationAttrKey, 0);

            if ((!float.IsFinite(warmBonus) || warmBonus <= 0f)
                && (!float.IsFinite(hungerBonus) || hungerBonus >= -0.0001f))
            {
                return;
            }

            EntityPlayer entity = eatingPlayer.Entity as EntityPlayer;
            if (entity == null) return;

            if (float.IsFinite(warmBonus) && warmBonus > 0f)
            {
                EntityBehaviorBodyTemperature bodyTemp = entity.GetBehavior<EntityBehaviorBodyTemperature>();
                if (bodyTemp != null)
                {
                    float currentTemperature = bodyTemp.CurBodyTemperature;
                    if (float.IsFinite(currentTemperature))
                    {
                        float appliedWarmth = Math.Max(0f, Math.Min(warmBonus, MaxBodyTemperatureC - currentTemperature));
                        if (appliedWarmth > 0f)
                        {
                            bodyTemp.CurBodyTemperature = currentTemperature + appliedWarmth;
                            ApplyWarmHudIndicator(entity, appliedWarmth);
                        }
                    }
                }
            }

            if (float.IsFinite(hungerBonus) && hungerBonus < -0.0001f && durationSec > 0)
            {
                ApplyHungerRateBonus(entity, hungerBonus, durationSec);
            }

        }

        private void ApplyWarmHudIndicator(EntityPlayer entity, float warmBonus)
        {
            if (entity?.WatchedAttributes == null) return;
            ICoreServerAPI sapi = api as ICoreServerAPI;
            if (sapi == null) return;

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long expiryMs = nowMs + WarmHudDurationSec * 1000L;
            entity.WatchedAttributes.SetFloat(WarmHudBonusAttrKey, warmBonus);
            entity.WatchedAttributes.SetLong(WarmHudExpiryAttrKey, expiryMs);

            sapi.World.RegisterCallback(_ =>
            {
                if (entity?.WatchedAttributes == null) return;
                long expiresAt = entity.WatchedAttributes.GetLong(WarmHudExpiryAttrKey, 0);
                if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < expiresAt) return;

                entity.WatchedAttributes.RemoveAttribute(WarmHudBonusAttrKey);
                entity.WatchedAttributes.RemoveAttribute(WarmHudExpiryAttrKey);
            }, WarmHudDurationSec * 1000);
        }

        private void ApplyHungerRateBonus(EntityPlayer entity, float hungerBonus, int durationSec)
        {
            if (entity?.Stats == null || entity.WatchedAttributes == null) return;
            ICoreServerAPI sapi = api as ICoreServerAPI;
            if (sapi == null) return;

            entity.Stats.Remove(HungerRateStatKey, HungerRateModKey);
            float rateWithoutStew = entity.Stats.GetBlended(HungerRateStatKey);
            float availableReduction = float.IsFinite(rateWithoutStew)
                ? Math.Max(0f, rateWithoutStew - MinimumEffectiveHungerRate)
                : 0f;
            float appliedBonus = Math.Max(hungerBonus, -availableReduction);
            if (appliedBonus >= -0.0001f)
            {
                entity.WatchedAttributes.RemoveAttribute(HungerHudBonusAttrKey);
                entity.WatchedAttributes.RemoveAttribute(HungerHudExpiryAttrKey);
                return;
            }

            entity.Stats.Set(HungerRateStatKey, HungerRateModKey, appliedBonus, false);
            float effectiveRate = entity.Stats.GetBlended(HungerRateStatKey);
            if (!float.IsFinite(effectiveRate) || effectiveRate < MinimumEffectiveHungerRate - 0.0001f)
            {
                entity.Stats.Remove(HungerRateStatKey, HungerRateModKey);
                entity.WatchedAttributes.RemoveAttribute(HungerHudBonusAttrKey);
                entity.WatchedAttributes.RemoveAttribute(HungerHudExpiryAttrKey);
                return;
            }

            int durationMs = Math.Max(1, durationSec) * 1000;
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long expiryMs = nowMs + durationMs;
            entity.WatchedAttributes.SetFloat(HungerHudBonusAttrKey, appliedBonus);
            entity.WatchedAttributes.SetLong(HungerHudExpiryAttrKey, expiryMs);

            sapi.World.RegisterCallback(_ =>
            {
                if (entity?.Stats == null || entity.WatchedAttributes == null) return;
                long expiresAt = entity.WatchedAttributes.GetLong(HungerHudExpiryAttrKey, 0);
                if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < expiresAt) return;

                entity.Stats.Remove(HungerRateStatKey, HungerRateModKey);
                entity.WatchedAttributes.RemoveAttribute(HungerHudBonusAttrKey);
                entity.WatchedAttributes.RemoveAttribute(HungerHudExpiryAttrKey);
            }, durationMs);
        }

    }
}
