using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace EternalStew
{
    public class BlockEternalStewPot : BlockCookingContainer, IContainedInteractable, IInFirepitRendererSupplier
    {
        internal const float SimmerTempC = 95f;
        internal const float KeptWarmTempC = 60f;
        internal const float AmbientTempC = 20f;
        internal const float HeatUpRateCPerSec = 1.4f;
        internal const float CoolDownRateCPerSec = 0.85f;
        internal const float WarmCoolRateCPerSec = 0.5f;
        internal const float DefaultCapacityLitres = 10f;
        internal const float FreshCookMinimumLitres = 10f;
        internal const float BrothLowThresholdLitres = 5f;
        internal static float SimmerDurationMultiplier => EsConfig.Current?.SimmerDurationMult ?? 3.0f;
        private const string WarmBonusAttrKey = "esWarmBonusC";
        private const string HungerRateBonusAttrKey = "esHungerRateBonus";
        private const string HungerRateDurationAttrKey = "esHungerRateDurationSec";
        private const string SatietyAttrKey = "es_satiety";
        private const string HealthAttrKey = "es_health";
        internal const float WarmBonusAgeMonths = 3f;
        internal const float HungerRateBonusAgeMonths = 6f;
        private const float WarmBonusBaseC = 0.5f;
        private const float WarmBonusPerMonthC = 0.1f;
        private const float WarmBonusCapC = 2.0f;
        private const float HungerRateBonusBase = -0.03f;
        private const float HungerRateBonusPerMonth = -0.01f;
        private const float HungerRateBonusCap = -0.15f;
        private const int HungerRateBonusDurationBaseSec = 300;
        private const int HungerRateBonusDurationPerMonthSec = 120;
        private const int HungerRateBonusDurationCapSec = 1800;

        private float capacityLitres = DefaultCapacityLitres;
        private static bool IsAllowedStewStove(BlockEntityContainer be)
        {
            // Our stew stove isn't a container in current versions.
            // Keep a defensive check here in case that changes later.
            return be != null && be.GetType().Name == nameof(BlockEntityEternalStewStove);
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            capacityLitres = Attributes?["capacityLitres"].AsFloat(DefaultCapacityLitres) ?? DefaultCapacityLitres;
        }

        public override string GetHeldItemName(ItemStack itemStack)
        {
            string key = this.Attributes?["displayNameLangCode"]?.AsString(null);
            if (!string.IsNullOrEmpty(key)) return Lang.Get(key);
            return Lang.Get("block-eternalstew-eternalstewpot");
        }

        public override string GetPlacedBlockName(IWorldAccessor world, BlockPos pos)
        {
            string key = this.Attributes?["displayNameLangCode"]?.AsString(null);
            if (!string.IsNullOrEmpty(key)) return Lang.Get(key);
            return Lang.Get("block-eternalstew-eternalstewpot");
        }

        public override void GetHeldItemInfo(
            ItemSlot inSlot,
            System.Text.StringBuilder dsc,
            IWorldAccessor world,
            bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            if (!EsHydrationCompat.Enabled || inSlot?.Itemstack == null || world?.Api == null) return;

            EsStewData data = EsStewData.FromItem(inSlot.Itemstack, world.Api);
            EsHydrationCompat.AppendPotHydration(dsc, data.TotalHydrationMass);
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!HasValidSupport(world, blockSel.Position))
            {
                failureCode = "require-solid-ground";
                return false;
            }

            // Mirror HorizontalOrientable placement so the pot faces the player
            BlockFacing[] horVer = Block.SuggestedHVOrientation(byPlayer, blockSel);
            AssetLocation orientedCode = CodeWithVariant("side", horVer[0].Code);
            Block oriented = world.BlockAccessor.GetBlock(orientedCode);
            if (oriented != null)
            {
                return oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
            }

            return base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref failureCode);
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            // Dropping/picking always yields an empty pot; stew contents are not retained
            return new ItemStack(this);
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropChanceMultiplier)
        {
            return new[] { new ItemStack(this) };
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);

            // If the supporting block is removed, let the pot settle downward before dropping it.
            if (world.Side == EnumAppSide.Server && neibpos.Equals(pos.DownCopy()))
            {
                if (!HasValidSupport(world, pos))
                {
                    if (!TrySettleDown(world, pos))
                    {
                        world.BlockAccessor.BreakBlock(pos, null, 1f);
                    }
                }
            }
        }

        private bool TrySettleDown(IWorldAccessor world, BlockPos pos)
        {
            if (world?.BlockAccessor == null || pos == null) return false;

            BlockEntityEternalStewPot potBe = world.BlockAccessor.GetBlockEntity(pos) as BlockEntityEternalStewPot;
            if (potBe == null) return false;

            BlockPos landingPos = FindSettleLandingPos(world, pos);
            if (landingPos == null) return false;

            TreeAttribute tree = new TreeAttribute();
            potBe.ToTreeAttributes(tree);
            tree.SetInt("posx", landingPos.X);
            tree.SetInt("posy", landingPos.Y);
            tree.SetInt("posz", landingPos.Z);

            int blockId = world.BlockAccessor.GetBlock(pos).BlockId;
            world.BlockAccessor.SetBlock(0, pos);
            world.BlockAccessor.SetBlock(blockId, landingPos);

            BlockEntityEternalStewPot landedBe = world.BlockAccessor.GetBlockEntity(landingPos) as BlockEntityEternalStewPot;
            if (landedBe == null)
            {
                return false;
            }

            landedBe.FromTreeAttributes(tree, world);
            landedBe.MarkDirty(true);
            return true;
        }

        private BlockPos FindSettleLandingPos(IWorldAccessor world, BlockPos pos)
        {
            BlockPos candidate = pos.DownCopy();
            while (candidate.Y > 0)
            {
                if (!IsLoaded(world, candidate) || !IsLoaded(world, candidate.DownCopy()))
                {
                    return null;
                }

                if (!CanOccupySettleTarget(world, candidate))
                {
                    return null;
                }

                if (HasValidSupport(world, candidate))
                {
                    return candidate;
                }

                candidate = candidate.DownCopy();
            }

            return null;
        }

        private bool CanOccupySettleTarget(IWorldAccessor world, BlockPos targetPos)
        {
            Block targetBlock = world.BlockAccessor.GetBlock(targetPos);
            return targetBlock != null && targetBlock.IsReplacableBy(this);
        }

        private bool IsLoaded(IWorldAccessor world, BlockPos pos)
        {
            return world.BlockAccessor.GetChunkAtBlockPos(pos) != null;
        }

        private bool HasValidSupport(IWorldAccessor world, BlockPos potPos)
        {
            if (world?.BlockAccessor == null || potPos == null) return false;

            BlockPos belowPos = potPos.DownCopy();
            Block blockBelow = world.BlockAccessor.GetBlock(belowPos);
            if (blockBelow == null) return false;

            if (blockBelow is BlockEternalStewStove) return true;
            if (blockBelow.SideSolid[BlockFacing.UP.Index]) return true;

            return blockBelow.CanAttachBlockAt(world.BlockAccessor, this, belowPos, BlockFacing.UP);
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            ItemSlot handSlot = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            BlockEntityEternalStewPot potBe = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityEternalStewPot;
            bool hasItem = handSlot != null && !handSlot.Empty;

            if (!hasItem)
            {
                return TryOpenInfoDialog(world, byPlayer, blockSel.Position);
            }

            if (potBe != null && hasItem)
            {
                bool sneakUse = byPlayer?.Entity?.Controls?.ShiftKey == true;
                bool eternalBowl = EsPreparedMealResolver.IsEternalStewBowl(handSlot.Itemstack);
                bool preparedMeal = EsPreparedMealResolver.IsCandidate(handSlot.Itemstack);

                if (sneakUse && eternalBowl
                    && TryAddEternalStewBowlToPlacedPot(potBe, handSlot, byPlayer))
                {
                    return true;
                }

                if (sneakUse && preparedMeal
                    && TryAddPreparedMealToPlacedPot(potBe, handSlot, byPlayer))
                {
                    return true;
                }

                if (!sneakUse && preparedMeal)
                {
                    if (api?.Side == EnumAppSide.Server)
                    {
                        NotifyPlayer(byPlayer, "eternalstew:notification-sneak-add-prepared");
                    }
                    return true;
                }

                if (sneakUse && IsEmptyBowl(handSlot.Itemstack))
                {
                    if (api?.Side == EnumAppSide.Client)
                    {
                        return true;
                    }

                    return TryServeStarterBrothBowl(potBe, handSlot, byPlayer);
                }

                if (CanProvideLiquid(handSlot.Itemstack)
                    && TryAddLiquidToPlacedPot(potBe, handSlot, byPlayer))
                {
                    return true;
                }

                bool canReceiveServing = eternalBowl && CanReceiveStewServing(handSlot.Itemstack);
                if (!sneakUse && eternalBowl
                    && (!canReceiveServing || potBe.Stew?.HasBowlNutrition != true))
                {
                    if (api?.Side == EnumAppSide.Server)
                    {
                        NotifyPlayer(byPlayer, "eternalstew:notification-sneak-return-bowl");
                    }
                    return true;
                }

                bool hasBowlNutrition = potBe.Stew?.HasBowlNutrition == true;
                if (hasBowlNutrition && IsBowlLike(handSlot.Itemstack))
                {
                    if (!CanServeStew(potBe.Stew))
                    {
                        if (api?.Side == EnumAppSide.Server)
                        {
                            NotifyPlayer(byPlayer, "eternalstew:notification-finish-simmering-serving");
                        }

                        return true;
                    }

                    if (!CanReceiveStewServing(handSlot.Itemstack))
                    {
                        if (api?.Side == EnumAppSide.Server)
                        {
                            NotifyPlayer(byPlayer, "eternalstew:notification-use-empty-or-partial-bowl");
                        }

                        return true;
                    }

                    if (api?.Side == EnumAppSide.Client)
                    {
                        return true;
                    }

                    if (TryServeBowl(potBe, potBe.Stew, handSlot, byPlayer))
                    {
                        potBe.MarkStewVisualDirty();
                        return true;
                    }
                }
                else
                {
                    if (TryAddIngredientToPlacedPot(potBe, handSlot, byPlayer)) return true;
                }
            }

            if (hasItem)
            {
                JsonObject attr = handSlot.Itemstack.Collectible?.Attributes;
                if (attr != null && (attr.IsTrue("handleCookingContainerInteract") || attr.IsTrue("handleLiquidContainerInteract")))
                {
                    EnumHandHandling handling = EnumHandHandling.NotHandled;
                    handSlot.Itemstack.Collectible.OnHeldInteractStart(handSlot, byPlayer?.Entity, blockSel, null, true, ref handling);
                    if (handling == EnumHandHandling.PreventDefault)
                    {
                        return true;
                    }
                }
            }

            // Prevent the vanilla pickup interaction. Players must break the block to recover the pot.
            return false;
        }

        public override float GetMeltingPoint(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot)
        {
            return Math.Max(SimmerTempC, base.GetMeltingPoint(world, cookingSlotsProvider, inputSlot));
        }

        public override float GetMeltingDuration(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot)
        {
            EsStewData data = GetStewData(inputSlot?.Itemstack);
            if (data != null && data.RequiredSimmerTimeSeconds > 0f)
            {
                return data.RequiredSimmerTimeSeconds;
            }

            return base.GetMeltingDuration(world, cookingSlotsProvider, inputSlot);
        }

        public override bool CanSmelt(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemStack inputStack, ItemStack outputStack)
        {
            if (inputStack == null) return false;
            EsStewData data = GetStewData(inputStack);
            if (data == null) return false;
            if (!data.HasBaseLiquid) return false;

            ItemStack[] pending = cookingSlotsProvider?.Slots?.Where(slot => slot?.Itemstack != null && slot.Itemstack.StackSize > 0)
                .Select(slot => slot.Itemstack).ToArray();
            if (pending == null || pending.Length == 0) return false;

            return data.State == EsStewState.Raw || data.State == EsStewState.Simmering;
        }

        public override void DoSmelt(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot, ItemSlot outputSlot)
        {
            ItemStack potStack = inputSlot?.Itemstack;
            if (potStack == null || cookingSlotsProvider == null) return;

            EsStewData data = GetStewData(potStack);
            if (data == null) return;

            ItemStack[] rawStacks = cookingSlotsProvider.Slots?
                .Select(slot => slot?.Itemstack?.Clone())
                .Where(stack => stack != null && stack.StackSize > 0)
                .ToArray() ?? Array.Empty<ItemStack>();

            if (rawStacks.Length == 0) return;

            foreach (ItemSlot slot in cookingSlotsProvider.Slots)
            {
                if (slot?.Itemstack == null) continue;
                slot.Itemstack = null;
                slot.MarkDirty();
            }

            CompleteCookIntoData(world, data, rawStacks);
            SaveStewData(potStack, data);
            inputSlot.MarkDirty();
        }

        public bool OnContainedInteractStart(BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer, BlockSelection blockSel)
        {
            ItemSlot handSlot = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            if (handSlot == null || slot?.Itemstack == null)
            {
                return false;
            }

            // If someone forced the pot into a vanilla firepit slot, refuse to interact to avoid crashes.
            if (!IsAllowedStewStove(be))
            {
                return false;
            }

            if (CanProvideLiquid(handSlot.Itemstack) && TryAddLiquid(be, slot, handSlot, byPlayer)) return true;
            if (TryLadle(be, slot, handSlot, byPlayer)) return true;
            if (TryAddIngredient(be, slot, handSlot, byPlayer)) return true;
            return false;
        }

        public bool OnContainedInteractStep(float secondsUsed, BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer, BlockSelection blockSel)
        {
            return false;
        }

        public void OnContainedInteractStop(float secondsUsed, BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer, BlockSelection blockSel)
        {
        }

        public WorldInteraction[] GetContainedInteractionHelp(BlockEntityContainer be, ItemSlot slot, IPlayer byPlayer, BlockSelection blockSel)
        {
            return Array.Empty<WorldInteraction>();
        }

        private EsStewData GetStewData(ItemStack stack)
        {
            if (stack == null || api == null) return null;
            return EsStewData.FromItem(stack, api);
        }

        private void SaveStewData(ItemStack stack, EsStewData data)
        {
            data?.SaveToItem(stack);
        }

        private bool TryOpenInfoDialog(IWorldAccessor world, IPlayer player, BlockPos pos)
        {
            if (world?.Side != EnumAppSide.Client) return true;

            ICoreClientAPI capi = world.Api as ICoreClientAPI;
            EternalStewSystem system = capi?.ModLoader?.GetModSystem<EternalStewSystem>();
            if (system == null) return true;

            string title = GetPlacedBlockName(world, pos);
            system.ShowBlockInfoDialog(pos, title, player);
            return true;
        }

        // Defensive: if the pot ever ends up inside a vanilla firepit slot, skip its renderer to avoid null-ref crashes.
        IInFirepitRenderer IInFirepitRendererSupplier.GetRendererWhenInFirepit(ItemStack stack, BlockEntityFirepit firepit, bool forOutputSlot)
        {
            if (!IsAllowedStewStove(firepit))
            {
                return null;
            }

            return base.GetRendererWhenInFirepit(stack, firepit, forOutputSlot);
        }

        EnumFirepitModel IInFirepitRendererSupplier.GetDesiredFirepitModel(ItemStack stack, BlockEntityFirepit firepit, bool forOutputSlot)
        {
            if (!IsAllowedStewStove(firepit))
            {
                return firepit?.CurrentModel ?? EnumFirepitModel.Normal;
            }

            return base.GetDesiredFirepitModel(stack, firepit, forOutputSlot);
        }

        internal static void CompleteCookIntoData(IWorldAccessor world, EsStewData data, ItemStack[] rawStacks, bool markKeptWarmState = true)
        {
            if (world == null || data == null || rawStacks == null || rawStacks.Length == 0) return;

            float maxIngredientUnits = EsConfig.Current?.MaxIngredientItems ?? 64f;
            float freeIngredientUnits = Math.Max(0f, maxIngredientUnits - data.TotalSolidContentUnits);
            if (freeIngredientUnits < 1f) return;

            data.NutrientPools ??= new EsNutrientPoolSet();
            List<ItemStack> acceptedVisuals = new List<ItemStack>();
            float unitsAdded = 0f;
            float hydrationAdded = 0f;

            for (int i = 0; i < rawStacks.Length && freeIngredientUnits >= 1f; i++)
            {
                ItemStack source = rawStacks[i];
                if (source == null || source.StackSize <= 0 || source.Collectible == null) continue;

                int acceptedUnits = Math.Min(source.StackSize, (int)Math.Floor(freeIngredientUnits));
                if (acceptedUnits <= 0) continue;

                ItemStack probe = source.Clone();
                probe.StackSize = 1;
                FoodNutritionProperties[] nutrition = EsMealMultiplier.GetIngredientNutrition(
                    world, probe, null);
                if (nutrition.Length == 0) continue;

                float totalSatiety = 0f;
                float totalHealth = 0f;
                bool validNutrition = true;
                for (int j = 0; j < nutrition.Length; j++)
                {
                    FoodNutritionProperties props = nutrition[j];
                    if (!float.IsFinite(props.Satiety)
                        || !float.IsFinite(props.Health)
                        || !float.IsFinite(props.Intoxication)
                        || !float.IsFinite(props.Psychedelic)
                        || !EsStewBalance.IsIngredientHealthAllowed(source, props))
                    {
                        validNutrition = false;
                        break;
                    }
                    totalSatiety += props.Satiety;
                    totalHealth += props.Health;
                }
                if (!validNutrition
                    || !float.IsFinite(totalSatiety)
                    || !float.IsFinite(totalHealth)
                    || (totalSatiety <= 0f && totalHealth <= 0f)) continue;

                EsNutrientPoolSet contribution = new EsNutrientPoolSet();
                for (int j = 0; j < nutrition.Length; j++)
                {
                    contribution.AddNutritionMass(
                        nutrition[j], acceptedUnits, j == nutrition.Length - 1 ? acceptedUnits : 0f);
                }
                data.AddSolidContribution(contribution);
                if (EsHydrationCompat.Enabled)
                {
                    hydrationAdded += EsHydrationCompat.GetSourceHydration(probe) * acceptedUnits;
                }

                ItemStack visual = source.Clone();
                visual.StackSize = acceptedUnits;
                EsStewServingMath.StripSpoilageMetadata(visual);
                acceptedVisuals.Add(visual);

                unitsAdded += acceptedUnits;
                freeIngredientUnits -= acceptedUnits;
            }

            if (unitsAdded <= EsStewData.LiquidEpsilon) return;

            if (EsHydrationCompat.Enabled)
            {
                data.AddHydrationContribution(hydrationAdded, 0f);
            }
            else
            {
                data.InvalidateHydrationData();
            }

            data.VisualIngredients = EsStewServingMath.BlendVisualCatalog(
                data.VisualIngredients,
                acceptedVisuals,
                16);

            data.IsRotten = false;
            data.ResetPerishAccumulator();
            data.HasBaseLiquid = data.BaseLiquidLitres > EsStewData.LiquidEpsilon || data.HasServings;
            data.CurrentTempF = SimmerTempC;
            data.TargetTempF = markKeptWarmState ? KeptWarmTempC : SimmerTempC;
            if (markKeptWarmState)
            {
                data.State = EsStewState.KeptWarm;
                data.IsHot = true;
                data.IsLit = true;
            }
            else
            {
                data.IsHot = data.CurrentTempF >= KeptWarmTempC - 0.1f;
            }
            data.SimmerTimeSeconds = 0f;
            data.RequiredSimmerTimeSeconds = 0f;
        }

        private bool TryServeStarterBrothBowl(
            BlockEntityEternalStewPot potBe,
            ItemSlot bowlSlot,
            IPlayer player)
        {
            if (potBe != null && api?.Side == EnumAppSide.Server)
            {
                lock (potBe.InteractionLock)
                {
                    return TryServeStarterBrothBowlInternal(potBe, bowlSlot, player);
                }
            }

            return TryServeStarterBrothBowlInternal(potBe, bowlSlot, player);
        }

        private bool TryServeStarterBrothBowlInternal(
            BlockEntityEternalStewPot potBe,
            ItemSlot bowlSlot,
            IPlayer player)
        {
            EsStewData data = potBe?.Stew;
            ItemStack emptyBowl = bowlSlot?.Itemstack;
            if (data == null || emptyBowl == null || api == null || player?.InventoryManager == null)
            {
                return false;
            }
            if (!IsEmptyBowl(emptyBowl))
            {
                return true;
            }
            if (!EsBowlContainerData.TryCreate(api.World, emptyBowl, out EsBowlContainerData bowlContainer)
                || bowlContainer.LiquidCapacityLitres + EsStewData.LiquidEpsilon < EsStewBalance.StarterBrothLitres)
            {
                return true;
            }
            if (potBe.HasPendingIngredients || !CanServeStew(data))
            {
                NotifyPlayer(player, "eternalstew:notification-finish-simmering-starter");
                return true;
            }
            if (data.IsRotten)
            {
                NotifyPlayer(player, "eternalstew:notification-stew-spoiled");
                return true;
            }

            float starterLitres = EsStewBalance.StarterBrothLitres;
            if (data.BaseLiquidLitres + EsStewData.LiquidEpsilon < starterLitres)
            {
                NotifyPlayer(
                    player,
                    "eternalstew:notification-starter-more-broth-required",
                    starterLitres.ToString("0.##"));
                return true;
            }

            float brothAfter = data.BaseLiquidLitres - starterLitres;
            if (data.HasServings && brothAfter < EsStewBalance.BrothFloorLitres - EsStewData.LiquidEpsilon)
            {
                float required = starterLitres + EsStewBalance.BrothFloorLitres;
                NotifyPlayer(
                    player,
                    "eternalstew:notification-starter-more-broth-required",
                    required.ToString("0.##"));
                return true;
            }

            EsBrothMixture brothSlice = data.BrothMixture?.PreviewSlice(starterLitres)
                ?? new EsBrothMixture();
            EsNutrientPoolSet bowlNutrition = brothSlice.TotalNutrition;
            if (!bowlNutrition.HasContents)
            {
                NotifyPlayer(player, "eternalstew:notification-starter-broth-lacks-nutrition");
                return true;
            }

            float maximumUsefulAgeHours = GetMaximumUsefulMaturityHours(api);
            float donorMaturityHours = Math.Min(
                maximumUsefulAgeHours,
                Math.Max(0f, data.WarmAgeHours + data.CoolingHours));
            EsBowlServingPayload payload = new EsBowlServingPayload(
                new EsNutrientPoolSet(),
                brothSlice,
                Array.Empty<ItemStack>(),
                true,
                donorMaturityHours,
                0f,
                data.PreviewLiquidHydration(starterLitres),
                data.HasHydrationData);
            float maxSolidUnits = EsConfig.Current?.MaxIngredientItems ?? 64f;
            if (!payload.IsStructurallyValid(maxSolidUnits, capacityLitres, out string payloadReason))
            {
                api.World.Logger.Error(
                    "[EternalStew] Could not create starter broth payload ({0}).",
                    payloadReason);
                return true;
            }

            float satietyOutputScale = EsConfig.ActiveBowlSatietyOutputScale;
            bool noNutrition = EsConfig.Current?.EnableBowlNutrition == false;
            ItemStack[] servedArray = BuildNutritionPortionStacks(
                bowlNutrition,
                payload.TotalHydrationMass,
                satietyOutputScale,
                noNutrition);
            if (servedArray == null || servedArray.Length == 0)
            {
                api.World.Logger.Error("[EternalStew] Could not create nutrition portions for starter broth.");
                return true;
            }

            ItemStack brothSource = brothSlice.GetDominantSourceStack();
            if (brothSource != null)
            {
                ApplyParticleSources(servedArray, new[] { brothSource });
            }

            AssetLocation brothTexture = EsBrothVisuals.SelectBowlTexture(brothSlice)
                ?? EsBrothVisuals.DefaultTexture.Clone();
            EsVisualDescriptor visualDescriptor = EsVisualSelector.BuildDescriptor(
                Array.Empty<ItemStack>(),
                true,
                false,
                brothTexture);
            Block mealBlock = ResolveFilledStewBowlBlock(emptyBowl);
            if (mealBlock is not IBlockMealContainer mealContainer)
            {
                return true;
            }

            ItemStack starterBowl = new ItemStack(mealBlock, 1);
            mealContainer.SetContents(null, starterBowl, servedArray, 1f);
            float freshHours = EsConfig.Current?.BowlFreshHours ?? 21f;
            float rotHours = EsConfig.Current?.BowlRotHours ?? 3f;
            CapMealContentsOnStack(
                mealContainer,
                starterBowl,
                api.World,
                freshHours,
                rotHours,
                null,
                1f);
            ApplyVisualDescriptor(starterBowl, visualDescriptor);
            ApplyAgeBonusAttributes(starterBowl, data);
            EsBowlServingPayload.SaveToAttributes(starterBowl, payload);
            EsBowlContainerData.SaveToAttributes(starterBowl, bowlContainer);

            float evaluatedSatiety = 0f;
            FoodNutritionProperties[] evaluated = (mealBlock as BlockMeal)
                ?.GetContentNutritionProperties(api.World, new DummySlot(starterBowl), null);
            if (evaluated != null)
            {
                for (int i = 0; i < evaluated.Length; i++)
                {
                    evaluatedSatiety += evaluated[i]?.Satiety ?? 0f;
                }
            }
            float expectedSatiety = GetExpectedEvaluatedSatiety(
                bowlNutrition,
                satietyOutputScale,
                noNutrition);
            if (Math.Abs(evaluatedSatiety - expectedSatiety) > 0.1f)
            {
                api.World.Logger.Error(
                    "[EternalStew] Refusing starter bowl with mismatched nutrition. allocated={0:0.###}, evaluated={1:0.###}",
                    expectedSatiety,
                    evaluatedSatiety);
                return true;
            }

            bowlSlot.TakeOut(1);
            bowlSlot.MarkDirty();
            if (bowlSlot.Empty)
            {
                bowlSlot.Itemstack = starterBowl;
                bowlSlot.MarkDirty();
            }
            else if (!player.InventoryManager.TryGiveItemstack(starterBowl))
            {
                api.World.SpawnItemEntity(starterBowl, player.Entity.Pos.XYZ);
            }

            data.ApplyBowlAllocation(new EsNutrientPoolSet(), starterLitres);
            potBe.MarkStewVisualDirty();
            NotifyPlayer(
                player,
                "eternalstew:notification-starter-drawn",
                starterLitres.ToString("0.##"));
            return true;
        }

        private bool TryServeBowl(BlockEntityEternalStewPot potBe, EsStewData data, ItemSlot bowlSlot, IPlayer player, ItemSlot potSlot = null)
        {
            if (potBe != null && api?.Side == EnumAppSide.Server)
            {
                lock (potBe.InteractionLock)
                {
                    return TryServeBowlInternal(potBe, data, bowlSlot, player, potSlot);
                }
            }

            return TryServeBowlInternal(potBe, data, bowlSlot, player, potSlot);
        }

        private bool TryServeBowlInternal(BlockEntityEternalStewPot potBe, EsStewData data, ItemSlot bowlSlot, IPlayer player, ItemSlot potSlot = null)
        {
            if (data == null || bowlSlot?.Itemstack == null || api == null || player?.InventoryManager == null)
            {
                return false;
            }

            ItemStack bowlStack = bowlSlot.Itemstack;
            if (!CanReceiveStewServing(bowlStack))
            {
                NotifyPlayer(player, "eternalstew:notification-use-empty-or-partial-bowl");
                return true;
            }

            if (!data.HasBowlNutrition)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-empty");
                return false;
            }

            if (potBe?.HasPendingIngredients == true)
            {
                NotifyPlayer(player, "eternalstew:notification-finish-simmering-serving");
                return true;
            }

            if (data.IsRotten)
            {
                NotifyPlayer(player, "eternalstew:notification-stew-spoiled");
                return true;
            }

            if (!CanServeStew(data))
            {
                NotifyPlayer(player, "eternalstew:notification-finish-simmering-serving");
                return true;
            }

            bool refillingPartialBowl = bowlStack.Collectible is IBlockMealContainer;
            EsBowlContainerData bowlContainer = ResolveBowlContainerData(bowlStack);
            float bowlCapacity = bowlContainer?.ServingCapacity ?? 1f;
            float existingQuantity = refillingPartialBowl
                ? GetMealQuantity(bowlStack, bowlCapacity)
                : 0f;
            if (bowlCapacity - existingQuantity <= EsStewData.LiquidEpsilon)
            {
                NotifyPlayer(player, "eternalstew:notification-bowl-full");
                return true;
            }

            EsNutrientPoolSet existingBowlNutrition = refillingPartialBowl
                ? ReadRemainingBowlNutrition(bowlStack)
                : new EsNutrientPoolSet();
            float satietyOutputScale = existingQuantity > EsStewData.LiquidEpsilon
                && bowlStack.Collectible is IBlockMealContainer existingMealContainer
                    ? ReadBowlSatietyOutputScale(existingMealContainer.GetNonEmptyContents(api.World, bowlStack))
                    : EsConfig.ActiveBowlSatietyOutputScale;
            bool noNutrition = existingQuantity > EsStewData.LiquidEpsilon
                && bowlStack.Collectible is IBlockMealContainer existingNutritionContainer
                    ? ReadBowlNoNutrition(existingNutritionContainer.GetNonEmptyContents(api.World, bowlStack))
                    : EsConfig.Current?.EnableBowlNutrition == false;
            float bowlTarget = Math.Max(1f, EsConfig.Current?.BowlSatietyTarget ?? 600f);
            EsNutrientPoolSet bowlNutrition = existingBowlNutrition.Clone();
            EsNutrientPoolSet totalSolidAllocation = new EsNutrientPoolSet();
            float totalBrothNeeded = 0f;
            float outputQuantity = existingQuantity;
            bool brothOnlyServing = !data.HasServings;

            EsBowlServingPayload totalPayload = null;
            float fallbackTotalHydration = refillingPartialBowl
                ? ReadRemainingBowlHydration(bowlStack, existingQuantity)
                : 0f;
            if (refillingPartialBowl)
            {
                EsBowlServingPayload existingPayload = EsBowlServingPayload.FromAttributes(bowlStack, api.World);
                EsBowlServingPayload remainingPayload = existingPayload?.Scaled(existingQuantity);
                totalPayload = remainingPayload?.NutritionMatches(existingBowlNutrition) == true
                    ? remainingPayload
                    : null;
            }

            EsStewData previewData = data.Clone();
            bool brothBlocked = false;
            float minimumBrothRequired = 0f;
            float totalLiquidCapacity = bowlContainer?.LiquidCapacityLitres ?? bowlCapacity;
            float fallbackExistingLiquid = totalLiquidCapacity
                * Math.Max(0f, existingQuantity / bowlCapacity);
            float existingLiquid = totalPayload?.LiquidLitres ?? fallbackExistingLiquid;
            if (!float.IsFinite(existingLiquid) || existingLiquid < 0f)
            {
                existingLiquid = fallbackExistingLiquid;
            }
            float availableLiquidCapacity = Math.Max(
                0f,
                totalLiquidCapacity - Math.Min(totalLiquidCapacity, existingLiquid));
            while (bowlCapacity - outputQuantity > EsStewData.LiquidEpsilon)
            {
                float servingIncrement = Math.Min(1f, bowlCapacity - outputQuantity);
                float mealMultiplier = GetBowlBalancedDietMultiplier(previewData, bowlNutrition, noNutrition);
                float desiredTotalSatiety = bowlTarget * (outputQuantity + servingIncrement)
                    / mealMultiplier;
                float satietyNeeded = Math.Max(0f, desiredTotalSatiety - bowlNutrition.TotalSatiety);
                if (satietyNeeded <= EsStewData.LiquidEpsilon)
                {
                    break;
                }

                if (!TryPreviewServingAllocation(
                    previewData,
                    satietyNeeded,
                    servingIncrement,
                    Math.Max(0f, availableLiquidCapacity - totalBrothNeeded),
                    out EsNutrientPoolSet allocation,
                    out EsNutrientPoolSet brothAllocation,
                    out float brothNeeded,
                    out float requiredBroth))
                {
                    brothBlocked = requiredBroth > 0f;
                    minimumBrothRequired = Math.Max(minimumBrothRequired, requiredBroth);
                    break;
                }

                float allocatedSatiety = allocation.TotalSatiety + brothAllocation.TotalSatiety;
                bool targetReached = allocatedSatiety + 0.1f >= satietyNeeded;
                bool acceptPartialServing = brothOnlyServing
                    || (existingQuantity <= EsStewData.LiquidEpsilon
                        && outputQuantity <= EsStewData.LiquidEpsilon);
                if (!targetReached && !acceptPartialServing)
                {
                    break;
                }

                EsBowlServingPayload servingPayload = BuildServingPayload(previewData, allocation, brothNeeded);
                fallbackTotalHydration += servingPayload.TotalHydrationMass;
                totalPayload = totalPayload == null
                    ? servingPayload
                    : EsBowlServingPayload.Merge(totalPayload, servingPayload);
                for (int i = 0; i < allocation.Pools.Length; i++)
                {
                    totalSolidAllocation.Add(allocation.Pools[i]);
                    bowlNutrition.Add(allocation.Pools[i]);
                }
                for (int i = 0; i < brothAllocation.Pools.Length; i++)
                {
                    bowlNutrition.Add(brothAllocation.Pools[i]);
                }

                totalBrothNeeded += brothNeeded;
                outputQuantity += servingIncrement;
                previewData.ApplyBowlAllocation(allocation, brothNeeded);
                if (!targetReached && !brothOnlyServing)
                {
                    break;
                }
            }

            if (outputQuantity - existingQuantity <= EsStewData.LiquidEpsilon)
            {
                if (brothBlocked)
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-serving-more-broth-required",
                        minimumBrothRequired.ToString("0.##"));
                }
                else if (bowlNutrition.TotalSatiety >= bowlTarget * bowlCapacity
                    / GetBowlBalancedDietMultiplier(previewData, bowlNutrition, noNutrition)
                    - EsStewData.LiquidEpsilon)
                {
                    NotifyPlayer(player, "eternalstew:notification-bowl-full");
                }
                return false;
            }

            float inverseQuantity = 1f / outputQuantity;
            EsNutrientPoolSet perServingNutrition = bowlNutrition.Scaled(inverseQuantity);
            EsBowlServingPayload outputPayload = totalPayload?.Scaled(inverseQuantity);
            float payloadMaxSolidUnits = EsConfig.Current?.MaxIngredientItems ?? 64f;
            if (outputPayload?.NutritionMatches(perServingNutrition) != true
                || !outputPayload.IsStructurallyValid(
                    payloadMaxSolidUnits,
                    capacityLitres,
                    out _))
            {
                outputPayload = null;
            }

            float perServingHydration = outputPayload?.HasHydrationData == true
                ? outputPayload.TotalHydrationMass
                : fallbackTotalHydration * inverseQuantity;
            ItemStack[] servedArray = BuildNutritionPortionStacks(
                perServingNutrition,
                perServingHydration,
                satietyOutputScale,
                noNutrition);
            if (servedArray == null || servedArray.Length == 0)
            {
                api.World.Logger.Error("[EternalStew] Could not create internal nutrition portions for a served bowl.");
                return false;
            }

            ItemStack[] selectedVisuals = EsStewServingMath.SelectVisualIngredients(api.World, data.VisualIngredients, 4);
            ItemStack[] particleSources = selectedVisuals;
            if (brothOnlyServing && particleSources.Length == 0)
            {
                ItemStack brothSource = data.BrothMixture?.GetDominantSourceStack();
                particleSources = brothSource == null ? Array.Empty<ItemStack>() : new[] { brothSource };
            }
            ApplyParticleSources(servedArray, particleSources);

            EsVisualDescriptor visualDescriptor = EsVisualDescriptor.FromAttributes(bowlStack.Attributes);
            if (visualDescriptor?.HasRenderableContents != true)
            {
                AssetLocation brothTexture = brothOnlyServing
                    ? EsBrothVisuals.SelectBowlTexture(data.BrothMixture) ?? EsBrothVisuals.DefaultTexture.Clone()
                    : null;
                visualDescriptor = EsVisualSelector.BuildDescriptor(selectedVisuals, true, false, brothTexture);
            }

            Block mealBlock = ResolveFilledStewBowlBlock(bowlStack);
            if (mealBlock == null)
            {
                return false;
            }

            ItemStack stewBowlStack = new ItemStack(mealBlock, 1);
            IBlockMealContainer blockMealContainer = mealBlock as IBlockMealContainer;
            if (blockMealContainer != null)
            {
                IAttribute preservedContentTransition = refillingPartialBowl
                    ? FindOldestPerishTransition(bowlStack)
                    : null;
                ApplyTransitionState(servedArray, preservedContentTransition);
                blockMealContainer.SetContents(null, stewBowlStack, servedArray, outputQuantity);
                if (preservedContentTransition == null)
                {
                    float freshHours = EsConfig.Current?.BowlFreshHours ?? 21f;
                    float rotHours = EsConfig.Current?.BowlRotHours ?? 3f;
                    CapMealContentsOnStack(blockMealContainer, stewBowlStack, api.World, freshHours, rotHours, null, outputQuantity);
                }
                else if (bowlStack.Attributes?["transitionstate"] is IAttribute bowlTransition)
                {
                    stewBowlStack.Attributes["transitionstate"] = bowlTransition.Clone();
                }
                ApplyVisualDescriptor(stewBowlStack, visualDescriptor);
                ApplyAgeBonusAttributes(stewBowlStack, data);
                EsBowlServingPayload.SaveToAttributes(stewBowlStack, outputPayload);
                EsBowlContainerData.SaveToAttributes(stewBowlStack, bowlContainer);

                if (EsDebugFlags.LogDebug)
                {
                    api.World.Logger.Notification("[EternalStew] Serve bowl descriptor layout={0}", visualDescriptor?.Layout.ToString() ?? "(null)");
                }
            }

            float bowlSatVanilla = 0f;
            var bm = mealBlock as BlockMeal;
            var props = bm?.GetContentNutritionProperties(api.World, new DummySlot(stewBowlStack), null);
            if (props != null)
            {
                for (int i = 0; i < props.Length; i++)
                {
                    bowlSatVanilla += props[i]?.Satiety ?? 0f;
                }
            }

            float expectedBowlSatiety = GetExpectedEvaluatedSatiety(
                perServingNutrition,
                satietyOutputScale,
                noNutrition);
            if (Math.Abs(bowlSatVanilla - expectedBowlSatiety) > 0.1f)
            {
                api.World.Logger.Error(
                    "[EternalStew] Refusing bowl with mismatched nutrition. allocated={0:0.###}, vanilla={1:0.###}",
                    expectedBowlSatiety,
                    bowlSatVanilla);
                return false;
            }

            bowlSlot.TakeOut(1);
            bowlSlot.MarkDirty();

            bool placed = false;
            if (bowlSlot.Empty)
            {
                bowlSlot.Itemstack = stewBowlStack;
                bowlSlot.MarkDirty();
                placed = true;
            }

            if (!placed)
            {
                if (player.InventoryManager.TryGiveItemstack(stewBowlStack))
                {
                    placed = true;
                }
                else
                {
                    api.World.SpawnItemEntity(stewBowlStack, player.Entity.Pos.XYZ);
                    placed = true;
                }
            }

            if (!placed) return false;

            data.ApplyBowlAllocation(totalSolidAllocation, totalBrothNeeded);
            potBe?.MarkStewVisualDirty();

            if (potSlot != null)
            {
                SaveStewData(potSlot.Itemstack, data);
                potSlot.MarkDirty();
            }

            return true;
        }

        private EsBowlServingPayload BuildServingPayload(
            EsStewData data,
            EsNutrientPoolSet solidAllocation,
            float brothLitres)
        {
            EsBrothMixture brothSlice = data?.BrothMixture?.PreviewSlice(brothLitres)
                ?? new EsBrothMixture();
            float availableSolidUnits = Math.Max(0f, data?.TotalSolidContentUnits ?? 0f);
            float visualFraction = availableSolidUnits > EsStewData.LiquidEpsilon
                ? Math.Min(1f, Math.Max(0f, solidAllocation.TotalSolidContentUnits / availableSolidUnits))
                : 0f;
            ItemStack[] visualSlice = EsStewServingMath.ScaleVisualCatalog(
                data?.VisualIngredients,
                visualFraction);
            return new EsBowlServingPayload(
                solidAllocation,
                brothSlice,
                visualSlice,
                false,
                0f,
                data?.PreviewSolidHydration(solidAllocation.TotalSolidContentUnits) ?? 0f,
                data?.PreviewLiquidHydration(brothLitres) ?? 0f,
                data?.HasHydrationData == true);
        }

        private bool TryPreviewServingAllocation(
            EsStewData data,
            float satietyNeeded,
            float servingFraction,
            float maximumBrothLitres,
            out EsNutrientPoolSet solidAllocation,
            out EsNutrientPoolSet brothAllocation,
            out float brothNeeded,
            out float minimumBrothRequired)
        {
            solidAllocation = new EsNutrientPoolSet();
            brothAllocation = new EsNutrientPoolSet();
            brothNeeded = 0f;
            minimumBrothRequired = 0f;
            if (data == null || satietyNeeded <= EsStewData.LiquidEpsilon)
            {
                return false;
            }
            maximumBrothLitres = Math.Max(0f, maximumBrothLitres);
            if (maximumBrothLitres <= EsStewData.LiquidEpsilon)
            {
                return false;
            }

            if (!data.HasServings)
            {
                float liquidSatietyPerLitre = data.BaseLiquidLitres > EsStewData.LiquidEpsilon
                    ? data.LiquidSatietyMass / data.BaseLiquidLitres
                    : 0f;
                if (liquidSatietyPerLitre <= EsStewData.LiquidEpsilon)
                {
                    return false;
                }

                float litresForTarget = satietyNeeded / liquidSatietyPerLitre;
                float servingLimit = EsStewBalance.BrothOnlyMaxLitresPerBowl
                    * Math.Max(0f, servingFraction);
                servingLimit = Math.Min(servingLimit, maximumBrothLitres);
                brothNeeded = Math.Min(data.BaseLiquidLitres, Math.Min(servingLimit, litresForTarget));
            }
            else
            {
                float fullPairedSatiety = GetFullPairedSatiety(data);
                if (fullPairedSatiety <= EsStewData.LiquidEpsilon)
                {
                    return false;
                }

                float allocationFraction = Math.Min(1f, satietyNeeded / fullPairedSatiety);
                solidAllocation = data.NutrientPools.Scaled(allocationFraction);
                brothNeeded = solidAllocation.TotalSolidContentUnits
                    * EsStewBalance.BrothLitresPerSolidContentUnit;
                if (brothNeeded > maximumBrothLitres)
                {
                    float bowlFitFraction = maximumBrothLitres / brothNeeded;
                    solidAllocation = solidAllocation.Scaled(bowlFitFraction);
                    brothNeeded = maximumBrothLitres;
                }

                float brothAfter = data.BaseLiquidLitres - brothNeeded;
                if (data.BaseLiquidLitres + 0.0001f < brothNeeded
                    || brothAfter < EsStewBalance.BrothFloorLitres - 0.0001f)
                {
                    minimumBrothRequired = brothNeeded + EsStewBalance.BrothFloorLitres;
                    return false;
                }
            }

            if (brothNeeded <= EsStewData.LiquidEpsilon && !solidAllocation.HasContents)
            {
                return false;
            }

            brothAllocation = data.BrothMixture?.PreviewNutrition(brothNeeded)
                ?? new EsNutrientPoolSet();
            return solidAllocation.TotalSatiety + brothAllocation.TotalSatiety
                > EsStewData.LiquidEpsilon;
        }

        private float GetMealQuantity(ItemStack mealStack, float maximumQuantity)
        {
            if (mealStack?.Collectible is not IBlockMealContainer mealContainer) return 0f;
            try
            {
                return GameMath.Clamp(
                    mealContainer.GetQuantityServings(api.World, mealStack),
                    0f,
                    Math.Max(EsStewData.LiquidEpsilon, maximumQuantity));
            }
            catch
            {
                return 0f;
            }
        }

        private EsNutrientPoolSet ReadRemainingBowlNutrition(ItemStack bowlStack)
        {
            EsNutrientPoolSet result = new EsNutrientPoolSet();
            if (bowlStack?.Collectible is not IBlockMealContainer mealContainer) return result;

            float maximumQuantity = ResolveBowlContainerData(bowlStack)?.ServingCapacity ?? 1f;
            float quantity = GameMath.Clamp(
                mealContainer.GetQuantityServings(api.World, bowlStack),
                0f,
                maximumQuantity);
            ItemStack[] contents = mealContainer.GetNonEmptyContents(api.World, bowlStack) ?? Array.Empty<ItemStack>();
            for (int i = 0; i < contents.Length; i++)
            {
                ItemStack content = contents[i];
                if (content == null) continue;

                if (ItemEternalStewNutritionPortion.TryReadExact(content, out EsNutrientPool exact))
                {
                    result.Add(exact.Scaled(quantity));
                    continue;
                }

                ItemStack probe = content.Clone();
                probe.StackSize = 1;
                FoodNutritionProperties[] nutrition = EsMealMultiplier.GetIngredientNutrition(
                    api.World, probe, null);
                for (int j = 0; j < nutrition.Length; j++)
                {
                    result.AddNutritionMass(
                        nutrition[j],
                        Math.Max(0f, content.StackSize * quantity),
                        j == nutrition.Length - 1
                            ? Math.Max(0f, content.StackSize * quantity)
                            : 0f);
                }
            }
            return result;
        }

        private float ReadRemainingBowlHydration(ItemStack bowlStack, float quantity)
        {
            if (!EsHydrationCompat.Enabled
                || bowlStack?.Collectible is not IBlockMealContainer mealContainer)
            {
                return 0f;
            }

            try
            {
                ItemStack[] contents = mealContainer.GetNonEmptyContents(api.World, bowlStack)
                    ?? Array.Empty<ItemStack>();
                return EsHydrationCompat.CalculateContentHydration(contents)
                    * Math.Max(0f, quantity);
            }
            catch
            {
                return 0f;
            }
        }

        private ItemStack[] BuildNutritionPortionStacks(
            EsNutrientPoolSet nutrition,
            float hydrationMass,
            float satietyOutputScale,
            bool noNutrition)
        {
            if (nutrition == null) return Array.Empty<ItemStack>();
            List<ItemStack> stacks = new List<ItemStack>();
            float balancedDietMultiplier = EsConfig.Current?.EnableCookedMealMultiplier == false
                ? EsMealMultiplier.GetBalancedDietMultiplier(nutrition, noNutrition)
                : 1f;
            for (int i = 0; i < nutrition.Pools.Length; i++)
            {
                EsNutrientPool pool = nutrition.Pools[i];
                if (!pool.HasNutrition) continue;
                ItemStack stack = ItemEternalStewNutritionPortion.Create(api.World, pool);
                if (stack != null)
                {
                    ItemEternalStewNutritionPortion.SetBalancedDietMultiplier(
                        stack,
                        balancedDietMultiplier);
                    ItemEternalStewNutritionPortion.SetSatietyOutputScale(stack, satietyOutputScale);
                    ItemEternalStewNutritionPortion.SetNoNutrition(stack, noNutrition);
                    stacks.Add(stack);
                }
            }
            if (stacks.Count > 0 && Math.Abs(hydrationMass) > EsStewData.LiquidEpsilon)
            {
                ItemEternalStewNutritionPortion.SetHydration(stacks[0], hydrationMass);
            }
            return stacks.ToArray();
        }

        private static float GetExpectedEvaluatedSatiety(
            EsNutrientPoolSet nutrition,
            float outputScale,
            bool noNutrition)
        {
            float balancedDietMultiplier = EsConfig.Current?.EnableCookedMealMultiplier == false
                ? 1f
                : EsMealMultiplier.GetBalancedDietMultiplier(nutrition, noNutrition);
            return (nutrition?.TotalSatiety ?? 0f) * outputScale * balancedDietMultiplier;
        }

        private static float ReadBowlSatietyOutputScale(ItemStack[] contents)
        {
            if (contents != null)
            {
                for (int i = 0; i < contents.Length; i++)
                {
                    if (ItemEternalStewNutritionPortion.TryGetSatietyOutputScale(contents[i], out float scale))
                    {
                        return scale;
                    }
                }
            }

            return 1f;
        }

        private static bool ReadBowlNoNutrition(ItemStack[] contents)
        {
            if (contents != null)
            {
                for (int i = 0; i < contents.Length; i++)
                {
                    if (ItemEternalStewNutritionPortion.TryReadExact(contents[i], out _))
                    {
                        return ItemEternalStewNutritionPortion.IsNoNutrition(contents[i]);
                    }
                }
            }

            return EsConfig.Current?.EnableBowlNutrition == false;
        }

        internal static float GetBowlBalancedDietMultiplier(
            EsStewData data,
            EsNutrientPoolSet existingBowlNutrition,
            bool? noNutrition = null)
        {
            if (EsConfig.Current?.EnableCookedMealMultiplier == false) return 1f;

            EsNutrientPoolSet available = new EsNutrientPoolSet();
            void AddPools(EsNutrientPoolSet source)
            {
                if (source == null) return;
                for (int i = 0; i < source.Pools.Length; i++)
                {
                    available.Add(source.Pools[i]);
                }
            }

            AddPools(existingBowlNutrition);
            AddPools(data?.NutrientPools);
            AddPools(data?.BrothMixture?.TotalNutrition);
            return EsMealMultiplier.GetBalancedDietMultiplier(
                available,
                noNutrition ?? EsConfig.Current?.EnableBowlNutrition == false);
        }

        private IAttribute FindOldestPerishTransition(ItemStack bowlStack)
        {
            if (bowlStack?.Collectible is not IBlockMealContainer mealContainer) return null;
            ItemStack[] contents = mealContainer.GetNonEmptyContents(api.World, bowlStack) ?? Array.Empty<ItemStack>();
            IAttribute oldest = null;
            float highestLevel = -1f;

            for (int i = 0; i < contents.Length; i++)
            {
                ItemStack content = contents[i];
                if (content?.Attributes?["transitionstate"] is not IAttribute transition) continue;
                TransitionState state = content.Collectible.UpdateAndGetTransitionState(
                    api.World,
                    new DummySlot(content),
                    EnumTransitionType.Perish);
                float level = state?.TransitionLevel ?? 0f;
                if (level >= highestLevel)
                {
                    highestLevel = level;
                    oldest = transition.Clone();
                }
            }
            return oldest;
        }

        private static void ApplyTransitionState(ItemStack[] stacks, IAttribute transition)
        {
            if (stacks == null || transition == null) return;
            for (int i = 0; i < stacks.Length; i++)
            {
                if (stacks[i] == null) continue;
                stacks[i].Attributes["transitionstate"] = transition.Clone();
            }
        }

        private static void ApplyParticleSources(ItemStack[] portions, ItemStack[] visualSources)
        {
            if (portions == null || visualSources == null || visualSources.Length == 0) return;
            for (int i = 0; i < portions.Length; i++)
            {
                ItemEternalStewNutritionPortion.SetParticleSource(portions[i], visualSources[i % visualSources.Length]);
            }
        }

        private static bool CanServeStew(EsStewData data)
        {
            if (data == null || !data.HasBowlNutrition || data.State == EsStewState.Simmering)
            {
                return false;
            }

            bool ready = !data.HasServings
                || data.State == EsStewState.Cooked
                || data.State == EsStewState.KeptWarm
                || data.State == EsStewState.Cooling;
            return ready && GetFullPairedSatiety(data) > EsStewData.LiquidEpsilon;
        }

        internal static float GetFullPairedSatiety(EsStewData data)
        {
            if (data == null) return 0f;
            if (!data.HasServings) return data.HasNutritiousBroth ? data.LiquidSatietyMass : 0f;

            float liquidLitres = data.BaseLiquidLitres;
            float liquidSatietyPerLitre = liquidLitres > EsStewData.LiquidEpsilon
                ? data.LiquidSatietyMass / liquidLitres
                : 0f;
            float pairedLiquidLitres = data.TotalSolidContentUnits * EsStewBalance.BrothLitresPerSolidContentUnit;
            return Math.Max(0f, data.SolidSatietyMass + pairedLiquidLitres * liquidSatietyPerLitre);
        }

        internal static float GetCurrentlyServeableSatiety(EsStewData data)
        {
            float fullPairedSatiety = GetFullPairedSatiety(data);
            if (fullPairedSatiety <= EsStewData.LiquidEpsilon) return 0f;
            if (!data.HasServings) return fullPairedSatiety;

            float pairedLiquidLitres = data.TotalSolidContentUnits * EsStewBalance.BrothLitresPerSolidContentUnit;
            if (pairedLiquidLitres <= EsStewData.LiquidEpsilon) return fullPairedSatiety;

            float removableLitres = Math.Max(0f, data.BaseLiquidLitres - EsStewBalance.BrothFloorLitres);
            float serveableFraction = Math.Min(1f, removableLitres / pairedLiquidLitres);
            return Math.Max(0f, fullPairedSatiety * serveableFraction);
        }

        private Block ResolveFilledStewBowlBlock(ItemStack emptyBowlStack)
        {
            string color = emptyBowlStack?.Collectible?.Variant?["color"];
            if (string.IsNullOrWhiteSpace(color))
            {
                string path = emptyBowlStack?.Collectible?.Code?.Path ?? string.Empty;
                string[] parts = path.Split('-');
                if (parts.Length >= 3)
                {
                    color = parts[1];
                }
            }

            if (string.IsNullOrWhiteSpace(color))
            {
                color = "earthyorange";
            }

            Block mealBlock = api?.World?.GetBlock(new AssetLocation("eternalstew", $"bowl-{color}-meal"));
            return mealBlock
                ?? api?.World?.GetBlock(new AssetLocation("eternalstew", "bowl-earthyorange-meal"));
        }

        private EsBowlContainerData ResolveBowlContainerData(ItemStack bowlStack)
        {
            EsBowlContainerData saved = EsBowlContainerData.FromAttributes(bowlStack, api?.World, true);
            if (saved != null)
            {
                return saved;
            }

            return EsBowlContainerData.TryCreate(api?.World, bowlStack, out EsBowlContainerData created)
                ? created
                : null;
        }

        private void ApplyVisualDescriptor(ItemStack bowlStack, EsVisualDescriptor descriptor)
        {
            if (bowlStack == null)
            {
                return;
            }

            EsVisualDescriptor.SaveToAttributes(bowlStack, descriptor);
            bowlStack.Attributes?.RemoveAttribute("esVisualStacks");
            bowlStack.Attributes?.RemoveAttribute("esVisualRecipe");
        }

        private void CapMealContentsOnStack(IBlockMealContainer mealcont, ItemStack bowlStack, IWorldAccessor world, float freshHours, float rotHours, string recipeCode = null, float? quantityServingsOverride = null)
        {
            if (mealcont == null || bowlStack == null || world == null || freshHours + rotHours <= 0f) return;
            ItemStack[] stacks = mealcont.GetNonEmptyContents(world, bowlStack);
            if (stacks == null || stacks.Length == 0) return;

            CapStacksPerishState(stacks, world, freshHours, rotHours);

            string code = !string.IsNullOrEmpty(recipeCode) ? recipeCode : mealcont.GetRecipeCode(world, bowlStack);
            float quantity = quantityServingsOverride ?? mealcont.GetQuantityServings(world, bowlStack);
            if (quantity <= 0f) quantity = 1f;

            mealcont.SetContents(code, bowlStack, stacks, quantity);
            // Ensure the bowl stack itself uses our capped perish profile for tooltips and spoilage.
            SetShortPerishProfile(bowlStack, world, freshHours, rotHours);
        }

        private void CapStacksPerishState(ItemStack[] stacks, IWorldAccessor world, float freshHours, float rotHours)
        {
            if (stacks == null || world == null || freshHours + rotHours <= 0f) return;
            for (int i = 0; i < stacks.Length; i++)
            {
                ItemStack stack = stacks[i];
                if (stack == null) continue;

                SetShortPerishProfile(stack, world, freshHours, rotHours);
            }
        }

        private void SetShortPerishProfile(ItemStack stack, IWorldAccessor world, float freshHours, float rotHours)
        {
            if (stack == null || world == null || freshHours + rotHours <= 0f) return;

            float targetFresh = Math.Max(0f, freshHours);
            float targetRot = Math.Max(0f, rotHours);
            float total = targetFresh + targetRot;
            if (total <= 0f) return;

            // Force a fresh start (no elapsed spoilage) with a short total duration on the content stack itself.
            TransitionableProperties shortProps = new TransitionableProperties
            {
                FreshHours = new NatFloat(targetFresh, 0f, EnumDistribution.UNIFORM),
                TransitionHours = new NatFloat(targetRot, 0f, EnumDistribution.UNIFORM),
                Type = EnumTransitionType.Perish
            };
            CollectibleObject.CarryOverFreshness(api, new DummySlot(stack), stack, shortProps);

            if (EsDebugFlags.LogDebug)
            {
                TransitionState eval = stack.Collectible.UpdateAndGetTransitionState(world, new DummySlot(stack), EnumTransitionType.Perish);
                float level = eval?.TransitionLevel ?? 0f;
                world.Logger.Notification(
                    "[EternalStew][Cap] stack={0} fresh={1:0.###}h rot={2:0.###}h total={3:0.###} level={4:0.###}",
                    stack.Collectible?.Code?.ToShortString() ?? "(null)",
                    targetFresh, targetRot, total, level
                );
            }
        }

        private bool TryAddLiquidToPlacedPot(BlockEntityEternalStewPot potBe, ItemSlot handSlot, IPlayer player)
        {
            if (potBe?.Stew == null || handSlot?.Itemstack == null)
            {
                return false;
            }

            if (!EsLiquidRules.TryResolveProvidedLiquid(
                api?.World,
                handSlot.Itemstack,
                out EsResolvedLiquid providerLiquid))
            {
                return false;
            }

            if (api?.Side != EnumAppSide.Server)
            {
                // Let the server perform full validation; client-side checks can miss container contents.
                return true;
            }

            BlockEntityEternalStewStove stove = api?.World?.BlockAccessor?.GetBlockEntity(potBe.Pos.DownCopy()) as BlockEntityEternalStewStove;
            if (stove == null)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-needs-stove");
                return true;
            }

            lock (potBe.InteractionLock)
            {
                EsStewData data = potBe.Stew;
                float baseline = Math.Max(0f, data.BaseLiquidLitres);
                float neededLitres = Math.Max(0f, capacityLitres - baseline);
                const float epsilon = 0.0001f;

                if (neededLitres <= epsilon)
                {
                    NotifyPlayer(player, "eternalstew:notification-pot-liquid-capacity");
                    return true;
                }

                ItemStack drained = DrainSingleLiquidPortion(handSlot, out ItemStack emptyReturn, Math.Min(1f, neededLitres));
                if (drained == null)
                {
                    NotifyPlayer(player, "eternalstew:notification-pot-liquid-capacity");
                    return true;
                }

                float addedLitres = GetPortionLitres(drained);
                if (addedLitres <= 0f)
                {
                    return true;
                }
                EsResolvedLiquid resolved = EsLiquidRules.TryResolveContent(api?.World, drained, out EsResolvedLiquid drainedLiquid)
                    ? drainedLiquid
                    : providerLiquid;

                data.BrothMixture ??= new EsBrothMixture();
                data.BrothMixture.AddCategoryNutrition(drained, addedLitres, resolved.NutritionPerLitre);
                if (EsHydrationCompat.Enabled)
                {
                    data.AddHydrationContribution(
                        0f,
                        EsHydrationCompat.GetSourceHydration(drained) * addedLitres);
                }
                else
                {
                    data.InvalidateHydrationData();
                }
                data.HasBaseLiquid = data.BaseLiquidLitres > EsStewData.LiquidEpsilon || data.HasServings;
                ApplyLiquidAddedState(data);
                potBe.MarkStewVisualDirty();

                HandleEmptyReturn(emptyReturn, handSlot, player);

                PlayLiquidPourSound(resolved, player);
                return true;
            }
        }

        private bool TryAddIngredientToPlacedPot(BlockEntityEternalStewPot potBe, ItemSlot handSlot, IPlayer player)
        {
            if (potBe?.Stew == null || handSlot?.Itemstack == null)
            {
                return false;
            }

            if (api?.Side != EnumAppSide.Server)
            {
                // Let the server run the authoritative checks and send rejection reasons.
                // Client-side nutrition probes can fail for otherwise valid vanilla foods.
                return true;
            }

            BlockEntityEternalStewStove stove = api?.World?.BlockAccessor?.GetBlockEntity(potBe.Pos.DownCopy()) as BlockEntityEternalStewStove;
            if (stove == null)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-needs-stove");
                return true;
            }

            lock (potBe.InteractionLock)
            {
                EsStewData data = potBe.Stew;
                bool atSimmer = stove.CurrentTemperatureC >= SimmerTempC - 0.001f;
                bool atKeepWarm = stove.CurrentTemperatureC >= KeptWarmTempC - 0.001f;
                bool isLit = stove.IsBurning;
                bool freshCook = !data.HasServings;
                bool heatOk = freshCook ? atSimmer : (atKeepWarm || isLit);
                if (!CanAddIngredients(data, heatOk, out string gateKey, out object[] gateArgs))
                {
                    if (!string.IsNullOrEmpty(gateKey))
                    {
                        NotifyPlayer(player, gateKey, gateArgs);
                    }
                    return true;
                }

                if (IsBlockedIngredient(handSlot.Itemstack) || IsContainerIngredient(handSlot.Itemstack))
                {
                    NotifyPlayer(player, "eternalstew:notification-ingredient-rejected");
                    return true;
                }

                if (!EsStewBalance.TryResolveStewIngredient(handSlot.Itemstack, api.World, player?.Entity as EntityAgent, out _, out EsResolvedIngredient resolved, out string reasonCode))
                {
                    string failureKey = GetIngredientFailureKey(reasonCode);
                    if (!string.IsNullOrEmpty(failureKey)) NotifyPlayer(player, failureKey);
                    return true;
                }

                float pendingUnits = potBe.PendingIngredientUnits;
                float existingUnits = data.TotalSolidContentUnits;
                float maxUnits = EsConfig.Current?.MaxIngredientItems ?? 64f;
                float freeUnits = Math.Max(0f, maxUnits - pendingUnits - existingUnits);
                if (freeUnits < 1f)
                {
                    NotifyPlayer(player, "eternalstew:notification-pot-solid-capacity");
                    return true;
                }

                int transferable = Math.Min(handSlot.Itemstack.StackSize, 1);
                if (transferable <= 0)
                {
                    NotifyPlayer(player, "eternalstew:notification-pot-solid-capacity");
                    return true;
                }

                ItemStack moved = handSlot.Itemstack.Clone();
                moved.StackSize = transferable;
                EsStewBalance.ApplyResolvedMetadata(moved, resolved);

                if (!potBe.AddPendingIngredient(moved))
                {
                    NotifyPlayer(player, "eternalstew:notification-pot-solid-capacity");
                    return true;
                }

                handSlot.TakeOut(transferable);
                handSlot.MarkDirty();

                data.State = EsStewState.Raw;
                data.SimmerTimeSeconds = 0f;
                data.IsHot = stove.CurrentTemperatureC >= SimmerTempC - 0.1f;
                data.IsLit = stove.IsBurning;
                data.TargetTempF = SimmerTempC;

                potBe.MarkStewVisualDirty();

                return true;
            }
        }

        private bool TryAddPreparedMealToPlacedPot(
            BlockEntityEternalStewPot potBe,
            ItemSlot handSlot,
            IPlayer player)
        {
            if (potBe?.Stew == null || handSlot?.Itemstack == null
                || !EsPreparedMealResolver.IsCandidate(handSlot.Itemstack))
            {
                return false;
            }

            if (api?.Side != EnumAppSide.Server)
            {
                return true;
            }

            BlockEntityEternalStewStove stove = api.World.BlockAccessor
                .GetBlockEntity(potBe.Pos.DownCopy()) as BlockEntityEternalStewStove;
            if (stove == null)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-needs-stove");
                return true;
            }

            lock (potBe.InteractionLock)
            {
                if (!EsPreparedMealResolver.TryResolve(
                    api.World,
                    handSlot,
                    player?.Entity as EntityAgent,
                    out EsPreparedMealContribution contribution,
                    out string reasonCode))
                {
                    NotifyPreparedMealFailure(player, reasonCode);
                    return true;
                }

                EsStewData data = potBe.Stew;
                bool atSimmer = stove.CurrentTemperatureC >= SimmerTempC - 0.001f;
                bool atKeepWarm = stove.CurrentTemperatureC >= KeptWarmTempC - 0.001f;
                bool freshCook = !data.HasServings;
                bool heatOk = freshCook ? atSimmer : (atKeepWarm || stove.IsBurning);
                if (!CanAddIngredients(data, heatOk, out string gateKey, out object[] gateArgs))
                {
                    NotifyPlayer(player, gateKey, gateArgs);
                    return true;
                }

                float existingUnits = data.TotalSolidContentUnits;
                float pendingUnits = potBe.PendingIngredientUnits;
                float maxUnits = EsConfig.Current?.MaxIngredientItems ?? 64f;
                float freeUnits = Math.Max(0f, maxUnits - existingUnits - pendingUnits);
                if (contribution.SolidContentUnits > freeUnits + EsStewData.LiquidEpsilon)
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-prepared-solid-capacity",
                        contribution.SolidContentUnits.ToString("0.##"),
                        freeUnits.ToString("0.##"));
                    return true;
                }

                float liquidAfter = data.BaseLiquidLitres + contribution.LiquidLitres;
                if (liquidAfter > capacityLitres + EsStewData.LiquidEpsilon)
                {
                    float freeLitres = Math.Max(0f, capacityLitres - data.BaseLiquidLitres);
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-prepared-liquid-capacity",
                        contribution.LiquidLitres.ToString("0.##"),
                        freeLitres.ToString("0.##"));
                    return true;
                }

                EsStewData updated = data.Clone();
                updated.BrothMixture ??= new EsBrothMixture();
                updated.BrothMixture.Add(contribution.Broth);
                updated.AddSolidContribution(contribution.SolidNutrition);
                if (contribution.HasHydrationData)
                {
                    updated.AddHydrationContribution(
                        contribution.SolidHydrationMass,
                        contribution.LiquidHydrationMass);
                }
                else
                {
                    updated.InvalidateHydrationData();
                }
                updated.VisualIngredients = EsStewServingMath.BlendVisualCatalog(
                    updated.VisualIngredients,
                    contribution.VisualIngredients,
                    16);
                ApplyPreparedMealAddedState(updated, stove, potBe.HasPendingIngredients);

                if (!ConsumePreparedMealSource(handSlot, player, contribution))
                {
                    return true;
                }

                if (EsDebugFlags.LogDebug)
                {
                    api.World.Logger.Notification(
                        "[EternalStew] Added prepared meal kind={0} servings={1:0.###} solidUnits={2:0.###} liquidLitres={3:0.###} satiety={4:0.###}",
                        contribution.Kind,
                        contribution.SourceServings,
                        contribution.SolidContentUnits,
                        contribution.LiquidLitres,
                        contribution.TotalSatiety);
                }

                potBe.SetStew(updated);
                return true;
            }
        }

        private bool TryAddEternalStewBowlToPlacedPot(
            BlockEntityEternalStewPot potBe,
            ItemSlot handSlot,
            IPlayer player)
        {
            ItemStack bowlStack = handSlot?.Itemstack;
            if (potBe?.Stew == null || bowlStack == null
                || !EsPreparedMealResolver.IsEternalStewBowl(bowlStack))
            {
                return false;
            }

            if (api?.Side != EnumAppSide.Server)
            {
                return true;
            }

            BlockEntityEternalStewStove stove = api.World.BlockAccessor
                .GetBlockEntity(potBe.Pos.DownCopy()) as BlockEntityEternalStewStove;
            if (stove == null)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-needs-stove");
                return true;
            }

            lock (potBe.InteractionLock)
            {
                if (bowlStack.Collectible is not IBlockMealContainer mealContainer)
                {
                    return true;
                }

                float quantity;
                ItemStack[] contents;
                try
                {
                    quantity = mealContainer.GetQuantityServings(api.World, bowlStack);
                    if (!float.IsFinite(quantity))
                    {
                        throw new InvalidOperationException("Non-finite meal quantity.");
                    }
                    float bowlCapacity = ResolveBowlContainerData(bowlStack)?.ServingCapacity ?? 1f;
                    quantity = GameMath.Clamp(quantity, 0f, bowlCapacity);
                    contents = mealContainer.GetNonEmptyContents(api.World, bowlStack)
                        ?? Array.Empty<ItemStack>();
                }
                catch
                {
                    return true;
                }

                if (quantity <= EsStewData.LiquidEpsilon || contents.Length == 0)
                {
                    return true;
                }

                if (!TryGetHighestPerishTransitionLevel(
                    contents,
                    handSlot.Inventory,
                    out float spoilageLevel))
                {
                    return true;
                }
                if (!IsReintegrationSpoilageAllowed(spoilageLevel))
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-food-too-spoiled",
                        (EsStewBalance.MaxReintegrationSpoilageLevel * 100f).ToString("0.#"));
                    return true;
                }

                bool contentsRotten;
                try
                {
                    contentsRotten = MealMeshCache.ContentsRotten(contents);
                }
                catch
                {
                    return true;
                }
                if (contentsRotten)
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-food-too-spoiled",
                        (EsStewBalance.MaxReintegrationSpoilageLevel * 100f).ToString("0.#"));
                    return true;
                }

                EsBowlServingPayload fullPayload = EsBowlServingPayload.FromAttributes(
                    bowlStack,
                    api.World);
                if (fullPayload == null)
                {
                    NotifyPlayer(player, "eternalstew:notification-bowl-legacy-payload");
                    return true;
                }
                EsBowlServingPayload contribution = fullPayload.Scaled(quantity);
                float maxSolidUnits = EsConfig.Current?.MaxIngredientItems ?? 64f;
                if (!contribution.IsStructurallyValid(
                    maxSolidUnits,
                    capacityLitres,
                    out _))
                {
                    return true;
                }

                if (!TryReadExactEternalBowlNutrition(
                    contents,
                    quantity,
                    out EsNutrientPoolSet exactNutrition)
                    || !contribution.NutritionMatches(exactNutrition))
                {
                    return true;
                }

                if (!TryReadEvaluatedEternalBowlNutrition(
                    bowlStack,
                    quantity,
                    player?.Entity as EntityAgent,
                    ReadBowlSatietyOutputScale(contents),
                    out EsNutrientPoolSet evaluatedNutrition,
                    out string nutritionReason))
                {
                    if (nutritionReason == "harmful")
                    {
                        NotifyPlayer(player, "eternalstew:notification-bowl-harmful");
                    }
                    return true;
                }

                if (!contribution.TryApplyNutritionTarget(evaluatedNutrition, out _))
                {
                    return true;
                }

                EsStewData data = potBe.Stew;
                bool atSimmer = stove.CurrentTemperatureC >= SimmerTempC - 0.001f;
                bool atKeepWarm = stove.CurrentTemperatureC >= KeptWarmTempC - 0.001f;
                bool freshCook = !data.HasServings;
                bool heatOk = freshCook ? atSimmer : (atKeepWarm || stove.IsBurning);
                if (!CanAddIngredients(data, heatOk, out string gateKey, out object[] gateArgs))
                {
                    NotifyPlayer(player, gateKey, gateArgs);
                    return true;
                }

                float freeUnits = Math.Max(
                    0f,
                    maxSolidUnits - data.TotalSolidContentUnits - potBe.PendingIngredientUnits);
                if (contribution.SolidContentUnits > freeUnits + EsStewData.LiquidEpsilon)
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-returned-bowl-solid-capacity",
                        contribution.SolidContentUnits.ToString("0.##"),
                        freeUnits.ToString("0.##"));
                    return true;
                }

                float freeLitres = Math.Max(0f, capacityLitres - data.BaseLiquidLitres);
                if (contribution.LiquidLitres > freeLitres + EsStewData.LiquidEpsilon)
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-returned-bowl-liquid-capacity",
                        contribution.LiquidLitres.ToString("0.##"),
                        freeLitres.ToString("0.##"));
                    return true;
                }

                EsStewData updated = data.Clone();
                updated.NutrientPools ??= new EsNutrientPoolSet();
                for (int i = 0; i < contribution.SolidNutrition.Pools.Length; i++)
                {
                    updated.NutrientPools.Add(contribution.SolidNutrition.Pools[i]);
                }
                updated.BrothMixture ??= new EsBrothMixture();
                updated.BrothMixture.Add(contribution.Broth);
                if (contribution.HasHydrationData)
                {
                    updated.AddHydrationContribution(
                        contribution.SolidHydrationMass,
                        contribution.LiquidHydrationMass);
                }
                else
                {
                    updated.InvalidateHydrationData();
                }
                updated.VisualIngredients = EsStewServingMath.BlendVisualCatalog(
                    updated.VisualIngredients,
                    contribution.VisualCatalog,
                    16);
                bool starterMaturityApplied = contribution.IsStarterBroth;
                if (starterMaturityApplied)
                {
                    ApplyStarterMaturityFloor(updated, contribution.StarterMaturityHours);
                }
                ApplyPreparedMealAddedState(updated, stove, potBe.HasPendingIngredients);

                EsPreparedMealContribution sourceConsumption = new EsPreparedMealContribution
                {
                    Kind = EsPreparedMealKind.MealServing,
                    SourceServings = quantity
                };
                if (!ConsumePreparedMealSource(handSlot, player, sourceConsumption))
                {
                    return true;
                }

                potBe.SetStew(updated);
                if (starterMaturityApplied)
                {
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-starter-seeded",
                        EsStewBalance.StarterBrothLitres.ToString("0.##"));
                }
                return true;
            }
        }

        private bool TryGetHighestPerishTransitionLevel(
            ItemStack[] contents,
            InventoryBase inventory,
            out float highestLevel)
        {
            highestLevel = 0f;
            if (contents == null) return false;

            try
            {
                for (int i = 0; i < contents.Length; i++)
                {
                    ItemStack content = contents[i];
                    if (content?.Collectible == null) continue;

                    TransitionState state = content.Collectible.UpdateAndGetTransitionState(
                        api.World,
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

        private static bool IsReintegrationSpoilageAllowed(float spoilageLevel)
        {
            return float.IsFinite(spoilageLevel)
                && spoilageLevel <= EsStewBalance.MaxReintegrationSpoilageLevel;
        }

        private static bool TryReadExactEternalBowlNutrition(
            ItemStack[] contents,
            float quantity,
            out EsNutrientPoolSet nutrition)
        {
            nutrition = new EsNutrientPoolSet();
            if (contents == null || contents.Length == 0
                || quantity <= EsStewData.LiquidEpsilon)
            {
                return false;
            }

            for (int i = 0; i < contents.Length; i++)
            {
                if (!ItemEternalStewNutritionPortion.TryReadExact(
                    contents[i],
                    out EsNutrientPool exact))
                {
                    return false;
                }
                nutrition.Add(exact.Scaled(quantity));
            }
            return nutrition.HasContents;
        }

        private bool TryReadEvaluatedEternalBowlNutrition(
            ItemStack bowlStack,
            float quantity,
            EntityAgent eater,
            float satietyOutputScale,
            out EsNutrientPoolSet nutrition,
            out string reasonCode)
        {
            nutrition = new EsNutrientPoolSet();
            reasonCode = "invalid-nutrition";
            if (bowlStack?.Collectible is not BlockMeal blockMeal
                || quantity <= EsStewData.LiquidEpsilon)
            {
                return false;
            }

            FoodNutritionProperties[] properties;
            try
            {
                properties = blockMeal.GetContentNutritionProperties(
                    api.World,
                    new DummySlot(bowlStack),
                    eater) ?? Array.Empty<FoodNutritionProperties>();
            }
            catch
            {
                return false;
            }

            float storedBalancedDietMultiplier = 1f;
            EnumFoodCategory[] exactCategories;
            bool noNutrition = false;
            try
            {
                ItemStack[] contents = blockMeal.GetNonEmptyContents(api.World, bowlStack)
                    ?? Array.Empty<ItemStack>();
                exactCategories = new EnumFoodCategory[contents.Length];
                bool foundPortion = false;
                for (int i = 0; i < contents.Length; i++)
                {
                    if (!ItemEternalStewNutritionPortion.TryReadExact(contents[i], out EsNutrientPool exact))
                    {
                        return false;
                    }
                    exactCategories[i] = exact.Category;
                    bool portionNoNutrition = ItemEternalStewNutritionPortion.IsNoNutrition(contents[i]);
                    if (foundPortion && portionNoNutrition != noNutrition)
                    {
                        return false;
                    }
                    noNutrition = portionNoNutrition;
                    float multiplier = ItemEternalStewNutritionPortion.GetStoredBalancedDietMultiplier(
                        contents[i]);
                    if (foundPortion && Math.Abs(multiplier - storedBalancedDietMultiplier) > 0.0001f)
                    {
                        return false;
                    }
                    storedBalancedDietMultiplier = multiplier;
                    foundPortion = true;
                }
                if (!foundPortion) return false;
                if (noNutrition && properties.Length != exactCategories.Length) return false;
            }
            catch
            {
                return false;
            }

            float currentBalancedDietMultiplier = EsMealMultiplier.GetBalancedDietMultiplier(properties);
            float satietyNormalization = storedBalancedDietMultiplier
                / currentBalancedDietMultiplier / satietyOutputScale;
            if (!float.IsFinite(satietyNormalization) || satietyNormalization <= 0f)
            {
                return false;
            }

            for (int i = 0; i < properties.Length; i++)
            {
                FoodNutritionProperties props = properties[i];
                if (props == null)
                {
                    if (noNutrition) return false;
                    continue;
                }
                if (noNutrition && props.FoodCategory != EnumFoodCategory.NoNutrition)
                {
                    return false;
                }
                if (!float.IsFinite(props.Satiety)
                    || !float.IsFinite(props.Health)
                    || !float.IsFinite(props.Intoxication)
                    || !float.IsFinite(props.Psychedelic))
                {
                    return false;
                }
                if (props.Health < -EsStewData.LiquidEpsilon
                    && EsConfig.Current?.AllowPoisonousMushrooms != true)
                {
                    reasonCode = "harmful";
                    return false;
                }
                if (noNutrition)
                {
                    FoodNutritionProperties exactCategoryProps = props.Clone();
                    exactCategoryProps.FoodCategory = exactCategories[i];
                    nutrition.AddNutritionMass(exactCategoryProps, quantity);
                }
                else
                {
                    nutrition.AddNutritionMass(props, quantity);
                }
            }

            for (int i = 0; i < nutrition.Pools.Length; i++)
            {
                nutrition.Pools[i].Satiety *= satietyNormalization;
            }

            reasonCode = "ok";
            return nutrition.HasContents;
        }

        private static void ApplyPreparedMealAddedState(
            EsStewData data,
            BlockEntityEternalStewStove stove,
            bool hasPendingIngredients)
        {
            data.IsRotten = false;
            data.ResetPerishAccumulator();
            data.HasBaseLiquid = data.BaseLiquidLitres > EsStewData.LiquidEpsilon || data.HasServings;
            data.HasCookedOnce = true;
            data.IsHot = stove.CurrentTemperatureC >= KeptWarmTempC - 0.1f;
            data.IsLit = stove.IsBurning;
            data.CoolingHours = 0f;

            if (hasPendingIngredients)
            {
                if (data.State != EsStewState.Simmering)
                {
                    data.State = EsStewState.Raw;
                }
                data.TargetTempF = SimmerTempC;
                return;
            }

            data.State = EsStewState.KeptWarm;
            data.SimmerTimeSeconds = 0f;
            data.TargetTempF = KeptWarmTempC;
        }

        private void ApplyStarterMaturityFloor(EsStewData data, float donorMaturityHours)
        {
            if (data == null) return;

            float destinationAgeHours = Math.Max(0f, data.WarmAgeHours + data.CoolingHours);
            data.WarmAgeHours = EsStewBalance.ComputeStarterMaturityFloorHours(
                destinationAgeHours,
                donorMaturityHours,
                GetMaximumUsefulMaturityHours(api));
            data.CoolingHours = 0f;
        }

        private bool ConsumePreparedMealSource(
            ItemSlot handSlot,
            IPlayer player,
            EsPreparedMealContribution contribution)
        {
            ItemStack source = handSlot?.TakeOut(1);
            if (source == null) return false;
            source.StackSize = 1;

            if (contribution.Kind == EsPreparedMealKind.PieSlice)
            {
                ItemStack remainder = source;
                ItemStack slice = BlockPie.TakeSlice(ref remainder);
                if (slice == null)
                {
                    ReturnPreparedMealRemainder(source, handSlot, player);
                    return false;
                }

                if (remainder?.Attributes?.GetAsInt("pieSize") <= 0)
                {
                    remainder = null;
                }
                ReturnPreparedMealRemainder(remainder, handSlot, player);
                return true;
            }

            if (source.Collectible is not IBlockMealContainer mealContainer)
            {
                ReturnPreparedMealRemainder(source, handSlot, player);
                return false;
            }

            float remaining;
            try
            {
                remaining = Math.Max(
                    0f,
                    mealContainer.GetQuantityServings(api.World, source) - contribution.SourceServings);
                mealContainer.SetQuantityServings(api.World, source, remaining);
            }
            catch
            {
                ReturnPreparedMealRemainder(source, handSlot, player);
                return false;
            }

            ItemStack returned = remaining > EsStewData.LiquidEpsilon
                ? source
                : ResolveEmptyMealContainer(source);
            if (remaining <= EsStewData.LiquidEpsilon)
            {
                returned?.Attributes?.RemoveAttribute(EsBowlServingPayload.AttributeKey);
            }
            ReturnPreparedMealRemainder(returned, handSlot, player);
            return true;
        }

        private ItemStack ResolveEmptyMealContainer(ItemStack source)
        {
            ItemStack savedEmptyBowl = EsBowlContainerData
                .FromAttributes(source, api?.World, true)
                ?.ResolveEmptyBowl(api?.World);
            if (savedEmptyBowl != null)
            {
                return savedEmptyBowl;
            }

            string emptyCode = source?.Collectible?.Attributes?["emptiedBlockCode"].AsString(null)
                ?? source?.Collectible?.Attributes?["eatenBlock"].AsString(null);

            AssetLocation emptyLocation = string.IsNullOrEmpty(emptyCode)
                ? source?.Block?.CodeWithVariant("type", "fired")
                : AssetLocation.Create(emptyCode, source.Collectible.Code.Domain);
            Block emptyBlock = emptyLocation == null ? null : api.World.GetBlock(emptyLocation);
            return emptyBlock == null ? source : new ItemStack(emptyBlock, 1);
        }

        private void ReturnPreparedMealRemainder(
            ItemStack remainder,
            ItemSlot handSlot,
            IPlayer player)
        {
            if (remainder == null)
            {
                handSlot?.MarkDirty();
                return;
            }

            if (handSlot.Empty)
            {
                handSlot.Itemstack = remainder;
                handSlot.MarkDirty();
                return;
            }

            if (player?.InventoryManager?.TryGiveItemstack(remainder, true) != true)
            {
                api.World.SpawnItemEntity(remainder, player.Entity.Pos.XYZ);
            }
            handSlot.MarkDirty();
        }

        private void NotifyPreparedMealFailure(IPlayer player, string reasonCode)
        {
            switch (reasonCode)
            {
                case "too-spoiled":
                case "rotten":
                    NotifyPlayer(
                        player,
                        "eternalstew:notification-food-too-spoiled",
                        (EsStewBalance.MaxReintegrationSpoilageLevel * 100f).ToString("0.#"));
                    break;

                case "harmful":
                    NotifyPlayer(player, "eternalstew:notification-prepared-harmful");
                    break;
            }
        }

        private static string GetIngredientFailureKey(string reasonCode)
        {
            return reasonCode switch
            {
                "harmful" => "eternalstew:notification-ingredient-harmful",
                "no-world" => null,
                _ => "eternalstew:notification-ingredient-rejected"
            };
        }

        private bool TryAddLiquid(BlockEntityContainer be, ItemSlot potSlot, ItemSlot handSlot, IPlayer player)
        {
            if (api?.Side != EnumAppSide.Server) return true;
            if (potSlot?.Itemstack == null || handSlot?.Itemstack == null) return false;
            if (!EsLiquidRules.TryResolveProvidedLiquid(
                api?.World,
                handSlot.Itemstack,
                out EsResolvedLiquid providerLiquid)) return false;
            if (!IsAllowedStewStove(be)) return false;

            EsStewData data = GetStewData(potSlot.Itemstack);
            if (data == null) return false;

            float baseline = Math.Max(0f, data.BaseLiquidLitres);
            float neededLitres = Math.Max(0f, capacityLitres - baseline);
            const float epsilon = 0.0001f;
            if (neededLitres <= epsilon)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-liquid-capacity");
                return true;
            }

            ItemStack drained = DrainSingleLiquidPortion(handSlot, out ItemStack emptyReturn, Math.Min(1f, neededLitres));
            if (drained == null)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-liquid-capacity");
                return true;
            }

            float addedLitres = GetPortionLitres(drained);
            if (addedLitres <= 0f)
            {
                return true;
            }
            EsResolvedLiquid resolved = EsLiquidRules.TryResolveContent(api?.World, drained, out EsResolvedLiquid drainedLiquid)
                ? drainedLiquid
                : providerLiquid;

            data.BrothMixture ??= new EsBrothMixture();
            data.BrothMixture.AddCategoryNutrition(drained, addedLitres, resolved.NutritionPerLitre);
            if (EsHydrationCompat.Enabled)
            {
                data.AddHydrationContribution(
                    0f,
                    EsHydrationCompat.GetSourceHydration(drained) * addedLitres);
            }
            else
            {
                data.InvalidateHydrationData();
            }
            data.HasBaseLiquid = data.BaseLiquidLitres > EsStewData.LiquidEpsilon || data.HasServings;
            ApplyLiquidAddedState(data);
            SaveStewData(potSlot.Itemstack, data);
            potSlot.MarkDirty();

            HandleEmptyReturn(emptyReturn, handSlot, player);

            PlayLiquidPourSound(resolved, player);
            return true;
        }

        private bool TryAddIngredient(BlockEntityContainer be, ItemSlot potSlot, ItemSlot handSlot, IPlayer player)
        {
            ItemStack held = handSlot?.Itemstack;
            if (held == null || potSlot?.Itemstack == null) return false;

            BlockEntityFirepit firepit = be as BlockEntityFirepit;
            if (firepit == null) return false;
            if (!IsAllowedStewStove(be)) return false;

            InventorySmelting inv = firepit.Inventory as InventorySmelting;
            ItemSlot[] ingredientSlots = inv?.CookingSlots;
            if (ingredientSlots == null || ingredientSlots.Length == 0) return false;

            EsStewData data = GetStewData(potSlot.Itemstack);
            if (data == null) return false;

            bool atSimmer2 = firepit.InputStackTemp >= SimmerTempC;
            bool atKeepWarm2 = firepit.InputStackTemp >= KeptWarmTempC;
            bool freshCook2 = !data.HasServings;
            bool heatOk2 = freshCook2 ? atSimmer2 : (atKeepWarm2 || firepit.IsBurning);
            if (!CanAddIngredients(data, heatOk2, out string gateKey, out object[] gateArgs))
            {
                if (!string.IsNullOrEmpty(gateKey))
                {
                    NotifyPlayer(player, gateKey, gateArgs);
                }
                return true;
            }

            if (IsBlockedIngredient(held) || IsContainerIngredient(held))
            {
                NotifyPlayer(player, "eternalstew:notification-ingredient-rejected");
                return true;
            }

            if (!EsStewBalance.TryResolveStewIngredient(held, api?.World, player?.Entity as EntityAgent, out _, out EsResolvedIngredient resolved, out string reasonCode))
            {
                string failureKey = GetIngredientFailureKey(reasonCode);
                if (!string.IsNullOrEmpty(failureKey)) NotifyPlayer(player, failureKey);
                return true;
            }

            ItemSlot targetSlot = FindIngredientSlot(ingredientSlots, held);
            if (targetSlot == null)
            {
                NotifyPlayer(player, "eternalstew:notification-pot-solid-capacity");
                return true;
            }

            if (api?.Side != EnumAppSide.Server) return true;

            int capacity = targetSlot.MaxSlotStackSize;
            int existing = targetSlot.Itemstack?.StackSize ?? 0;
            int transferable = Math.Min(held.StackSize, Math.Min(1, Math.Max(0, capacity - existing)));
            if (transferable <= 0) return true;

            if (targetSlot.Empty)
            {
                ItemStack moved = held.Clone();
                moved.StackSize = transferable;
                EsStewBalance.ApplyResolvedMetadata(moved, resolved);
                targetSlot.Itemstack = moved;
            }
            else
            {
                targetSlot.Itemstack.StackSize += transferable;
                EsStewBalance.ApplyResolvedMetadata(targetSlot.Itemstack, resolved);
            }
            targetSlot.MarkDirty();

            handSlot.TakeOut(transferable);
            handSlot.MarkDirty();

            data.State = EsStewState.Raw;
            data.SimmerTimeSeconds = 0f;
            data.RequiredSimmerTimeSeconds = CalculateSimmerDuration(ingredientSlots);
            data.IsHot = firepit.InputStackTemp >= SimmerTempC;
            data.IsLit = firepit.IsBurning;
            data.TargetTempF = SimmerTempC;
            SaveStewData(potSlot.Itemstack, data);
            potSlot.MarkDirty();

            return true;
        }

        private bool TryLadle(BlockEntityContainer be, ItemSlot potSlot, ItemSlot handSlot, IPlayer player)
        {
            if (potSlot?.Itemstack == null || handSlot == null) return false;
            if (api?.Side != EnumAppSide.Server) return true;

            EsStewData data = GetStewData(potSlot.Itemstack);
            if (data == null) return false;
            if (!TryServeBowl(null, data, handSlot, player, potSlot))
            {
                return false;
            }
            return true;
        }

        private ItemSlot FindIngredientSlot(ItemSlot[] slots, ItemStack reference)
        {
            AssetLocation code = reference?.Collectible?.Code;
            ItemSlot emptySlot = null;

            for (int i = 0; i < slots.Length; i++)
            {
                ItemSlot slot = slots[i];
                if (slot == null) continue;

                if (slot.Empty)
                {
                    emptySlot ??= slot;
                    continue;
                }

                if (code != null && slot.Itemstack?.Collectible?.Code != null &&
                    slot.Itemstack.Collectible.Code.Equals(code) &&
                    slot.Itemstack.StackSize < slot.MaxSlotStackSize)
                {
                    return slot;
                }
            }

            return emptySlot;
        }

        private float CalculateSimmerDuration(IEnumerable<ItemSlot> slots)
        {
            return CalculateSimmerDurationFromStacks(slots?.Select(slot => slot?.Itemstack));
        }

        internal static float CalculateSimmerDurationFromStacks(IEnumerable<ItemStack> stacks)
        {
            // Vanilla-style baseline: 20s per portion, divided by 3, minimum 40s
            float duration = 0f;
            if (stacks != null)
            {
                foreach (ItemStack stack in stacks)
                {
                    if (stack == null) continue;
                    duration += 20f * stack.StackSize;
                }
            }

            float baseTime = Math.Max(40f, duration / 3f);
            return baseTime * SimmerDurationMultiplier;
        }

        private bool CanAddIngredients(
            EsStewData data,
            bool isHot,
            out string failureKey,
            out object[] failureArgs)
        {
            failureKey = null;
            failureArgs = Array.Empty<object>();
            if (data == null)
            {
                return false;
            }

            // Heat gate is evaluated by caller as:
            //  - Fresh batch: require simmer (>= 95C)
            //  - Ongoing stew: allow if kept-warm (>= 60C) or fire is currently burning
            if (!isHot)
            {
                bool freshCookMsg = !data.HasServings;
                failureKey = freshCookMsg
                    ? "eternalstew:notification-new-batch-needs-simmer"
                    : "eternalstew:notification-ongoing-stew-needs-heat";
                failureArgs = new object[]
                {
                    (freshCookMsg ? SimmerTempC : KeptWarmTempC).ToString("0.#")
                };
                return false;
            }

            // Initial batch: only when the pot is truly empty
            bool freshCook = data.State == EsStewState.Empty;
            if (freshCook)
            {
                if (data.BaseLiquidLitres < FreshCookMinimumLitres - EsStewData.LiquidEpsilon)
                {
                    failureKey = "eternalstew:notification-new-batch-needs-broth";
                    failureArgs = new object[] { FreshCookMinimumLitres.ToString("0.#") };
                    return false;
                }
                return true;
            }

            // Ongoing stew: allow adding ingredients as long as >1 L broth remains
            if (data.BaseLiquidLitres < 1f - EsStewData.LiquidEpsilon)
            {
                failureKey = "eternalstew:notification-ongoing-stew-needs-broth";
                failureArgs = new object[] { 1f.ToString("0.#") };
                return false;
            }

            return true;
        }

        internal static float GetStewAgeMonths(ICoreAPI api, EsStewData data)
        {
            if (data == null) return 0f;
            float hoursPerMonth = GetHoursPerMonth(api);
            if (hoursPerMonth <= 0f) return 0f;

            float ageHours = Math.Max(0f, data.WarmAgeHours + data.CoolingHours);
            return ageHours / hoursPerMonth;
        }

        internal static float GetStewAgeDays(ICoreAPI api, EsStewData data)
        {
            if (data == null) return 0f;
            float hoursPerDay = Math.Max(0f, api?.World?.Calendar?.HoursPerDay ?? 24f);
            if (hoursPerDay <= 0f) return 0f;

            float ageHours = Math.Max(0f, data.WarmAgeHours + data.CoolingHours);
            return ageHours / hoursPerDay;
        }

        private static float GetHoursPerMonth(ICoreAPI api)
        {
            if (api?.World?.Calendar == null) return 0f;
            return Math.Max(0f, api.World.Calendar.DaysPerMonth * api.World.Calendar.HoursPerDay);
        }

        private static float GetMaximumUsefulMaturityHours(ICoreAPI api)
        {
            return GetHoursPerMonth(api) * EsStewBalance.StarterMaxUsefulAgeMonths;
        }

        internal static void ComputeAgeBonuses(float ageMonths, out float warmBonusC, out float hungerRateBonus, out int hungerRateDurationSec)
        {
            warmBonusC = 0f;
            hungerRateBonus = 0f;
            hungerRateDurationSec = 0;

            EsConfig config = EsConfig.Current;
            if (config?.EnableAgeBonuses == false) return;

            if (ageMonths >= WarmBonusAgeMonths)
            {
                warmBonusC = WarmBonusBaseC + (ageMonths - WarmBonusAgeMonths) * WarmBonusPerMonthC;
                warmBonusC = GameMath.Clamp(warmBonusC, 0f, WarmBonusCapC);
                warmBonusC *= config?.WarmthBonusScale ?? 1f;
            }

            if (ageMonths >= HungerRateBonusAgeMonths)
            {
                hungerRateBonus = HungerRateBonusBase + (ageMonths - HungerRateBonusAgeMonths) * HungerRateBonusPerMonth;
                hungerRateBonus = GameMath.Clamp(hungerRateBonus, HungerRateBonusCap, 0f);
                hungerRateBonus *= config?.HungerRateBonusScale ?? 1f;
                float extraMonths = ageMonths - HungerRateBonusAgeMonths;
                int scaledDuration = HungerRateBonusDurationBaseSec + (int)Math.Round(extraMonths * HungerRateBonusDurationPerMonthSec);
                hungerRateDurationSec = Math.Min(HungerRateBonusDurationCapSec, Math.Max(HungerRateBonusDurationBaseSec, scaledDuration));
            }
        }

        private void ApplyAgeBonusAttributes(ItemStack bowlStack, EsStewData data)
        {
            if (bowlStack == null || data == null) return;
            ITreeAttribute attrs = bowlStack.Attributes;
            if (attrs == null) return;

            float ageMonths = GetStewAgeMonths(api, data);
            ComputeAgeBonuses(ageMonths, out float warmBonus, out float hungerBonus, out int hungerDurationSec);

            if (warmBonus > 0f)
            {
                attrs.SetFloat(WarmBonusAttrKey, warmBonus);
            }
            else
            {
                attrs.RemoveAttribute(WarmBonusAttrKey);
            }

            if (Math.Abs(hungerBonus) > 0.0001f && hungerDurationSec > 0)
            {
                attrs.SetFloat(HungerRateBonusAttrKey, hungerBonus);
                attrs.SetInt(HungerRateDurationAttrKey, hungerDurationSec);
            }
            else
            {
                attrs.RemoveAttribute(HungerRateBonusAttrKey);
                attrs.RemoveAttribute(HungerRateDurationAttrKey);
            }
        }

        private bool CanReceiveStewServing(ItemStack stack)
        {
            if (stack == null) return false;

            IBlockMealContainer mealContainer = stack.Collectible as IBlockMealContainer;
            if (mealContainer != null)
            {
                if (!IsEternalStewMealBowl(stack))
                {
                    return false;
                }

                float servings = 0f;
                bool hasContents = false;
                try
                {
                    servings = mealContainer.GetQuantityServings(api?.World, stack);
                    ItemStack[] contents = mealContainer.GetNonEmptyContents(api?.World, stack);
                    hasContents = contents != null && contents.Length > 0;
                    if (hasContents && MealMeshCache.ContentsRotten(contents))
                    {
                        return false;
                    }
                }
                catch
                {
                    return false;
                }

                float capacity = ResolveBowlContainerData(stack)?.ServingCapacity ?? 1f;
                return hasContents
                    && servings > EsStewData.LiquidEpsilon
                    && servings < capacity - EsStewData.LiquidEpsilon;
            }

            return IsEmptyBowl(stack);
        }

        private bool IsEternalStewMealBowl(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null) return false;

            return code.Domain.Equals("eternalstew", StringComparison.OrdinalIgnoreCase)
                && code.Path.StartsWith("bowl-", StringComparison.OrdinalIgnoreCase)
                && code.Path.EndsWith("-meal", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsBowlLike(ItemStack stack)
        {
            if (stack == null) return false;
            return IsEternalStewMealBowl(stack) || ResolveBowlContainerData(stack) != null;
        }

        private bool IsEmptyBowl(ItemStack stack)
        {
            if (stack == null) return false;

            if (HasContainerContents(stack)) return false;

            ITreeAttribute attrs = stack.Attributes;
            if (attrs != null)
            {
                if (attrs.HasAttribute("contentStacks") ||
                    attrs.HasAttribute("contents") ||
                    attrs.HasAttribute("ucontents") ||
                    attrs.HasAttribute(SatietyAttrKey) ||
                    attrs.HasAttribute(HealthAttrKey) ||
                    attrs.HasAttribute("liquidCode") ||
                    attrs.HasAttribute("liquidTotalLitres"))
                {
                    return false;
                }
            }

            return EsBowlContainerData.TryCreate(api?.World, stack, out _);
        }

        private bool HasContainerContents(ItemStack stack)
        {
            if (stack?.Collectible == null)
            {
                return false;
            }

            bool HasContent(ItemStack content) => content != null && content.StackSize > 0;

            try
            {
                if (stack.Collectible is BlockLiquidContainerBase containerBlock && HasContent(containerBlock.GetContent(stack)))
                {
                    return true;
                }

                if (stack.Collectible is ILiquidSource liquidSource && HasContent(liquidSource.GetContent(stack)))
                {
                    return true;
                }

                if (stack.Collectible is ILiquidInterface liquidInterface && HasContent(liquidInterface.GetContent(stack)))
                {
                    return true;
                }
            }
            catch
            {
                // If a container cannot prove it is empty, do not overwrite it.
                return true;
            }

            return false;
        }

        private bool IsBlockedIngredient(ItemStack stack)
        {
            if (stack == null) return false;

            if (EsLiquidRules.IsDisallowedLiquidIngredient(stack))
            {
                return true;
            }

            bool PathContains(string path, string needle) =>
                path.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

            string path = stack.Collectible?.Code?.Path ?? string.Empty;
            if (PathContains(path, "honeyportion") || PathContains(path, "jamhoneyportion") || PathContains(path, "milkportion"))
            {
                return true;
            }

            string attrCode = stack.Attributes?.GetString("liquidCode", null)
                ?? stack.Collectible?.Attributes?["liquidCode"]?.AsString(null);
            if (!string.IsNullOrEmpty(attrCode) && (PathContains(attrCode, "honeyportion") || PathContains(attrCode, "jamhoneyportion") || PathContains(attrCode, "milkportion")))
            {
                return true;
            }

            if (stack.Collectible is BlockLiquidContainerBase containerBlock)
            {
                ItemStack content = containerBlock.GetContent(stack);
                if (IsBlockedIngredient(content)) return true;
            }

            if (stack.Collectible is ILiquidSource liquidSource)
            {
                ItemStack content = liquidSource.GetContent(stack);
                if (IsBlockedIngredient(content)) return true;
            }

            return false;
        }

        private void NotifyPlayer(IPlayer player, string langKey, params object[] args)
        {
            if (player is IServerPlayer serverPlayer && !string.IsNullOrEmpty(langKey))
            {
                string message = Lang.GetL(serverPlayer.LanguageCode, langKey, args);
                serverPlayer.SendMessage(GlobalConstants.InfoLogChatGroup, message, EnumChatType.Notification);
            }
        }

        private bool IsContainerIngredient(ItemStack stack)
        {
            if (stack == null) return false;

            ItemStack content = null;
            if (stack.Collectible is BlockLiquidContainerBase containerBlock)
            {
                content = containerBlock.GetContent(stack);
            }
            else if (stack.Collectible is ILiquidSource liquidSource)
            {
                content = liquidSource.GetContent(stack);
            }
            else if (stack.Collectible is ILiquidInterface liquidInterface)
            {
                content = liquidInterface.GetContent(stack);
            }

            if (content != null && content.StackSize > 0)
            {
                return true;
            }

            string path = stack.Collectible?.Code?.Path ?? string.Empty;
            if (path.IndexOf("bucket", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf("bottle", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private bool CanProvideLiquid(ItemStack stack)
        {
            return EsLiquidRules.TryResolveProvidedLiquid(api?.World, stack, out _);
        }

        private ItemStack DrainSingleLiquidPortion(ItemSlot sourceSlot, out ItemStack emptyReturn, float desiredLitres)
        {
            emptyReturn = null;

            ItemStack heldStack = sourceSlot?.Itemstack;
            if (heldStack == null) return null;

            CollectibleObject collectible = heldStack.Collectible;
            if (collectible == null) return null;

            WaterTightContainableProps directProps = BlockLiquidContainerBase.GetContainableProps(heldStack);
            if (directProps != null
                && !(collectible is ILiquidInterface)
                && EsLiquidRules.TryResolveContent(api?.World, heldStack, out _))
            {
                ItemStack drainedDirect = heldStack.Clone();
                int quantityItems = GetTransferItemQuantity(desiredLitres, directProps, heldStack.StackSize);
                if (quantityItems <= 0) return null;

                drainedDirect.StackSize = quantityItems;
                sourceSlot.TakeOut(quantityItems);
                emptyReturn = sourceSlot.Empty ? TryCreateEmptyReturnFromPortion(drainedDirect) : null;
                sourceSlot.MarkDirty();
                return drainedDirect;
            }

            if (collectible is BlockLiquidContainerBase containerBlock)
            {
                ItemStack drainedContainer = DrainFromLiquidContainer(containerBlock, sourceSlot, ref emptyReturn, desiredLitres);
                if (drainedContainer != null) return drainedContainer;
            }
            else if (collectible is ILiquidSource liquidSource)
            {
                ItemStack drainedSource = DrainFromLiquidSource(liquidSource, sourceSlot, desiredLitres);
                if (drainedSource != null) return drainedSource;
            }

            return null;
        }

        private ItemStack DrainFromLiquidContainer(BlockLiquidContainerBase containerBlock, ItemSlot sourceSlot, ref ItemStack emptyReturn, float desiredLitres)
        {
            ItemStack held = sourceSlot.Itemstack;
            if (held == null) return null;

            if (held.StackSize <= 1)
            {
                ItemStack drained = DrainFromContainerInstance(containerBlock, held, desiredLitres);
                if (drained != null)
                {
                    sourceSlot.MarkDirty();
                    emptyReturn = null;
                }
                return drained;
            }

            ItemStack single = held.Clone();
            single.StackSize = 1;
            ItemStack drainedClone = DrainFromContainerInstance(containerBlock, single, desiredLitres);
            if (drainedClone != null)
            {
                sourceSlot.TakeOut(1);
                sourceSlot.MarkDirty();
                emptyReturn = single;
                return drainedClone;
            }

            return null;
        }

        private ItemStack DrainFromContainerInstance(BlockLiquidContainerBase containerBlock, ItemStack containerInstance, float desiredLitres)
        {
            if (containerInstance == null) return null;

            ItemStack content = containerBlock.GetContent(containerInstance);
            if (!EsLiquidRules.TryResolveContent(api?.World, content, out _)) return null;

            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(content);
            if (props == null || props.ItemsPerLitre <= 0f) return null;

            float transferLitres = containerBlock.TransferSizeLitres;
            if (transferLitres <= 0f) transferLitres = 1f;
            float requestLitres = desiredLitres > 0f ? Math.Min(desiredLitres, transferLitres) : transferLitres;

            int quantityItems = GetTransferItemQuantity(requestLitres, props, content.StackSize);
            if (quantityItems <= 0) return null;

            return containerBlock.TryTakeContent(containerInstance, quantityItems);
        }

        private ItemStack DrainFromLiquidSource(ILiquidSource liquidSource, ItemSlot sourceSlot, float desiredLitres)
        {
            ItemStack held = sourceSlot.Itemstack;
            if (held == null) return null;

            ItemStack content = liquidSource.GetContent(held);
            if (!EsLiquidRules.TryResolveContent(api?.World, content, out _)) return null;

            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(content);
            if (props == null || props.ItemsPerLitre <= 0f) return null;

            float transferLitres = liquidSource.TransferSizeLitres;
            if (transferLitres <= 0f) transferLitres = 1f;
            float requestLitres = desiredLitres > 0f ? Math.Min(desiredLitres, transferLitres) : transferLitres;

            int quantityItems = GetTransferItemQuantity(requestLitres, props, content.StackSize);
            if (quantityItems <= 0) return null;

            ItemStack drained = liquidSource.TryTakeContent(held, quantityItems);
            if (drained == null || drained.StackSize <= 0) return null;

            sourceSlot.MarkDirty();
            return drained;
        }

        private static int GetTransferItemQuantity(
            float desiredLitres,
            WaterTightContainableProps props,
            int availableItems)
        {
            if (props == null
                || props.ItemsPerLitre <= 0f
                || desiredLitres <= 0f
                || availableItems <= 0)
            {
                return 0;
            }

            int quantity = Math.Min(
                availableItems,
                (int)Math.Floor(desiredLitres * props.ItemsPerLitre + 0.00001f));
            while (quantity > 0
                && quantity / props.ItemsPerLitre > desiredLitres + EsStewData.LiquidEpsilon)
            {
                quantity--;
            }
            return quantity;
        }

        private static void ApplyLiquidAddedState(EsStewData data)
        {
            if (data == null) return;

            bool cookedStew = data.HasCookedContents
                && (data.State == EsStewState.Cooked
                    || data.State == EsStewState.KeptWarm
                    || data.State == EsStewState.Cooling);

            if (!cookedStew && !data.HasServings && data.State != EsStewState.Simmering)
            {
                data.State = EsStewState.Raw;
            }

            if (!(cookedStew && data.State == EsStewState.Cooling))
            {
                data.CoolingHours = 0f;
            }
        }

        private void PlayLiquidPourSound(EsResolvedLiquid resolved, IPlayer player)
        {
            AssetLocation sound = resolved?.ContainableProps?.PourSound
                ?? new AssetLocation("game:sounds/effect/water-pour");
            api?.World?.PlaySoundAt(sound, player?.Entity, null, true, 12f, 1f);
        }

        private void HandleEmptyReturn(ItemStack emptyReturn, ItemSlot handSlot, IPlayer player)
        {
            if (emptyReturn == null || player?.InventoryManager == null) return;

            ItemStack returnStack = emptyReturn.Clone();
            if (player.InventoryManager.TryGiveItemstack(returnStack, true))
            {
                handSlot.MarkDirty();
                return;
            }

            if (handSlot.Empty || handSlot.Itemstack == null)
            {
                handSlot.Itemstack = returnStack;
                handSlot.MarkDirty();
                return;
            }

            if (handSlot.Itemstack.Collectible?.Code != null &&
                handSlot.Itemstack.Collectible.Code.Equals(returnStack.Collectible?.Code))
            {
                handSlot.Itemstack.StackSize += returnStack.StackSize;
                handSlot.MarkDirty();
                return;
            }

            api?.World?.SpawnItemEntity(returnStack, player.Entity.Pos.XYZ);
        }

        private ItemStack TryCreateEmptyReturnFromPortion(ItemStack sourceStack)
        {
            if (sourceStack?.Collectible == null || api?.World == null) return null;

            string configuredCode = sourceStack.Attributes?.GetString("emptyReturnCode", null)
                ?? sourceStack.Collectible.Attributes?["emptyReturnCode"]?.AsString(null);

            if (!string.IsNullOrEmpty(configuredCode))
            {
                AssetLocation configuredLoc = AssetLocation.Create(configuredCode, sourceStack.Collectible.Code.Domain);
                CollectibleObject configuredCollectible =
                    api.World.GetItem(configuredLoc) ??
                    (CollectibleObject)api.World.GetBlock(configuredLoc);

                if (configuredCollectible != null)
                {
                    return new ItemStack(configuredCollectible, 1);
                }
            }

            string path = sourceStack.Collectible.Code?.Path ?? string.Empty;
            if (path.IndexOf("bowl", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                AssetLocation[] fallbackCodes =
                {
                    new AssetLocation("game", "claybowl"),
                    new AssetLocation("game", "claybowl-burned"),
                    new AssetLocation("game", "burnedclaybowl")
                };

                foreach (AssetLocation candidate in fallbackCodes)
                {
                    CollectibleObject fallback =
                        api.World.GetItem(candidate) ??
                        (CollectibleObject)api.World.GetBlock(candidate);

                    if (fallback != null)
                    {
                        return new ItemStack(fallback, 1);
                    }
                }
            }

            return null;
        }

        private float GetPortionLitres(ItemStack portionStack)
        {
            if (portionStack == null) return 0f;

            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(portionStack);
            if (props == null || props.ItemsPerLitre <= 0f) return 0f;

            return portionStack.StackSize / props.ItemsPerLitre;
        }
    }
}
