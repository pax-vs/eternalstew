using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EternalStew
{
    public class BlockEntityEternalStewPot : BlockEntity
    {
        private long tickListenerId = -1;
        private float coolingPerishHours = 48f;
        private readonly object interactionLock = new object();
        private const string PendingIngredientsTreeKey = "pendingIngredients";
        private const string PendingIngredientsItemAttrKey = "esPendingIngredients";
        private readonly List<ItemStack> pendingIngredients = new List<ItemStack>();
        private const long RetentionLogIntervalMs = 2000;
        private const float ServerTickSyncIntervalSeconds = 1f;
        private long lastRetentionLogMs = -1;
        private float serverTickSyncElapsedSeconds;
        private bool serverTickSyncPending;

        private MeshData stewMesh;
        private bool stewMeshDirty = true;
        private bool pendingMeshRebuild;
        private EsMealMeshBuilder mealMeshBuilder;
        private ICoreClientAPI capi;
        private EternalStewPotRenderer lidRenderer;
        private AssetLocation contentsShapeLoc = new AssetLocation("eternalstew:shapes/block/eternalstewstewpot-contents");
        private AssetLocation lidShapeLoc = new AssetLocation("eternalstew:shapes/block/eternalstewstewpot-lid");
        private Shape contentsShape;
        private MeshData lidMeshCached;
        private float liquidMaxYTranslate = 0.35f;
        private double lastCalendarHours = -1d;

        public EsStewData Stew { get; private set; } = new EsStewData();
        public IReadOnlyList<ItemStack> PendingIngredients => pendingIngredients;
        public bool HasPendingIngredients => pendingIngredients.Count > 0;
        public float PendingIngredientUnits
        {
            get
            {
                lock (interactionLock)
                {
                    return pendingIngredients.Sum(stack => stack?.StackSize ?? 0);
                }
            }
        }
        internal object InteractionLock => interactionLock;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            capi = api as ICoreClientAPI;
            if (capi != null)
            {
                mealMeshBuilder = capi.ModLoader.GetModSystem<EsMealMeshBuilder>(true);
                stewMeshDirty = true;
                LoadVisualPropsFromAttributes();
                EnsureRenderer();
                if (pendingMeshRebuild)
                {
                    base.MarkDirty(true);
                    pendingMeshRebuild = false;
                }
            }
            coolingPerishHours = Block?.Attributes?["coolingPerishHours"].AsFloat(48f) ?? 48f;
            lastCalendarHours = Api?.World?.Calendar?.TotalHours ?? -1d;
            RegisterTick();
            LogRetention("initialize", true);
        }

        public override void OnBlockPlaced(ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(byItemStack);

            if (byItemStack != null)
            {
                Stew = EsStewData.FromItem(byItemStack, Api);

                var pendingTree = byItemStack.Attributes?.GetTreeAttribute(PendingIngredientsItemAttrKey);

                ReadPendingIngredients(pendingTree, Api?.World);

            }
            else
            {
                lock (interactionLock)
                {
                    pendingIngredients.Clear();
                }
            }

            Stew.IsLit = false;
            Stew.CurrentTempF = BlockEternalStewPot.AmbientTempC;
            Stew.TargetTempF = BlockEternalStewPot.AmbientTempC;
            lastCalendarHours = Api?.World?.Calendar?.TotalHours ?? -1d;
            MarkStewVisualDirty();
        }

        public override void OnBlockUnloaded()
        {
            LogRetention("unloaded", true);
            base.OnBlockUnloaded();
            if (tickListenerId >= 0)
            {
                UnregisterGameTickListener(tickListenerId);
                tickListenerId = -1;
            }
            if (Api?.Side == EnumAppSide.Client)
            {
                DisposeRenderer();
            }
        }

        public override void OnBlockRemoved()
        {
            if (Api?.Side == EnumAppSide.Client)
            {
                DisposeRenderer();
            }
            base.OnBlockRemoved();
        }

        private void LogRetention(string reason, bool force = false)
        {
            if (!EsDebugFlags.LogChunkRetention) return;
            if (Api?.Side != EnumAppSide.Server || Api?.World == null || Pos == null) return;

            long nowMs = Api.World.ElapsedMilliseconds;
            if (!force && lastRetentionLogMs > 0 && nowMs - lastRetentionLogMs < RetentionLogIntervalMs) return;
            lastRetentionLogMs = nowMs;

            Vec3i chunkCoord = GetChunkCoord(Pos);
            string state = Stew != null ? Stew.State.ToString() : "null";
            bool isLit = Stew?.IsLit ?? false;
            bool isHot = Stew?.IsHot ?? false;
            float tempC = Stew?.CurrentTempF ?? 0f;

            Api.Logger.Notification(
                "[EternalStew] Pot {0} pos={1},{2},{3} chunk={4},{5},{6} state={7} lit={8} hot={9} temp={10:0.#}C",
                reason,
                Pos.X,
                Pos.Y,
                Pos.Z,
                chunkCoord.X,
                chunkCoord.Y,
                chunkCoord.Z,
                state,
                isLit,
                isHot,
                tempC
            );
        }

        private static Vec3i GetChunkCoord(BlockPos pos)
        {
            if (pos == null) return new Vec3i();
            int size = GlobalConstants.ChunkSize;
            return new Vec3i(
                (int)Math.Floor(pos.X / (double)size),
                (int)Math.Floor(pos.Y / (double)size),
                (int)Math.Floor(pos.Z / (double)size)
            );
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);



            var dataTree = tree.GetTreeAttribute(EsStewData.AttributeKey);
            Stew = new EsStewData();
            Stew.ReadFromTree(dataTree ?? new TreeAttribute(), worldForResolving);
            ReadPendingIngredients(tree.GetTreeAttribute(PendingIngredientsTreeKey), worldForResolving);

            RecalculatePendingSimmerTime();
            stewMeshDirty = true;
            stewMesh = null;
            lastCalendarHours = worldForResolving?.Calendar?.TotalHours ?? -1d;
            pendingMeshRebuild = true;
            if (Api?.Side == EnumAppSide.Client)
            {
                base.MarkDirty(true);
                pendingMeshRebuild = false;
            }

            RegisterTick();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);

            TreeAttribute dataTree = new TreeAttribute();
            Stew?.WriteToTree(dataTree);
            tree[EsStewData.AttributeKey] = dataTree;

            TreeAttribute pendingTree = BuildPendingIngredientsTree();
            if (pendingTree != null)
            {
                tree[PendingIngredientsTreeKey] = pendingTree;
            }
            else
            {
                tree.RemoveAttribute(PendingIngredientsTreeKey);
            }
        }

        private void LoadVisualPropsFromAttributes()
        {
            if (Block?.Attributes == null) return;
            string domain = Block.Code?.Domain ?? "eternalstew";
            var liqProps = Block.Attributes["liquidContainerProps"];
            if (liqProps != null)
            {
                string contentShapeCode = liqProps["liquidContentShapeLoc"].AsString(null);
                if (!string.IsNullOrEmpty(contentShapeCode))
                {
                    contentsShapeLoc = AssetLocation.Create(contentShapeCode, domain);
                }
                string lidShapeCode = liqProps["lidShapeLoc"].AsString(null);
                if (!string.IsNullOrEmpty(lidShapeCode))
                {
                    lidShapeLoc = AssetLocation.Create(lidShapeCode, domain);
                }
                liquidMaxYTranslate = liqProps["liquidMaxYTranslate"].AsFloat(liquidMaxYTranslate);
            }
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            if (Stew == null) return;

            dsc.AppendLine(EsLang.Get("eternalstew:blockinfo-pot-state", GetStateLabel(Stew.State)));

            float tempC = Stew.CurrentTempF;
            float targetTempC = Stew.TargetTempF;
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-pot-temperature",
                tempC.ToString("0.#"),
                targetTempC.ToString("0.#")));

            BlockEntityEternalStewStove stove = Api?.World?.BlockAccessor?.GetBlockEntity(Pos.DownCopy()) as BlockEntityEternalStewStove;

            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-pot-broth",
                Stew.BaseLiquidLitres.ToString("0.##")));
            float ageHours = Stew.WarmAgeHours + Stew.CoolingHours;
            float ageDays = ageHours / 24f;
            dsc.AppendLine(EsLang.Get("eternalstew:blockinfo-pot-age", ageDays.ToString("0.##")));
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-pot-ingredients-added",
                PendingIngredientUnits.ToString("0.#")));
            if (Stew.State == EsStewState.Raw || Stew.State == EsStewState.Simmering || HasPendingIngredients)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-simmer",
                    Stew.SimmerTimeSeconds.ToString("0.#"),
                    Math.Max(1f, Stew.RequiredSimmerTimeSeconds).ToString("0.#")));
            }

            if (Stew.HasBowlNutrition)
            {
                AppendStewEstimates(dsc);
            }

            AppendWarnings(dsc, stove);
            if (EsDebugFlags.ShowDebugHud)
            {
                AppendDebugLines(dsc, stove);
            }
        }

        private void AppendStewEstimates(StringBuilder dsc)
        {
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-pot-total-satiety",
                Stew.TotalSatietyMass.ToString("0.##")));

            float bowlTarget = Math.Max(1f, EsConfig.Current?.BowlSatietyTarget ?? 600f);
            float serveableSatiety = BlockEternalStewPot.GetCurrentlyServeableSatiety(Stew);
            if (Stew.TotalSatietyMass - serveableSatiety > 0.1f)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-currently-serveable",
                    serveableSatiety.ToString("0.##")));
            }
            float estBowls = serveableSatiety > 0f ? serveableSatiety / bowlTarget : 0f;
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-pot-bowls-remaining",
                estBowls.ToString("0.#")));

            if (Stew.State == EsStewState.KeptWarm)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-kept-warm",
                    Stew.WarmAgeHours.ToString("0.##")));
            }

            if (Stew.State == EsStewState.Cooling || (!Stew.IsHot && Stew.HasCookedContents))
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-cooling",
                    Stew.CoolingHours.ToString("0.##")));
            }

            AppendAgeBonusInfo(dsc);
        }

        private void AppendAgeBonusInfo(StringBuilder dsc)
        {
            if (dsc == null || Api == null || Stew == null) return;

            float ageMonths = BlockEternalStewPot.GetStewAgeMonths(Api, Stew);
            BlockEternalStewPot.ComputeAgeBonuses(ageMonths, out float warmBonus, out float hungerBonus, out int hungerDurationSec);

            List<string> parts = new List<string>();
            if (warmBonus > 0f)
            {
                parts.Add(EsLang.FormatWarmth(warmBonus));
            }
            if (Math.Abs(hungerBonus) > 0.0001f && hungerDurationSec > 0)
            {
                parts.Add(EsLang.FormatHungerRate(hungerBonus, hungerDurationSec));
            }

            if (parts.Count > 0)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:effect-age-bonuses",
                    string.Join("; ", parts)));
            }
            else
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:effect-age-bonuses-none",
                    BlockEternalStewPot.WarmBonusAgeMonths.ToString("0.#"),
                    BlockEternalStewPot.HungerRateBonusAgeMonths.ToString("0.#")));
            }
        }

        private void AppendWarnings(StringBuilder dsc, BlockEntityEternalStewStove stove)
        {
            bool freshCook = !Stew.HasServings;
            bool brothLow = Stew.BaseLiquidLitres > EsStewData.LiquidEpsilon && Stew.BaseLiquidLitres < BlockEternalStewPot.BrothLowThresholdLitres + 0.001f;
            bool isStartupStage = Stew.State == EsStewState.Raw || Stew.State == EsStewState.Simmering;
            bool needsStove = stove == null && (isStartupStage || HasPendingIngredients);

            if (freshCook && isStartupStage && !Stew.HasCookedOnce && Stew.BaseLiquidLitres < BlockEternalStewPot.FreshCookMinimumLitres - EsStewData.LiquidEpsilon)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-warning-broth-required",
                    BlockEternalStewPot.FreshCookMinimumLitres.ToString("0.#")));
            }
            else if (needsStove)
            {
                dsc.AppendLine(EsLang.Get("eternalstew:blockinfo-pot-warning-needs-stove"));
            }
            else
            {
                bool isLit = Stew.IsLit;
                bool needsHeat = isStartupStage && Stew.TargetTempF > 0f && Stew.CurrentTempF < Stew.TargetTempF - 0.1f;

                if (!isLit && isStartupStage)
                {
                    dsc.AppendLine(EsLang.Get("eternalstew:blockinfo-pot-warning-light-fire"));
                }
                else if (needsHeat)
                {
                    dsc.AppendLine(EsLang.Get(
                        "eternalstew:blockinfo-pot-warning-warming",
                        BlockEternalStewPot.SimmerTempC.ToString("0.#")));
                }
            }

            if (brothLow)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-warning-broth-low",
                    BlockEternalStewPot.BrothLowThresholdLitres.ToString("0.#")));
            }

            if (stove != null && stove.FuelBufferSeconds <= 0f)
            {
                dsc.AppendLine(EsLang.Get("eternalstew:blockinfo-pot-warning-fuel-spent"));
            }
        }

        private void AppendDebugLines(StringBuilder dsc, BlockEntityEternalStewStove stove)
        {
            if (Stew == null) return;

            if (HasPendingIngredients || Stew.State == EsStewState.Simmering)
            {
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-simmer",
                    Stew.SimmerTimeSeconds.ToString("0.#"),
                    Math.Max(1f, Stew.RequiredSimmerTimeSeconds).ToString("0.#")));
                dsc.AppendLine(EsLang.Get(
                    "eternalstew:blockinfo-pot-debug-pending",
                    PendingIngredientUnits.ToString("0.#"),
                    PendingIngredients.Count));
            }

            if (Stew.State == EsStewState.KeptWarm || Stew.State == EsStewState.Cooked)
            {
                if (stove != null)
                {
                }
            }
        }

        private static string GetStateLabel(EsStewState state)
        {
            return state switch
            {
                EsStewState.Raw => EsLang.Get("eternalstew:state-raw"),
                EsStewState.Simmering => EsLang.Get("eternalstew:state-simmering"),
                EsStewState.Cooked => EsLang.Get("eternalstew:state-cooked"),
                EsStewState.KeptWarm => EsLang.Get("eternalstew:state-kept-warm"),
                EsStewState.Cooling => EsLang.Get("eternalstew:state-cooling"),
                _ => EsLang.Get("eternalstew:state-empty")
            };
        }

        public ItemStack CreatePickupStack()
        {
            ItemStack stack = new ItemStack(Block);
            Stew?.SaveToItem(stack);
            WritePendingIngredientsToStack(stack);
            EsVisualDescriptor.SaveToAttributes(stack, GetVisualDescriptorForExport());
            return stack;
        }

        public void SetStew(EsStewData data)
        {
            Stew = data?.Clone() ?? new EsStewData();
            MarkStewVisualDirty();
        }

        public void MarkStewVisualDirty()
        {
            stewMeshDirty = true;
            stewMesh = null;
            if (Api != null)
            {
                LogRetention("visual-dirty");
                base.MarkDirty(true);
            }
        }

        public bool AddPendingIngredient(ItemStack stack)
        {
            if (stack == null || stack.StackSize <= 0) return false;

            lock (interactionLock)
            {
                int maxIngred = EsConfig.Current?.MaxIngredientItems ?? 64;
                int currentPendingCount = pendingIngredients.Sum(s => s?.StackSize ?? 0);
                int existingUnits = (int)Math.Ceiling(Math.Max(0f, Stew?.TotalSolidContentUnits ?? 0f));
                int freeUnits = Math.Max(0, maxIngred - existingUnits - currentPendingCount);
                int incoming = stack.StackSize;
                if (incoming > freeUnits)
                {
                    return false;
                }
                ItemStack clone = stack.Clone();
                clone.ResolveBlockOrItem(Api?.World);
                string key = EsStewServingMath.GetServingStackKey(clone);
                ItemStack existing = pendingIngredients.FirstOrDefault(s => EsStewServingMath.GetServingStackKey(s) == key);
                  if (existing != null)
                  {
                      existing.StackSize += clone.StackSize;
                      EsStewBalance.CopyResolvedMetadata(clone, existing);
                  }
                  else
                  {
                    pendingIngredients.Add(clone);
                }

                RecalculatePendingSimmerTime();
            }

            MarkDirty();
            return true;
        }

        private void ReadPendingIngredients(ITreeAttribute sourceTree, IWorldAccessor worldForResolving = null)
        {
            lock (interactionLock)
            {
                pendingIngredients.Clear();
                int len = sourceTree?.GetInt("len", 0) ?? 0;
                if (len <= 0) return;

                for (int i = 0; i < len; i++)
                {
                    if (!(sourceTree[$"item{i}"] is TreeAttribute stackTree)) continue;
                    ItemStack stack = stackTree.GetItemstack("stack");
                    if (stack == null) continue;
                    stack.ResolveBlockOrItem(worldForResolving ?? Api?.World);
                    pendingIngredients.Add(stack);
                }
            }
        }

        private TreeAttribute BuildPendingIngredientsTree()
        {
            lock (interactionLock)
            {
                if (!pendingIngredients.Any()) return null;
                TreeAttribute tree = new TreeAttribute();
                tree.SetInt("len", pendingIngredients.Count);
                for (int i = 0; i < pendingIngredients.Count; i++)
                {
                    TreeAttribute stackTree = new TreeAttribute();
                    stackTree.SetItemstack("stack", pendingIngredients[i]);
                    tree[$"item{i}"] = stackTree;
                }
                return tree;
            }
        }

        private void WritePendingIngredientsToStack(ItemStack stack)
        {
            if (stack?.Attributes == null) return;
            TreeAttribute serialized = BuildPendingIngredientsTree();
            if (serialized != null)
            {
                stack.Attributes[PendingIngredientsItemAttrKey] = serialized;
            }
            else
            {
                stack.Attributes.RemoveAttribute(PendingIngredientsItemAttrKey);
            }
        }

        private void RecalculatePendingSimmerTime()
        {
            lock (interactionLock)
            {
                if (pendingIngredients.Count > 0)
                {
                    Stew.RequiredSimmerTimeSeconds = BlockEternalStewPot.CalculateSimmerDurationFromStacks(pendingIngredients);
                    Stew.SimmerTimeSeconds = GameMath.Clamp(Stew.SimmerTimeSeconds, 0f, Stew.RequiredSimmerTimeSeconds);
                }
                else
                {
                    Stew.RequiredSimmerTimeSeconds = 0f;
                    if (Stew.State != EsStewState.Simmering)
                    {
                        Stew.SimmerTimeSeconds = 0f;
                    }
                }
            }
        }

        private bool FinalizePendingIngredients(BlockEntityEternalStewStove stove)
        {
            lock (interactionLock)
            {
                if (!HasPendingIngredients) return false;

                ItemStack[] cookedStacks = pendingIngredients
                    .Where(stack => stack != null && stack.StackSize > 0)
                    .Select(stack => stack.Clone())
                    .ToArray();

                pendingIngredients.Clear();
                RecalculatePendingSimmerTime();

                if (cookedStacks.Length == 0)
                {
                    return false;
                }

                BlockEternalStewPot.CompleteCookIntoData(Api?.World, Stew, cookedStacks, false);
                Stew.State = EsStewState.Cooked;
                Stew.SimmerTimeSeconds = 0f;
                Stew.RequiredSimmerTimeSeconds = 0f;
                Stew.IsHot = Stew.CurrentTempF >= BlockEternalStewPot.KeptWarmTempC - 0.1f;
                Stew.IsLit = stove?.IsBurning == true;
                MarkStewVisualDirty();
                return true;
            }
        }

        private void RegisterTick()
        {
            if (Api == null) return;
            if (tickListenerId >= 0) return;
            // Run visuals more frequently for steam updates
            tickListenerId = RegisterGameTickListener(OnTick, 250);
        }

        private void OnTick(float dt)
        {
            if (!EsServerActivity.HasActivePlayers(Api))
            {
                lastCalendarHours = Api?.World?.Calendar?.TotalHours ?? lastCalendarHours;
                FlushPendingServerTickSync();
                return;
            }
            if (Stew == null) return;

            EsStewState previousState = Stew.State;
            bool wasHot = Stew.IsHot;
            bool wasLit = Stew.IsLit;
            bool wasRotten = Stew.IsRotten;
            bool hadPendingIngredients = HasPendingIngredients;

            BlockEntityEternalStewStove stove = Api?.World?.BlockAccessor
                ?.GetBlockEntity(Pos.DownCopy()) as BlockEntityEternalStewStove;

            bool changed;
            if (stove != null)
            {
                changed = TickWithStove(stove, dt);
            }
            else
            {
                Stew.IsLit = false;
                changed = TickStandalone(dt);
            }
            if (Api.Side == EnumAppSide.Client)
            {
                ClientSimmerEffects(dt);
            }

            bool requiresImmediateSync = previousState != Stew.State
                || wasHot != Stew.IsHot
                || wasLit != Stew.IsLit
                || wasRotten != Stew.IsRotten
                || hadPendingIngredients != HasPendingIngredients;
            SyncTickChanges(changed, requiresImmediateSync, dt);
        }

        private void SyncTickChanges(bool changed, bool requiresImmediateSync, float dt)
        {
            if (Api?.Side != EnumAppSide.Server)
            {
                if (changed)
                {
                    LogRetention("tick-dirty");
                    MarkDirty();
                }
                return;
            }

            if (changed || requiresImmediateSync)
            {
                serverTickSyncPending = true;
            }
            if (!serverTickSyncPending) return;

            serverTickSyncElapsedSeconds += Math.Max(0f, dt);
            if (!requiresImmediateSync
                && serverTickSyncElapsedSeconds < ServerTickSyncIntervalSeconds)
            {
                return;
            }

            FlushPendingServerTickSync();
        }

        private void FlushPendingServerTickSync()
        {
            if (Api?.Side != EnumAppSide.Server || !serverTickSyncPending) return;

            serverTickSyncPending = false;
            serverTickSyncElapsedSeconds = 0f;
            LogRetention("tick-dirty");
            MarkDirty();
        }

        private bool TickWithStove(BlockEntityEternalStewStove stove, float dt)
        {
            bool changed = false;
            float prevTemp = Stew.CurrentTempF;
            bool wasHot = Stew.IsHot;

            float desiredTemp = DetermineDesiredTempC(stove);
            float rate = Stew.CurrentTempF < desiredTemp
                ? BlockEternalStewPot.HeatUpRateCPerSec
                : (stove.IsBurning && desiredTemp == BlockEternalStewPot.KeptWarmTempC
                    ? BlockEternalStewPot.WarmCoolRateCPerSec
                    : BlockEternalStewPot.CoolDownRateCPerSec);

            if (Math.Abs(Stew.CurrentTempF - desiredTemp) > 0.01f)
            {
                float delta = rate * dt;
                if (Stew.CurrentTempF < desiredTemp)
                {
                    Stew.CurrentTempF = Math.Min(desiredTemp, Stew.CurrentTempF + delta);
                }
                else
                {
                    Stew.CurrentTempF = Math.Max(desiredTemp, Stew.CurrentTempF - delta);
                }
                changed = true;
            }

            Stew.TargetTempF = desiredTemp;
            Stew.IsLit = stove.IsBurning;

            bool atSimmer = Stew.CurrentTempF >= BlockEternalStewPot.SimmerTempC - 0.1f;
            bool atKeepWarm = Stew.CurrentTempF >= BlockEternalStewPot.KeptWarmTempC - 0.1f;
            Stew.IsHot = atKeepWarm;

            if (Math.Abs(prevTemp - Stew.CurrentTempF) > 0.01f || wasHot != Stew.IsHot)
            {
                changed = true;
            }

            double totalHours = Api?.World?.Calendar?.TotalHours ?? 0d;
            if (lastCalendarHours < 0d) lastCalendarHours = totalHours;
            float hours = (float)Math.Max(0d, totalHours - lastCalendarHours);
            lastCalendarHours = totalHours;
            if (UpdateStewState(atSimmer, atKeepWarm, dt, hours, stove))
            {
                changed = true;
            }

            return changed;
        }

        private bool TickStandalone(float dt)
        {
            bool changed = false;
            float prevTemp = Stew.CurrentTempF;
            bool wasHot = Stew.IsHot;

            float desiredTemp = Stew.IsLit ? BlockEternalStewPot.SimmerTempC : BlockEternalStewPot.AmbientTempC;
            float rate = Stew.CurrentTempF < desiredTemp
                ? BlockEternalStewPot.HeatUpRateCPerSec
                : BlockEternalStewPot.CoolDownRateCPerSec;

            if (Math.Abs(Stew.CurrentTempF - desiredTemp) > 0.01f)
            {
                float delta = rate * dt;
                if (Stew.CurrentTempF < desiredTemp)
                {
                    Stew.CurrentTempF = Math.Min(desiredTemp, Stew.CurrentTempF + delta);
                }
                else
                {
                    Stew.CurrentTempF = Math.Max(desiredTemp, Stew.CurrentTempF - delta);
                }
                changed = true;
            }

            Stew.TargetTempF = desiredTemp;
            bool atSimmer = Stew.CurrentTempF >= BlockEternalStewPot.SimmerTempC - 0.1f;
            bool atKeepWarm = Stew.CurrentTempF >= BlockEternalStewPot.KeptWarmTempC - 0.1f;
            Stew.IsHot = atKeepWarm;

            if (Math.Abs(Stew.CurrentTempF - prevTemp) > 0.01f || wasHot != Stew.IsHot)
            {
                changed = true;
            }

            double totalHours = Api?.World?.Calendar?.TotalHours ?? 0d;
            if (lastCalendarHours < 0d) lastCalendarHours = totalHours;
            float hours = (float)Math.Max(0d, totalHours - lastCalendarHours);
            lastCalendarHours = totalHours;
            if (UpdateStewState(atSimmer, atKeepWarm, dt, hours, null))
            {
                changed = true;
            }

            return changed;
        }

        private float DetermineDesiredTempC(BlockEntityEternalStewStove stove)
        {
            float sourceTemp = stove?.CurrentTemperatureC ?? BlockEternalStewPot.AmbientTempC;
            sourceTemp = Math.Max(BlockEternalStewPot.AmbientTempC, sourceTemp);

            if (IsSimmeringStage())
            {
                return Math.Min(BlockEternalStewPot.SimmerTempC, sourceTemp);
            }

            bool hasActiveHeat = stove?.IsBurning == true && stove.HasFuel;
            if (hasActiveHeat && Stew.HasCookedContents)
            {
                return BlockEternalStewPot.KeptWarmTempC;
            }

            return Math.Max(BlockEternalStewPot.AmbientTempC, Math.Min(BlockEternalStewPot.SimmerTempC, sourceTemp));
        }

        private bool UpdateStewState(bool atSimmer, bool atKeepWarm, float dt, float hours, BlockEntityEternalStewStove stove)
        {
            bool changed = false;
            EsStewState prevState = Stew.State;

            if (HasPendingIngredients)
            {
                if (atSimmer && stove != null)
                {
                    if (Stew.RequiredSimmerTimeSeconds <= 0f)
                    {
                        Stew.RequiredSimmerTimeSeconds = BlockEternalStewPot.CalculateSimmerDurationFromStacks(pendingIngredients);
                    }

                    Stew.SimmerTimeSeconds = Math.Min(Stew.SimmerTimeSeconds + dt, Math.Max(1f, Stew.RequiredSimmerTimeSeconds));
                    Stew.State = Stew.SimmerTimeSeconds >= Stew.RequiredSimmerTimeSeconds
                        ? EsStewState.Cooked
                        : EsStewState.Simmering;
                    if (Stew.State == EsStewState.Simmering || Stew.State == EsStewState.Cooked)
                    {
                        Stew.HasCookedOnce = true;
                    }
                    changed = true;

                    if (Stew.State == EsStewState.Cooked && FinalizePendingIngredients(stove))
                    {
                        changed = true;
                    }
                }
                else
                {
                    if (Stew.State != EsStewState.Raw)
                    {
                        Stew.State = EsStewState.Raw;
                        changed = true;
                    }
                    Stew.SimmerTimeSeconds = 0f;
                }
            }
            else if (atSimmer && (Stew.State == EsStewState.Raw || Stew.State == EsStewState.Simmering))
            {
                EsStewState previousState = Stew.State;
                Stew.State = Stew.HasCookedContents ? EsStewState.KeptWarm : EsStewState.Raw;
                if (Stew.State == EsStewState.KeptWarm)
                {
                    Stew.HasCookedOnce = true;
                }
                Stew.SimmerTimeSeconds = 0f;
                changed = changed || Stew.State != previousState;
            }

            if (Stew.State == EsStewState.Cooked && Stew.HasCookedContents)
            {
                Stew.State = EsStewState.KeptWarm;
                Stew.HasCookedOnce = true;
                changed = true;
            }

            if (Stew.State == EsStewState.Cooling && Stew.HasCookedContents && atKeepWarm)
            {
                Stew.State = EsStewState.KeptWarm;
                Stew.CoolingHours = 0f;
                Stew.ResetPerishAccumulator();
                changed = true;
            }

            if (Stew.State == EsStewState.KeptWarm && Stew.HasCookedContents)
            {
                if (atKeepWarm)
                {
                    Stew.CoolingHours = 0f;
                    Stew.WarmAgeHours += hours;
                    Stew.ResetPerishAccumulator();
                    changed = true;
                }
                else
                {
                    Stew.State = EsStewState.Cooling;
                    changed = true;
                }
            }
            else if (Stew.HasCookedContents && Stew.State == EsStewState.Cooling)
            {
                Stew.CoolingHours += hours;
                if (Stew.HasServings
                    && Stew.ApplyCoolingPerish(hours, Math.Max(0.1f, coolingPerishHours)))
                {
                    changed = true;
                    MarkStewVisualDirty();
                }
            }

            return changed;
        }

        private void ClientSimmerEffects(float dt)
        {
            if (Api == null || Api.Side != EnumAppSide.Client) return;
            EnsureRenderer();
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            bool skipDefault = base.OnTesselation(mesher, tesselator);
            MeshData mesh = GetOrCreateStewMesh();
            if (mesh != null)
            {
                mesher.AddMeshData(mesh);
            }
            return skipDefault;
        }

        private MeshData GetOrCreateStewMesh()
        {
            if (Api == null || Api.Side != EnumAppSide.Client) return null;
            if (Stew == null) return null;
            if (!HasRenderableStew()) return null;

            if (!stewMeshDirty && stewMesh != null)
            {
                return stewMesh;
            }

            if (capi == null)
            {
                capi = Api as ICoreClientAPI;
            }
            if (mealMeshBuilder == null && capi != null)
            {
                mealMeshBuilder = capi.ModLoader.GetModSystem<EsMealMeshBuilder>(true);
            }
            if (mealMeshBuilder == null || capi == null)
            {
                return null;
            }

            // Broth-only path: render the dominant liquid until solid ingredients are present.
            if (IsBrothOnly())
            {
                MeshData brothMesh = TryBuildBrothMesh();
                if (brothMesh == null) return null;
                return FinalizeStewMesh(brothMesh);
            }
            else if (Stew != null && Stew.BaseLiquidLitres > EsStewData.LiquidEpsilon)
            {
                if (EsDebugFlags.LogDebug)
                {
                    capi?.World?.Logger?.Notification("[EternalStew] Broth skipped: units={0} satiety={1} baseLiquid={2}", Stew.TotalSolidContentUnits, Stew.TotalSatietyMass, Stew.BaseLiquidLitres);
                }
            }

            ItemStack[] renderStacks = BuildVisualStacks();
            EsVisualDescriptor descriptor = EsVisualSelector.BuildDescriptor(renderStacks, Stew.BaseLiquidLitres > EsStewData.LiquidEpsilon, Stew.IsRotten);
            if (!descriptor.HasRenderableContents)
            {
                bool skipTransform;
                return FinalizeStewMesh(TryBuildFallbackMesh(Array.Empty<ItemStack>(), out skipTransform));
            }

            if (EsDebugFlags.LogDebug)
            {
                capi?.World?.Logger?.Notification(
                    "[EternalStew] Pot visual descriptor layout={0} stacks={1}",
                    descriptor.Layout,
                    string.Join(";", renderStacks.Select(s => s?.Collectible?.Code?.ToShortString() ?? "(null)"))
                );
            }

            MeshData mesh = mealMeshBuilder.GenFoodMixMesh(descriptor, null);
            if (mesh == null)
            {
                if (EsDebugFlags.LogDebug)
                {
                    capi?.World?.Logger?.Notification("[EternalStew] Stew mesh skipped: ES mesh builder returned null. stacks={0}, layout={1}", renderStacks.Length, descriptor.Layout);
                }

                bool skipTransform;
                mesh = TryBuildFallbackMesh(renderStacks, out skipTransform);
                if (mesh == null)
                {
                    return null;
                }
                if (!skipTransform)
                {
                    TransformStewMesh(mesh, CalculateFillRatio());
                }
                return FinalizeStewMesh(mesh);
            }

            TransformStewMesh(mesh, CalculateFillRatio());
            return FinalizeStewMesh(mesh);
        }

        private (float scaleXZ, float height, float baseFloor) GetStewSurfaceTransform(float fillRatio)
        {
            // Fixed footprint to the inner cavity; only translate with fill height
            const float innerFootprint = 10f;    // inner cavity ~10x10 (walls at 3..13)
            const float contentsPlaneSize = 11f; // contents shape spans 2.5..13.5
            float scale = innerFootprint / contentsPlaneSize * 0.96f; // pull in slightly to avoid wall clipping

            // heights: keep well below the rim; translate with fill height
            const float baseFloor = -0.02f;
            float height = GameMath.Lerp(0.05f, 0.26f, fillRatio); // raised slightly to sit closer to broth level

            return (scale, height, baseFloor);
        }

        private (float scaleXZ, float height, float baseFloor) GetWaterSurfaceTransform(float fillRatio)
        {
            // Single-cavity footprint: 10x10 target on contents plane of size ~11
            const float footprint = 10.0f;
            const float contentsPlaneSize = 11f;
            float scale = footprint / contentsPlaneSize;

            // Keep within pot; raise base to make low fills visible
            const float baseFloor = 0.02f;
            float height = GameMath.Lerp(0.02f, 0.22f, fillRatio);
            return (scale, height, baseFloor);
        }

        private bool HasRenderableStew()
        {
            if (Stew == null) return false;
            if (Stew.IsRotten) return true;
            if (Stew.HasServings) return true;
            return Stew.BaseLiquidLitres > EsStewData.LiquidEpsilon;
        }

        private bool IsBrothOnly()
        {
            if (Stew == null) return false;
            if (Stew.IsRotten) return false;
            bool hasBroth = Stew.BaseLiquidLitres > EsStewData.LiquidEpsilon;
            return hasBroth && !Stew.HasServings && !HasPendingIngredients;
        }

        private ItemStack[] BuildVisualStacks()
        {
            if (Stew?.VisualIngredients != null && Stew.VisualIngredients.Length > 0)
            {
                List<ItemStack> stacks = new List<ItemStack>(Stew.VisualIngredients.Length);
                if (EsDebugFlags.LogDebug)
                {
                    capi?.World?.Logger?.Notification("[EternalStew] Stew mesh building from VisualIngredients len={0}", Stew.VisualIngredients.Length);
                }
                for (int i = 0; i < Stew.VisualIngredients.Length; i++)
                {
                    ItemStack source = Stew.VisualIngredients[i];
                    if (source == null) continue;
                    ItemStack clone = source.Clone();
                    if (clone.StackSize <= 0) clone.StackSize = 1;
                    clone.ResolveBlockOrItem(Api?.World);
                    stacks.Add(clone);
                    if (EsDebugFlags.LogDebug && i < 3)
                    {
                        capi?.World?.Logger?.Notification("[EternalStew]  part#{0} code={1} stack={2}", i, clone.Collectible?.Code?.ToShortString() ?? "(null)", clone.StackSize);
                    }
                }
                if (stacks.Count > 0)
                {
                    return stacks.ToArray();
                }
            }

            if (Stew == null || Stew.BaseLiquidLitres <= EsStewData.LiquidEpsilon)
            {
                if (EsDebugFlags.LogDebug)
                {
                    capi?.World?.Logger?.Notification("[EternalStew] Stew mesh skipped: no serving contents and no broth.");
                }
                return Array.Empty<ItemStack>();
            }

            Item fallback = Api?.World?.GetItem(new AssetLocation("game:redmeat-raw")) ?? Api?.World?.GetItem(new AssetLocation("game:poultry-raw"));
            if (fallback == null)
            {
                if (EsDebugFlags.LogDebug)
                {
                    capi?.World?.Logger?.Notification("[EternalStew] Stew mesh skipped: no fallback ingredient available.");
                }
                return Array.Empty<ItemStack>();
            }
            return new[] { new ItemStack(fallback, 1) };
        }

        public EsVisualDescriptor GetVisualDescriptorForExport()
        {
            ItemStack[] renderStacks = BuildVisualStacks();
            return EsVisualSelector.BuildDescriptor(renderStacks, Stew?.BaseLiquidLitres > EsStewData.LiquidEpsilon, Stew?.IsRotten == true);
        }

        private float CalculateFillRatio()
        {
            float capacity = Math.Max(0.0001f, BlockEternalStewPot.DefaultCapacityLitres);
            float liquidRatio = Math.Max(0f, Stew.BaseLiquidLitres) / capacity;
            float ingredientFillEquivalent = Stew.TotalSolidContentUnits * EsStewBalance.BrothLitresPerSolidContentUnit / capacity;
            float ratio = Math.Max(liquidRatio, ingredientFillEquivalent);
            if (ratio <= 0f && (Stew.HasServings || Stew.HasBaseLiquid))
            {
                ratio = 0.08f;
            }
            return GameMath.Clamp(ratio, 0.05f, 0.95f);
        }

        private MeshData FinalizeStewMesh(MeshData mesh)
        {
            if (mesh == null) return null;
            if (ShouldShowLid())
            {
                // Hide contents under lid; renderer will draw lid if available
                if (lidRenderer == null)
                {
                    return GetLidMesh();
                }
                stewMesh = null;
                stewMeshDirty = false;
                return null;
            }
            AttachLidIfNeeded(mesh);
            stewMesh = mesh;
            stewMeshDirty = false;
            return stewMesh;
        }

        private void TransformStewMesh(MeshData mesh, float fillRatio)
        {
            if (mesh == null) return;
            var (scale, height, baseFloor) = GetStewSurfaceTransform(fillRatio);
            float scaleY = 1.0f; // keep vertical scale neutral; only translate for height
            // Slightly reduced XY footprint to avoid clipping while filling most of the cavity
            mesh.Scale(new Vec3f(0.5f, 0f, 0.5f), scale * 3.05f, scaleY, scale * 3.05f);
            mesh.Translate(0f, baseFloor + height, 0f);
        }

        private void AttachLidIfNeeded(MeshData mesh)
        {
            if (mesh == null) return;
            if (!ShouldShowLid()) return;
            MeshData lid = GetLidMesh();
            if (lid == null) return;
            mesh.AddMeshData(lid.Clone());
        }

        internal bool ShouldShowLid()
        {
            bool hasFood = HasPendingIngredients || Stew?.HasServings == true;
            return hasFood && Stew != null && (Stew.State == EsStewState.Raw || Stew.State == EsStewState.Simmering);
        }

        internal MeshData GetLidMesh()
        {
            if (capi == null) return null;
            if (lidMeshCached != null) return lidMeshCached.Clone();
            AssetLocation path = lidShapeLoc.WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            Shape shape = Shape.TryGet(capi, path);
            if (shape == null) return null;
            MeshData mesh;
            Vec3f rot = Block?.Shape?.RotateXYZCopy ?? new Vec3f();
            // Use Collectible overload so #copper textures resolve from the block's texture set
            capi.Tesselator.TesselateShape(Block, shape, out mesh, rot, null, null);
            lidMeshCached = mesh;
            return mesh?.Clone();
        }

        private MeshData TryBuildFallbackMesh(ItemStack[] stacks, out bool skipTransform)
        {
            skipTransform = false;
            if (capi == null || stacks == null || stacks.Length == 0) return null;
            ItemStack first = stacks.FirstOrDefault(s => s != null);
            if (first == null) return null;

            MeshData mesh = null;
            if (first.Block != null)
            {
                mesh = capi.TesselatorManager.GetDefaultBlockMesh(first.Block);
            }

            // If no block mesh, fall back to a simple slab
            if (mesh == null)
            {
                MeshData slab = TryBuildBrothMesh();
                if (slab != null)
                {
                    skipTransform = true;
                    if (EsDebugFlags.LogDebug)
                    {
                        capi.World.Logger.Notification("[EternalStew] Fallback stew slab used.");
                    }
                }
                return slab;
            }

            MeshData clone = mesh.Clone();
            clone.Scale(new Vec3f(0.5f, 0f, 0.5f), 0.8f, 0.2f, 0.8f);
            clone.Translate(0f, 0.08f, 0f);
            if (EsDebugFlags.LogDebug)
            {
                capi.World.Logger.Notification("[EternalStew] Fallback stew mesh used (default block mesh).");
            }
            return clone;
        }

        private MeshData TryBuildBrothMesh()
        {
            if (capi == null) return null;
            AssetLocation path = contentsShapeLoc.WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            if (contentsShape == null)
            {
                contentsShape = Shape.TryGet(capi, path);
            }
            if (contentsShape == null) return null;

            ItemStack stack = Stew?.BrothMixture?.GetDominantSourceStack();
            stack?.ResolveBlockOrItem(capi.World);
            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(stack);
            bool usingDefaultTexture = props?.Texture == null || !HasTextureAsset(props.Texture);
            CompositeTexture texture = usingDefaultTexture
                ? new CompositeTexture(EsBrothVisuals.DefaultTexture.Clone())
                : props.Texture.Clone();
            int glowLevel = usingDefaultTexture ? 0 : props.GlowLevel;

            if (stack == null)
            {
                Item fallbackItem = capi.World.GetItem(new AssetLocation("game:waterportion"));
                if (fallbackItem == null) return null;
                stack = new ItemStack(fallbackItem);
            }

            float fillRatio = CalculateFillRatio();
            float itemsPerLitre = props?.ItemsPerLitre > 0f ? props.ItemsPerLitre : 1f;
            stack.StackSize = Math.Max(1, (int)Math.Ceiling(
                fillRatio * itemsPerLitre * BlockEternalStewPot.DefaultCapacityLitres));

            MeshData mesh;
            Vec3f rot = new Vec3f(Block?.Shape?.rotateX ?? 0f, Block?.Shape?.rotateY ?? 0f, Block?.Shape?.rotateZ ?? 0f);
            try
            {
                capi.Tesselator.TesselateShape(
                    "eternalstewpot-contents",
                    contentsShape,
                    out mesh,
                    new ContainerTextureSource(capi, stack, texture),
                    rot,
                    glowLevel,
                    0,
                    0,
                    null,
                    null);
            }
            catch (Exception e)
            {
                if (usingDefaultTexture)
                {
                    capi.World.Logger.Warning(
                        "[EternalStew] Could not build the default broth-only surface: {0}",
                        e.Message);
                    return null;
                }

                texture = new CompositeTexture(EsBrothVisuals.DefaultTexture.Clone());
                glowLevel = 0;
                capi.Tesselator.TesselateShape(
                    "eternalstewpot-contents",
                    contentsShape,
                    out mesh,
                    new ContainerTextureSource(capi, stack, texture),
                    rot,
                    glowLevel,
                    0,
                    0,
                    null,
                    null);
                usingDefaultTexture = true;
            }
            var (scale, height, baseFloor) = GetWaterSurfaceTransform(fillRatio);
            float translateY = baseFloor + Math.Min(liquidMaxYTranslate, fillRatio * liquidMaxYTranslate);
            // Use the cavity-based scale directly to avoid multi-block oversizing
            mesh.Scale(new Vec3f(0.5f, 0f, 0.5f), scale, 1f, scale);
            // Make water opaque to avoid seeing through the pot beneath
            if (mesh.Rgba != null)
            {
                for (int i = 3; i < mesh.Rgba.Length; i += 4) mesh.Rgba[i] = 255;
            }
            int quadCount = mesh.VerticesCount / 4;
            if (quadCount > 0)
            {
                mesh.RenderPassesAndExtraBits = new short[quadCount];
                for (int i = 0; i < quadCount; i++)
                {
                    mesh.RenderPassesAndExtraBits[i] = (short)EnumChunkRenderPass.Liquid;
                }
            }
            mesh.Translate(0f, translateY, 0f);
            if (EsDebugFlags.LogDebug)
            {
                capi.World.Logger.Notification(
                    "[EternalStew] Broth plane mesh built (fillRatio={0:0.###}, source={1}, defaultTexture={2})",
                    fillRatio,
                    stack.Collectible?.Code?.ToShortString() ?? "(missing)",
                    usingDefaultTexture);
            }
            return mesh;
        }

        private bool HasTextureAsset(CompositeTexture texture)
        {
            if (capi?.Assets == null || texture?.Base == null) return false;

            if (texture.Base.EndsWithWildCard)
            {
                string prefix = texture.Base.Path.Substring(0, texture.Base.Path.Length - 1);
                return capi.Assets.GetManyInCategory("textures", prefix, texture.Base.Domain, false).Count > 0;
            }

            AssetLocation assetLoc = texture.Base.Clone()
                .WithPathPrefixOnce("textures/")
                .WithPathAppendixOnce(".png");
            return capi.Assets.Exists(assetLoc);
        }

        private bool IsSimmeringStage()
        {
            if (Stew == null) return false;
            if (HasPendingIngredients) return true;
            return Stew.State == EsStewState.Raw || Stew.State == EsStewState.Simmering;
        }

        private bool IsKeptWarmStage()
        {
            if (Stew == null) return false;
            return !HasPendingIngredients && Stew.State == EsStewState.KeptWarm && Stew.HasCookedContents;
        }

        internal float GetBurnRateMultiplier()
        {
            // Configurable absolute burn rates: normal simmer vs kept-warm
            float simmerMult = EsConfig.Current?.SimmerBurnRateMult ?? 0.25f;
            float keepWarmMult = EsConfig.Current?.KeepWarmBurnRateMult ?? 0.125f;
            return IsKeptWarmStage() ? keepWarmMult : simmerMult;
        }

        private void EnsureRenderer()
        {
            if (capi == null || lidRenderer != null) return;
            lidRenderer = new EternalStewPotRenderer(capi, this);
            capi.Event.RegisterRenderer(lidRenderer, EnumRenderStage.Opaque, "eternalstewpotlid");
        }

        private void DisposeRenderer()
        {
            if (lidRenderer == null) return;
            capi?.Event?.UnregisterRenderer(lidRenderer, EnumRenderStage.Opaque);
            lidRenderer.Dispose();
            lidRenderer = null;
        }
    }
}
