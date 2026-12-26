using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EternalStew
{
    public class BlockEntityEternalStewStove : BlockEntity, IHeatSource
    {
        private class OvenFuelTextureSource : ITexPositionSource
        {
            private readonly ICoreClientAPI capi;
            private readonly Shape shape;

            public OvenFuelTextureSource(ICoreClientAPI capi, Shape shape)
            {
                this.capi = capi;
                this.shape = shape;
            }

            public Size2i AtlasSize => capi.BlockTextureAtlas.Size;

            public TextureAtlasPosition this[string textureCode]
            {
                get
                {
                    AssetLocation texturePath;
                    if (shape.Textures == null || !shape.Textures.TryGetValue(textureCode, out texturePath))
                    {
                        texturePath = new AssetLocation(textureCode);
                    }

                    TextureAtlasPosition texPos = capi.BlockTextureAtlas[texturePath];
                    if (texPos == null)
                    {
                        int textureId;
                        if (!capi.BlockTextureAtlas.GetOrInsertTexture(texturePath, out textureId, out texPos, null, 0f))
                        {
                            capi.World.Logger.Warning("[EternalStew] Missing ovenfuel texture {0}", texturePath);
                            return capi.BlockTextureAtlas.UnknownTexturePosition;
                        }
                    }

                    return texPos;
                }
            }
        }
        private float storedFuelSeconds = 0f;
        private static int MaxFuelItems => EsConfig.Current?.MaxFuelItems ?? 32; // limit by pieces, not total burn seconds
        private float furnaceTemperature = 20f;
        private float targetTemperature = 600f;
        private bool isLit = false;
        private bool hadFuelVisual;
        private readonly Queue<float> fuelVisualChunks = new Queue<float>();
        private float drainingChunkSeconds;
        private int lastRenderedFuelLogs;
        private Random prng;
        private const long RetentionLogIntervalMs = 2000;
        private long lastRetentionLogMs = -1;

        private const float HeatGainPerSecond = 6f;
        private const float CoolRatePerSecond = 2f;
        private const float FuelEpsilon = 0.0001f;
        private const int MaxFuelVisualLogs = 6;
        private const string FuelSecondsAttrKey = "es_fuelSeconds";
        private const string TempAttrKey = "es_temp";
        private const string TargetTempAttrKey = "es_targetTemp";
        private const string IsLitAttrKey = "es_isLit";
        private const string ActiveFuelChunkAttrKey = "es_activeFuelChunk";
        private const string FuelChunksAttrKey = "es_fuelChunks";
        private static readonly string[] OvenFuelElements = new[]
        {
            "firewood1",
            "firewood2",
            "firewood3",
            "firewood4",
            "firewood5",
            "firewood6"
        };

        public float CurrentTemperatureC => furnaceTemperature;
        public float TargetTemperatureC => targetTemperature;
        public float FuelBufferSeconds => storedFuelSeconds;
        public bool IsBurning => isLit;
        public bool HasFuel => storedFuelSeconds > 0f;

        // Client-side fuel mesh for visual logs inside the stove
        private MeshData fuelMesh;
        private bool fuelMeshDirty = true;
        private ILoadedSound ambientSound;
        private bool ambientPlaying;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            prng = new Random((Pos != null ? Pos.GetHashCode() : 0) ^ (int)DateTime.Now.Ticks);
            hadFuelVisual = HasFuel;
            lastRenderedFuelLogs = GetVisualLogCount();
            fuelMeshDirty = true;
            RegisterGameTickListener(OnTick, 100);
            UpdateAmbientSoundState();
            LogRetention("initialize", true);
        }

        private void OnTick(float dt)
        {
            if (!EsServerActivity.HasActivePlayers(Api)) return;

            bool changed = false;
            if (isLit && storedFuelSeconds > 0f)
            {
                float burnRate = ResolveBurnRateMultiplier();
                float consumed = Math.Min(storedFuelSeconds, dt * burnRate);
                storedFuelSeconds = Math.Max(0f, storedFuelSeconds - consumed);
                ConsumeVisualFuel(consumed);
                furnaceTemperature = GameMath.Clamp(furnaceTemperature + HeatGainPerSecond * dt, 20f, targetTemperature);
                changed = true;

                if (storedFuelSeconds <= FuelEpsilon)
                {
                    ClearFuelState();
                }
            }
            else
            {
                float previous = furnaceTemperature;
                furnaceTemperature = GameMath.Clamp(furnaceTemperature - CoolRatePerSecond * dt, 20f, targetTemperature);
                if (Math.Abs(previous - furnaceTemperature) > 0.01f)
                {
                    changed = true;
                }
                isLit = false;
            }

            if (changed)
            {
                LogRetention("tick-dirty");
                MarkDirty(false);
            }
            UpdateFuelVisualState();
            UpdateAmbientSoundState();
        }

        public bool TryAddFuel(ItemSlot sourceSlot)
        {
            if (sourceSlot == null || sourceSlot.Itemstack == null) return false;
            if (!BlockEternalStewStove.IsAllowedFuel(sourceSlot.Itemstack)) return false;
            float burnDuration = BlockEternalStewStove.GetFuelBurnDuration(sourceSlot.Itemstack);
            if (burnDuration <= 0f) return false;

            int pieceCount = fuelVisualChunks.Count + (drainingChunkSeconds > 0f ? 1 : 0);
            if (pieceCount == 0 && storedFuelSeconds > 0f)
            {
                pieceCount = 1; // legacy buffer without chunks
            }
            if (pieceCount >= MaxFuelItems) return false;

            storedFuelSeconds += burnDuration;
            fuelVisualChunks.Enqueue(burnDuration);
            targetTemperature = Math.Max(
                targetTemperature,
                BlockEternalStewStove.GetFuelMaxTemperature(sourceSlot.Itemstack));

            sourceSlot.TakeOut(1);
            sourceSlot.MarkDirty();
            MarkDirty(false);
            UpdateFuelVisualState();
            return true;
        }

        public bool TryIgnite(IPlayer byPlayer)
        {
            if (isLit || storedFuelSeconds <= 0f) return false;
            isLit = true;
            MarkDirty(false);
            UpdateAmbientSoundState();
            return true;
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            storedFuelSeconds = tree.GetFloat(FuelSecondsAttrKey, storedFuelSeconds);
            furnaceTemperature = tree.GetFloat(TempAttrKey, furnaceTemperature);
            targetTemperature = tree.GetFloat(TargetTempAttrKey, targetTemperature);
            isLit = tree.GetBool(IsLitAttrKey, isLit);
            drainingChunkSeconds = tree.GetFloat(ActiveFuelChunkAttrKey, 0f);
            fuelVisualChunks.Clear();
            TreeAttribute chunkTree = tree[FuelChunksAttrKey] as TreeAttribute;
            if (chunkTree != null)
            {
                int count = chunkTree.GetInt("count");
                for (int i = 0; i < count; i++)
                {
                    float chunkVal = chunkTree.GetFloat("c" + i);
                    if (chunkVal > 0f)
                    {
                        fuelVisualChunks.Enqueue(chunkVal);
                    }
                }
            }
            if (storedFuelSeconds <= FuelEpsilon)
            {
                ClearFuelState();
            }
            else if (fuelVisualChunks.Count == 0 && drainingChunkSeconds <= 0f)
            {
                drainingChunkSeconds = storedFuelSeconds;
            }
            UpdateFuelVisualState();
            UpdateAmbientSoundState();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetFloat(FuelSecondsAttrKey, storedFuelSeconds);
            tree.SetFloat(TempAttrKey, furnaceTemperature);
            tree.SetFloat(TargetTempAttrKey, targetTemperature);
            tree.SetBool(IsLitAttrKey, isLit);
            if (fuelVisualChunks.Count > 0)
            {
                TreeAttribute chunkTree = new TreeAttribute();
                chunkTree.SetInt("count", fuelVisualChunks.Count);
                int index = 0;
                foreach (float chunk in fuelVisualChunks)
                {
                    chunkTree.SetFloat("c" + index, chunk);
                    index++;
                }
                tree[FuelChunksAttrKey] = chunkTree;
            }
            else
            {
                tree.RemoveAttribute(FuelChunksAttrKey);
            }
            if (drainingChunkSeconds > 0f)
            {
                tree.SetFloat(ActiveFuelChunkAttrKey, drainingChunkSeconds);
            }
            else
            {
                tree.RemoveAttribute(ActiveFuelChunkAttrKey);
            }
        }

        public override void GetBlockInfo(IPlayer forPlayer, System.Text.StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-stove-temperature",
                furnaceTemperature.ToString("0.#"),
                targetTemperature.ToString("0.#")));
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-stove-status",
                EsLang.Get(isLit ? "eternalstew:state-lit" : "eternalstew:state-extinct")));
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-stove-fuel-items",
                GetFuelPieceCount(),
                MaxFuelItems));
            float burnRate = Math.Max(FuelEpsilon, ResolveBurnRateMultiplier());
            IGameCalendar calendar = Api?.World?.Calendar;
            double calendarSpeed = calendar == null
                ? 1d
                : Math.Max(0d, calendar.SpeedOfTime * calendar.CalendarSpeedMul);
            double inGameSecondsRemaining = storedFuelSeconds / burnRate * calendarSpeed;
            double inGameHoursRemaining = Math.Ceiling(inGameSecondsRemaining / 360d) / 10d;
            dsc.AppendLine(FormatFuelBufferInfo(inGameHoursRemaining));
            dsc.AppendLine(EsLang.Get(
                "eternalstew:blockinfo-stove-burn-rate",
                burnRate.ToString("0.###")));
        }

        private static string FormatFuelBufferInfo(double hours)
        {
            const string marker = "\u001f";
            string template = EsLang.Get("eternalstew:blockinfo-stove-fuel-buffer", marker);
            int markerIndex = template.IndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0)
            {
                return string.Concat(template, " ", EsLang.Get("{0} hours", hours));
            }

            string suffix = template.Substring(markerIndex + marker.Length);
            string secondsTemplate = EsLang.Get("eternalstew:duration-seconds", marker);
            int secondsMarkerIndex = secondsTemplate.IndexOf(marker, StringComparison.Ordinal);
            string secondsSuffix = secondsMarkerIndex >= 0
                ? secondsTemplate.Substring(secondsMarkerIndex + marker.Length)
                : string.Empty;

            // Translations not yet updated for this display still carry their old seconds suffix.
            if (suffix == secondsSuffix && suffix.Length > 0)
            {
                return string.Concat(
                    template.Substring(0, markerIndex),
                    EsLang.Get("{0} hours", hours));
            }

            return template.Replace(marker, hours.ToString("0.#"));
        }

        private int GetFuelPieceCount()
        {
            if (storedFuelSeconds <= FuelEpsilon) return 0;

            int count = fuelVisualChunks.Count + (drainingChunkSeconds > 0f ? 1 : 0);
            if (count == 0 && storedFuelSeconds > 0f)
            {
                count = 1;
            }
            return count;
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            bool skipDefaultMesh = base.OnTesselation(mesher, tesselator);

            if (Api is ICoreClientAPI && storedFuelSeconds > 0f)
            {
                MeshData mesh = GetFuelMesh(tesselator);
                if (mesh != null)
                {
                    mesher.AddMeshData(mesh.Clone());
                }
            }

            return skipDefaultMesh;
        }

        private MeshData GetFuelMesh(ITesselatorAPI tesselator)
        {
            if (!(Api is ICoreClientAPI capi)) return null;
            if (!fuelMeshDirty && fuelMesh != null) return fuelMesh;

            AssetLocation loc = new AssetLocation("game", "shapes/block/clay/ovenfuel.json");
            Shape shape = Shape.TryGet(capi, loc);
            if (shape == null) return null;

            var texSource = new OvenFuelTextureSource(capi, shape);
            int logCount = GameMath.Clamp(GetVisualLogCount(), 0, MaxFuelVisualLogs);
            if (logCount <= 0)
            {
                fuelMesh = null;
                fuelMeshDirty = false;
                return null;
            }

            string[] selective = OvenFuelElements.Take(logCount).ToArray();
            MeshData mesh;
            capi.Tesselator.TesselateShape("eternalstew-ovenfuel", shape, out mesh, texSource, null, 0, 0, 0, null, selective);

            // Rotate fuel mesh to match the stove's facing
            Block block = Api.World.BlockAccessor.GetBlock(Pos) as Block;
            string side = block?.Variant?["side"];
            float deg = side switch
            {
                // Match block rotateYByType: north 0, east 270, south 180, west 90
                "east" => 270f,
                "south" => 180f,
                "west" => 90f,
                _ => 0f // default north
            };
            if (deg != 0f)
            {
                mesh.Rotate(new Vec3f(0.5f, 0f, 0.5f), 0f, GameMath.DEG2RAD * deg, 0f);
            }

            fuelMesh = mesh;
            fuelMeshDirty = false;
            return fuelMesh;
        }

        private void UpdateFuelVisualState()
        {
            bool hasFuel = HasFuel;
            int currentLogCount = GetVisualLogCount();
            if (hasFuel != hadFuelVisual || currentLogCount != lastRenderedFuelLogs)
            {
                hadFuelVisual = hasFuel;
                lastRenderedFuelLogs = currentLogCount;
                fuelMeshDirty = true;
                if (Api != null)
                {
                    LogRetention("fuel-visual-dirty");
                    MarkDirty(true);
                }
            }
        }

        private void UpdateAmbientSoundState()
        {
            if (!(Api is ICoreClientAPI capi)) return;
            bool shouldPlay = isLit && storedFuelSeconds > 0f;

            if (shouldPlay && ambientSound == null)
            {
                ambientSound = capi.World.LoadSound(new SoundParams
                {
                    Location = new AssetLocation("game:sounds/environment/fireplace"),
                    ShouldLoop = true,
                    Range = 8f,
                    ReferenceDistance = 2f,
                    Volume = 0.45f,
                    Position = new Vec3f(Pos.X + 0.5f, Pos.Y + 0.25f, Pos.Z + 0.5f)
                });
            }

            if (ambientSound == null) return;

            ambientSound.SetPosition(new Vec3f(Pos.X + 0.5f, Pos.Y + 0.25f, Pos.Z + 0.5f));

            if (shouldPlay && !ambientPlaying)
            {
                ambientSound.Start();
                ambientPlaying = true;
            }
            else if (!shouldPlay && ambientPlaying)
            {
                ambientSound.Stop();
                ambientPlaying = false;
            }
        }

        private void DisposeAmbientSound()
        {
            if (ambientSound != null)
            {
                ambientSound.Stop();
                ambientSound.Dispose();
                ambientSound = null;
            }
            ambientPlaying = false;
        }

        private void ConsumeVisualFuel(float seconds)
        {
            if (seconds <= 0f) return;

            while (seconds > 0f)
            {
                if (drainingChunkSeconds <= 0f)
                {
                    if (fuelVisualChunks.Count == 0)
                    {
                        break;
                    }
                    drainingChunkSeconds = fuelVisualChunks.Dequeue();
                }

                float consumed = Math.Min(drainingChunkSeconds, seconds);
                drainingChunkSeconds -= consumed;
                seconds -= consumed;
                if (drainingChunkSeconds < 0.0001f)
                {
                    drainingChunkSeconds = 0f;
                }
            }
            if (seconds > 0f)
            {
                // leftover seconds will be handled on next tick
            }
        }

        private void ClearFuelState()
        {
            storedFuelSeconds = 0f;
            isLit = false;
            drainingChunkSeconds = 0f;
            fuelVisualChunks.Clear();
        }

        private int GetVisualLogCount()
        {
            if (storedFuelSeconds <= FuelEpsilon) return 0;

            int chunkCount = fuelVisualChunks.Count;
            if (drainingChunkSeconds > 0f)
            {
                chunkCount++;
            }
            if (chunkCount == 0 && storedFuelSeconds > 0f)
            {
                chunkCount = 1;
            }
            return GameMath.Clamp(chunkCount, 0, MaxFuelVisualLogs);
        }
        public void RenderParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking, AdvancedParticleProperties[] particles)
        {
            if (!IsBurning || storedFuelSeconds <= 0f || particles == null || particles.Length == 0)
            {
                return;
            }

            if (prng == null)
            {
                prng = new Random((Pos != null ? Pos.GetHashCode() : 0) ^ (int)DateTime.Now.Ticks);
            }

            float fuelWindow = GameMath.Clamp(storedFuelSeconds, 0f, 90f);
            int logsCount = Math.Max(1, GetVisualLogCount());
            bool fireFull = logsCount > 3;
            double[] x = new double[4];
            float[] z = new float[4];

            for (int i = 0; i < particles.Length; i++)
            {
                if (ShouldSkipParticle(i, fuelWindow))
                {
                    continue;
                }

                if (i >= 4 && logsCount < 3)
                {
                    bool rotated = false;
                    float limit = (float)logsCount * 0.2f + 0.14f;
                    if ((!rotated && z[i % 2] > limit))
                    {
                        continue;
                    }
                }

                AdvancedParticleProperties bps = particles[i];
                if (bps == null)
                {
                    continue;
                }

                bps.WindAffectednesAtPos = 0f;
                bps.basePos.X = pos.X;
                bps.basePos.Y = pos.Y + (fireFull ? 0.09375f : 0.03125f);
                bps.basePos.Z = pos.Z;

                if (i >= 4)
                {
                    bps.basePos.Z += z[i % 2];
                    bps.basePos.X += x[i % 2];
                    bps.basePos.Y += (double)((fireFull ? 4 : 3) / 32f);
                    bps.basePos.X -= (double)(fireFull ? 0.08f : 0.12f);
                }
                else
                {
                    x[i] = prng.NextDouble() * 0.4000000059604645 + 0.33000001311302185;
                    z[i] = 0.26f + (float)prng.Next(0, 3) * 0.2f + (float)prng.NextDouble() * 0.08f;
                }

                manager.Spawn(bps);
            }
        }

        private bool ShouldSkipParticle(int index, float fuelWindow)
        {
            if (index >= 12 && prng.Next(0, 90) > fuelWindow)
            {
                return true;
            }
            if (index >= 8 && index < 12 && prng.Next(0, 12) > fuelWindow)
            {
                return true;
            }
            if (index >= 4 && prng.Next(0, 6) == 0)
            {
                return true;
            }
            return false;
        }


        public override void OnBlockUnloaded()
        {
            LogRetention("unloaded", true);
            base.OnBlockUnloaded();
            DisposeAmbientSound();
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            DisposeAmbientSound();
        }

        public float GetHeatStrength(IWorldAccessor world, BlockPos heatSourcePos, BlockPos heatReceiverPos)
        {
            float maxTemp = Math.Max(targetTemperature, 21f);
            return Math.Max((furnaceTemperature - 20f) / (maxTemp - 20f) * 8f, 0f);
        }

        private void LogRetention(string reason, bool force = false)
        {
            if (!EsDebugFlags.LogChunkRetention) return;
            if (Api?.Side != EnumAppSide.Server || Api?.World == null || Pos == null) return;

            long nowMs = Api.World.ElapsedMilliseconds;
            if (!force && lastRetentionLogMs > 0 && nowMs - lastRetentionLogMs < RetentionLogIntervalMs) return;
            lastRetentionLogMs = nowMs;

            Vec3i chunkCoord = GetChunkCoord(Pos);
            Api.Logger.Notification(
                "[EternalStew] Stove {0} pos={1},{2},{3} chunk={4},{5},{6} lit={7} fuel={8:0.#} temp={9:0.#}C",
                reason,
                Pos.X,
                Pos.Y,
                Pos.Z,
                chunkCoord.X,
                chunkCoord.Y,
                chunkCoord.Z,
                isLit,
                storedFuelSeconds,
                furnaceTemperature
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

        private float ResolveBurnRateMultiplier()
        {
            if (Api?.World == null) return 1f;
            BlockEntity entityAbove = Api.World.BlockAccessor.GetBlockEntity(Pos.UpCopy());
            if (entityAbove is BlockEntityEternalStewPot pot)
            {
                return pot.GetBurnRateMultiplier();
            }

            // Default burn rate reduced to half of vanilla when no pot is present
            return 0.5f;
        }
    }
}
