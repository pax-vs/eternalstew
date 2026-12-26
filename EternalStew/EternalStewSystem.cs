using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Client;
using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace EternalStew
{
    // Mod entry point. Wires JSON class/entityClass names to C# types and sets up client/server hooks.
    public class EternalStewSystem : ModSystem
    {
        private GuiHudEternalStewBuffs stewHud;
        private long stewHudTickId = -1;
        private ICoreClientAPI capi;
        private ICoreServerAPI sapi;
        private GuiDialogEternalStewInfo infoDialog;
        private readonly Dictionary<long, long> chunkRetentionLogMs = new Dictionary<long, long>();
        private const long ChunkRetentionLogIntervalMs = 2000;
        private const string NetworkChannelName = "eternalstew";
        private readonly HashSet<long> trackedColumns = new HashSet<long>();
        private IServerNetworkChannel serverChannel;
        private IClientNetworkChannel clientChannel;

        public override void Start(ICoreAPI api)
        {
            base.Start(api);

            if (EsDebugFlags.LogDebug)
            {
                api.Logger.Notification("[EternalStew] EternalStewSystem.Start() called.");
            }

            // User config is file-backed and safe to read before asset JSONs are indexed.
            EsConfig.Load(api);
            api.Network.RegisterChannel(NetworkChannelName)
                .RegisterMessageType<EsConfigSyncPacket>();

            api.RegisterBlockClass(
                "BlockEternalStewPot",
                typeof(BlockEternalStewPot)
            );

            api.RegisterBlockClass(
                "BlockEternalStewStove",
                typeof(BlockEternalStewStove)
            );

            api.RegisterBlockClass(
                "BlockMealEternalStewBowl",
                typeof(BlockMealEternalStewBowl)
            );

            api.RegisterItemClass(
                "ItemEternalStewNutritionPortion",
                typeof(ItemEternalStewNutritionPortion)
            );

            api.RegisterBlockEntityClass(
                "BlockEntityEternalStewPot",
                typeof(BlockEntityEternalStewPot)
            );

            api.RegisterBlockEntityClass(
                "BlockEntityEternalStewStove",
                typeof(BlockEntityEternalStewStove)
            );

            EsHydrationCompat.Initialize(api);
            EsMealMultiplier.Initialize(api);

        }

        public override void AssetsLoaded(ICoreAPI api)
        {
            base.AssetsLoaded(api);

            EsVisualTokenRegistry.Load(api);
            EsIngredientResolver.Load(api);
            EsLiquidRuleResolver.Load(api);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            base.StartServerSide(api);
            sapi = api;
            serverChannel = api.Network.GetChannel(NetworkChannelName);
            api.Event.PlayerNowPlaying += OnPlayerNowPlaying;

            api.ChatCommands.Create("eternalstew")
                .WithDescription(Lang.Get("eternalstew:command-description"))
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("age")
                    .WithDescription(Lang.Get("eternalstew:command-age-description"))
                    .RequiresPlayer()
                    .WithArgs(api.ChatCommands.Parsers.Float("days"))
                    .HandleWith(OnAgeStewCommand)
                .EndSubCommand();

            if (EsDebugFlags.LogDebug)
            {
                api.Logger.Notification("[EternalStew] Server side init OK.");
            }

            if (EsDebugFlags.LogChunkRetention)
            {
                api.Event.ChunkDirty += OnChunkDirty;
                api.Event.ChunkColumnLoaded += OnChunkColumnLoaded;
                api.Event.ChunkColumnUnloaded += OnChunkColumnUnloaded;
            }
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            base.StartClientSide(api);
            capi = api;
            clientChannel = api.Network.GetChannel(NetworkChannelName);
            clientChannel.SetMessageHandler<EsConfigSyncPacket>(OnServerConfigSync);

            if (EsDebugFlags.LogDebug)
            {
                api.Logger.Notification("[EternalStew] Client side init OK.");
            }

            stewHud = new GuiHudEternalStewBuffs(api);
            stewHudTickId = api.World.RegisterGameTickListener(_ => UpdateStewHud(api), 500);
        }

        private void OnPlayerNowPlaying(IServerPlayer player)
        {
            if (EsConfig.Current?.EnableAgeBonuses == false)
            {
                BlockMealStewBonus.ClearActiveAgeBonuses(player?.Entity as EntityPlayer);
            }

            if (serverChannel == null)
            {
                sapi?.Logger.Error("[EternalStew] Config sync channel is unavailable.");
                return;
            }

            serverChannel.SendPacket(EsConfig.ToSyncPacket(), player);
        }

        private TextCommandResult OnAgeStewCommand(TextCommandCallingArgs args)
        {
            float days = args[0] is float parsedDays ? parsedDays : float.NaN;
            if (!float.IsFinite(days) || days < 0f)
            {
                return TextCommandResult.Error(
                    Lang.GetL(args.LanguageCode, "eternalstew:command-age-invalid"));
            }

            BlockSelection selection = args.Caller.Player?.CurrentBlockSelection;
            if (selection?.Position == null)
            {
                return TextCommandResult.Error(
                    Lang.GetL(args.LanguageCode, "eternalstew:command-age-no-pot"));
            }

            BlockEntityEternalStewPot pot = sapi?.World?.BlockAccessor
                ?.GetBlockEntity(selection.Position) as BlockEntityEternalStewPot;
            if (pot == null
                && sapi?.World?.BlockAccessor?.GetBlockEntity(selection.Position.UpCopy())
                    is BlockEntityEternalStewPot potAbove)
            {
                pot = potAbove;
            }

            if (pot?.Stew?.HasCookedContents != true)
            {
                return TextCommandResult.Error(
                    Lang.GetL(args.LanguageCode, "eternalstew:command-age-no-stew"));
            }

            float hoursPerDay = Math.Max(0f, sapi?.World?.Calendar?.HoursPerDay ?? 24f);
            float hoursToAdd = days * hoursPerDay;
            if (!float.IsFinite(hoursToAdd)
                || !float.IsFinite(pot.Stew.WarmAgeHours + hoursToAdd))
            {
                return TextCommandResult.Error(
                    Lang.GetL(args.LanguageCode, "eternalstew:command-age-invalid"));
            }

            lock (pot.InteractionLock)
            {
                pot.Stew.WarmAgeHours += hoursToAdd;
                pot.MarkStewVisualDirty();
            }

            float totalDays = BlockEternalStewPot.GetStewAgeDays(sapi, pot.Stew);
            return TextCommandResult.Success(Lang.GetL(
                args.LanguageCode,
                "eternalstew:command-age-success",
                days.ToString("0.##"),
                totalDays.ToString("0.##")));
        }

        private void OnServerConfigSync(EsConfigSyncPacket packet)
        {
            EsConfig.ApplySyncedServerConfig(capi, packet);
        }

        public void ShowBlockInfoDialog(BlockPos pos, string title, IPlayer player)
        {
            if (capi?.World == null) return;
            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
            if (be == null) return;

            StringBuilder sb = new StringBuilder();
            be.GetBlockInfo(player, sb);
            string text = sb.ToString().TrimEnd();
            if (string.IsNullOrWhiteSpace(text))
            {
                text = Lang.Get("eternalstew:blockinfo-unavailable");
            }

            if (infoDialog == null)
            {
                infoDialog = new GuiDialogEternalStewInfo(capi, title, text);
            }
            else
            {
                infoDialog.SetText(title, text);
            }

            if (!infoDialog.IsOpened())
            {
                infoDialog.TryOpen();
            }
        }

        private void UpdateStewHud(ICoreClientAPI api)
        {
            if (stewHud == null || api?.World == null) return;

            bool hasEffects = EsConfig.Current.ShowBonusHud
                && EsConfig.Current.EnableAgeBonuses
                && stewHud.HasActiveEffects();
            if (hasEffects)
            {
                if (!stewHud.IsOpened())
                {
                    stewHud.TryOpen();
                }
                stewHud.UpdateHud();
            }
            else if (stewHud.IsOpened())
            {
                stewHud.TryClose();
            }
        }

        private void OnChunkDirty(Vec3i chunkCoord, IWorldChunk chunk, EnumChunkDirtyReason reason)
        {
            if (!EsDebugFlags.LogChunkRetention || sapi == null || chunk == null) return;

            Dictionary<BlockPos, BlockEntity> blockEntities = chunk.BlockEntities;
            if (blockEntities == null || blockEntities.Count == 0) return;

            int potCount = 0;
            int stoveCount = 0;
            BlockPos potPos = null;
            BlockPos stovePos = null;

            foreach (KeyValuePair<BlockPos, BlockEntity> entry in blockEntities)
            {
                if (entry.Value is BlockEntityEternalStewPot)
                {
                    potCount++;
                    if (potPos == null)
                    {
                        potPos = entry.Key;
                    }
                }
                else if (entry.Value is BlockEntityEternalStewStove)
                {
                    stoveCount++;
                    if (stovePos == null)
                    {
                        stovePos = entry.Key;
                    }
                }
            }

            if (potCount == 0 && stoveCount == 0) return;

            long nowMs = sapi.World.ElapsedMilliseconds;
            long chunkIndex = sapi.WorldManager.ChunkIndex3D(chunkCoord.X, chunkCoord.Y, chunkCoord.Z);
            if (chunkRetentionLogMs.TryGetValue(chunkIndex, out long lastMs) && nowMs - lastMs < ChunkRetentionLogIntervalMs)
            {
                return;
            }
            chunkRetentionLogMs[chunkIndex] = nowMs;

            string potPosText = potPos == null ? "-" : $"{potPos.X},{potPos.Y},{potPos.Z}";
            string stovePosText = stovePos == null ? "-" : $"{stovePos.X},{stovePos.Y},{stovePos.Z}";

            sapi.Logger.Notification(
                "[EternalStew] ChunkDirty reason={0} chunk={1},{2},{3} pots={4} stoves={5} potPos={6} stovePos={7}",
                reason,
                chunkCoord.X,
                chunkCoord.Y,
                chunkCoord.Z,
                potCount,
                stoveCount,
                potPosText,
                stovePosText
            );
        }

        private void OnChunkColumnLoaded(Vec2i chunkCoord, IWorldChunk[] chunks)
        {
            if (!EsDebugFlags.LogChunkRetention || sapi == null || chunks == null) return;

            int potCount = 0;
            int stoveCount = 0;
            BlockPos potPos = null;
            BlockPos stovePos = null;

            foreach (IWorldChunk chunk in chunks)
            {
                if (chunk?.BlockEntities == null || chunk.BlockEntities.Count == 0) continue;

                foreach (KeyValuePair<BlockPos, BlockEntity> entry in chunk.BlockEntities)
                {
                    if (entry.Value is BlockEntityEternalStewPot)
                    {
                        potCount++;
                        if (potPos == null)
                        {
                            potPos = entry.Key;
                        }
                    }
                    else if (entry.Value is BlockEntityEternalStewStove)
                    {
                        stoveCount++;
                        if (stovePos == null)
                        {
                            stovePos = entry.Key;
                        }
                    }
                }
            }

            if (potCount == 0 && stoveCount == 0) return;

            long columnIndex = sapi.WorldManager.MapChunkIndex2D(chunkCoord.X, chunkCoord.Y);
            trackedColumns.Add(columnIndex);

            string potPosText = potPos == null ? "-" : $"{potPos.X},{potPos.Y},{potPos.Z}";
            string stovePosText = stovePos == null ? "-" : $"{stovePos.X},{stovePos.Y},{stovePos.Z}";

            sapi.Logger.Notification(
                "[EternalStew] ChunkColumnLoaded col={0},{1} pots={2} stoves={3} potPos={4} stovePos={5}",
                chunkCoord.X,
                chunkCoord.Y,
                potCount,
                stoveCount,
                potPosText,
                stovePosText
            );
        }

        private void OnChunkColumnUnloaded(Vec3i chunkCoord)
        {
            if (!EsDebugFlags.LogChunkRetention || sapi == null) return;

            long columnIndex = sapi.WorldManager.MapChunkIndex2D(chunkCoord.X, chunkCoord.Z);
            if (!trackedColumns.Contains(columnIndex)) return;

            trackedColumns.Remove(columnIndex);
            sapi.Logger.Notification(
                "[EternalStew] ChunkColumnUnloaded col={0},{1}",
                chunkCoord.X,
                chunkCoord.Z
            );
        }
    }
}
