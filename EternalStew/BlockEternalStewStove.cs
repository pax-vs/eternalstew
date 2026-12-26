using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EternalStew
{
    public class BlockEternalStewStove : Block, IIgnitable
    {
        private static readonly AssetLocation FuelAddSound = new AssetLocation("sounds/block/fire-add");
        private static readonly AssetLocation IgniteSound = new AssetLocation("sounds/block/fireignite");
        private AdvancedParticleProperties[] bakedParticles;
        private static readonly SimpleParticleProperties PotSteamTemplate = new SimpleParticleProperties(
            0.8f, 1f,
            ColorUtil.ToRgba(235, 235, 235, 170),
            new Vec3d(), new Vec3d(),
            new Vec3f(-0.01f, 0.12f, -0.01f),
            new Vec3f(0.03f, 0.2f, 0.03f),
            2.6f,
            0f,
            0.32f, 0.58f,
            0
        )
        {
            WithTerrainCollision = false,
            WindAffected = true,
            VertexFlags = 128,
            ParticleModel = EnumParticleModel.Quad,
            SelfPropelled = true,
            Async = true,
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -220f)
        };

        public override string GetHeldItemName(ItemStack itemStack)
        {
            return Lang.Get("eternalstew:stove-name");
        }

        public override string GetPlacedBlockName(IWorldAccessor world, BlockPos pos)
        {
            return Lang.Get("eternalstew:stove-name");
        }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            if (api.Side == EnumAppSide.Client)
            {
                InitializeParticles();
            }
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            var be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityEternalStewStove;
            if (be == null) return false;

            ItemSlot handSlot = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            ItemStack held = handSlot?.Itemstack;
            if (handSlot == null || handSlot.Empty)
            {
                return TryOpenInfoDialog(world, byPlayer, blockSel.Position);
            }
            if (held != null && IsAllowedFuel(held))
            {
                if (world.Side == EnumAppSide.Client)
                {
                    return true;
                }

                if (be.TryAddFuel(handSlot))
                {
                    world.PlaySoundAt(FuelAddSound, blockSel.Position.X, blockSel.Position.Y, blockSel.Position.Z, byPlayer);
                    return true;
                }
            }

            return false;
        }

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            // If a pot sits on top, break it first so it drops and clears cleanly
            if (world.Side == EnumAppSide.Server)
            {
                BlockPos abovePos = pos.UpCopy();
                Block above = world.BlockAccessor.GetBlock(abovePos);
                if (above is BlockEternalStewPot)
                {
                    world.BlockAccessor.BreakBlock(abovePos, byPlayer, dropQuantityMultiplier);
                }
            }

            base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }

        internal static bool IsAllowedFuel(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            string path = code?.Path ?? string.Empty;
            if (string.IsNullOrEmpty(path)) return false;

            if (code.Domain.Equals("game", System.StringComparison.OrdinalIgnoreCase)
                && (path.Equals("fat", System.StringComparison.OrdinalIgnoreCase)
                    || path.Equals("fat-rendered", System.StringComparison.OrdinalIgnoreCase)
                    || path.Equals("resin", System.StringComparison.OrdinalIgnoreCase)))
            {
                return GetFuelBurnDuration(stack) > 0f;
            }

            var attrs = stack.ItemAttributes;
            if (attrs != null && attrs["eternalstewStoveFuel"].AsBool(false))
            {
                var comb = stack.Collectible?.CombustibleProps;
                return comb != null && comb.BurnDuration > 0f;
            }

            if (path.IndexOf("firewood", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (path.IndexOf("peat", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (path.IndexOf("coal", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;      // bituminous
            if (path.IndexOf("charcoal", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (path.IndexOf("lignite", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;    // brown coal
            if (path.IndexOf("anthracite", System.StringComparison.OrdinalIgnoreCase) >= 0) return true; // high-grade coal

            return false;
        }

        internal static float GetFuelBurnDuration(ItemStack stack)
        {
            var combustible = stack?.Collectible?.CombustibleProps;
            if (combustible != null && combustible.BurnDuration > 0f)
            {
                return combustible.BurnDuration;
            }

            AssetLocation code = stack?.Collectible?.Code;
            if (code != null
                && code.Domain.Equals("game", System.StringComparison.OrdinalIgnoreCase)
                && code.Path.Equals("fat", System.StringComparison.OrdinalIgnoreCase))
            {
                return 96f;
            }

            return 0f;
        }

        internal static float GetFuelMaxTemperature(ItemStack stack)
        {
            var combustible = stack?.Collectible?.CombustibleProps;
            if (combustible?.MaxTemperature > 0f)
            {
                return combustible.MaxTemperature;
            }

            AssetLocation code = stack?.Collectible?.Code;
            return code != null
                && code.Domain.Equals("game", System.StringComparison.OrdinalIgnoreCase)
                && code.Path.Equals("fat", System.StringComparison.OrdinalIgnoreCase)
                    ? 400f
                    : 700f;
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

        public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref string failureCode)
        {
            if (!base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            Block blockBelow = world.BlockAccessor.GetBlock(blockSel.Position.DownCopy());
            if (!blockBelow.SideSolid[BlockFacing.UP.Index])
            {
                failureCode = "require-solid-ground";
                return false;
            }

            return true;
        }

        public override bool CanAttachBlockAt(IBlockAccessor blockAccessor, Block block, BlockPos pos, BlockFacing onBlockFace, Cuboidi attachmentArea = null)
        {
            if (onBlockFace == BlockFacing.UP && block is BlockCookingContainer)
            {
                return true;
            }
            return base.CanAttachBlockAt(blockAccessor, block, pos, onBlockFace, attachmentArea);
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (manager.BlockAccess.GetBlockEntity(pos) is BlockEntityEternalStewStove stove && stove.IsBurning)
            {
                stove.RenderParticleTick(manager, pos, windAffectednessAtPos, secondsTicking, bakedParticles ?? ParticleProperties);
                TrySpawnPotSteam(manager, pos);
            }

            base.OnAsyncClientParticleTick(manager, pos, windAffectednessAtPos, secondsTicking);
        }

        EnumIgniteState IIgnitable.OnTryIgniteBlock(EntityAgent byEntity, BlockPos pos, float secondsIgniting)
        {
            BlockEntityEternalStewStove be = byEntity?.World?.BlockAccessor?.GetBlockEntity(pos) as BlockEntityEternalStewStove;
            if (be == null || be.IsBurning || !be.HasFuel)
            {
                return EnumIgniteState.NotIgnitable;
            }

            // Match vanilla torch expectations (~3s hold to ignite).
            return secondsIgniting >= 3f ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;
        }

        void IIgnitable.OnTryIgniteBlockOver(EntityAgent byEntity, BlockPos pos, float secondsIgniting, ref EnumHandling handling)
        {
            if (secondsIgniting < 3f) return;

            BlockEntityEternalStewStove be = byEntity?.World?.BlockAccessor?.GetBlockEntity(pos) as BlockEntityEternalStewStove;
            if (be == null) return;

            handling = EnumHandling.PreventDefault;
            IPlayer player = (byEntity as EntityPlayer)?.Player;
            if (be.TryIgnite(player))
            {
                byEntity?.World?.PlaySoundAt(IgniteSound, pos.X, pos.Y, pos.Z, player);
            }
        }

        EnumIgniteState IIgnitable.OnTryIgniteStack(EntityAgent byEntity, BlockPos pos, ItemSlot slot, float secondsIgniting)
        {
            return EnumIgniteState.NotIgnitable;
        }

        private void InitializeParticles()
        {
            if (ParticleProperties == null || ParticleProperties.Length < 4)
            {
                bakedParticles = ParticleProperties;
                return;
            }

            bakedParticles = new AdvancedParticleProperties[16];
            Cuboidf[] spawnBoxes = new Cuboidf[]
            {
                new Cuboidf(0.125f, 0f, 0.125f, 0.3125f, 0.5f, 0.875f),
                new Cuboidf(0.7125f, 0f, 0.125f, 0.875f, 0.5f, 0.875f),
                new Cuboidf(0.125f, 0f, 0.125f, 0.875f, 0.5f, 0.3125f),
                new Cuboidf(0.125f, 0f, 0.7125f, 0.875f, 0.5f, 0.875f)
            };

            for (int i = 0; i < 4; i++)
            {
                AdvancedParticleProperties clone = ParticleProperties[0].Clone();
                Cuboidf box = spawnBoxes[i];
                clone.PosOffset[0].avg = box.MidX;
                clone.PosOffset[0].var = box.Width / 2f;
                clone.PosOffset[1].avg = 0.3f;
                clone.PosOffset[1].var = 0.05f;
                clone.PosOffset[2].avg = box.MidZ;
                clone.PosOffset[2].var = box.Length / 2f;
                clone.Quantity.avg = 0.5f;
                clone.Quantity.var = 0.2f;
                clone.LifeLength.avg = 0.8f;
                bakedParticles[i] = clone;
            }

            for (int i = 4; i < 8; i++)
            {
                AdvancedParticleProperties clone = ParticleProperties[1].Clone();
                clone.PosOffset[1].avg = 0.06f;
                clone.PosOffset[1].var = 0.02f;
                clone.Quantity.avg = 0.5f;
                clone.Quantity.var = 0.2f;
                clone.LifeLength.avg = 0.3f;
                clone.VertexFlags = 128;
                bakedParticles[i] = clone;
            }

            for (int i = 8; i < 12; i++)
            {
                AdvancedParticleProperties clone = ParticleProperties[2].Clone();
                clone.PosOffset[1].avg = 0.09f;
                clone.PosOffset[1].var = 0.02f;
                clone.Quantity.avg = 0.5f;
                clone.Quantity.var = 0.2f;
                clone.LifeLength.avg = 0.18f;
                clone.VertexFlags = 192;
                bakedParticles[i] = clone;
            }

            for (int i = 12; i < 16; i++)
            {
                AdvancedParticleProperties clone = ParticleProperties[3].Clone();
                clone.PosOffset[1].avg = 0.12f;
                clone.PosOffset[1].var = 0.03f;
                clone.Quantity.avg = 0.2f;
                clone.Quantity.var = 0.1f;
                clone.LifeLength.avg = 0.12f;
                clone.VertexFlags = 255;
                bakedParticles[i] = clone;
            }
        }

        private void TrySpawnPotSteam(IAsyncParticleManager manager, BlockPos pos)
        {
            BlockPos abovePos = pos.UpCopy();
            var potBe = manager.BlockAccess.GetBlockEntity(abovePos) as BlockEntityEternalStewPot;
            EsStewData stew = potBe?.Stew;
            if (stew == null) return;

            bool hasContent = potBe.HasPendingIngredients
                || (stew.BaseLiquidLitres > EsStewData.LiquidEpsilon)
                || stew.HasServings;
            bool warmEnough = stew.CurrentTempF >= BlockEternalStewPot.KeptWarmTempC;
            if (!hasContent || !warmEnough) return;

            float heatT = GameMath.Clamp((stew.CurrentTempF - BlockEternalStewPot.KeptWarmTempC + 5f) / 45f, 0f, 1f);
            double chance = 0.06 + heatT * 0.36; // ~20% fewer spawns overall
            if (api.World.Rand.NextDouble() > chance) return;

            var parts = PotSteamTemplate.Clone(api.World);
            // Nudge toward center/left and lower height a bit
            parts.MinPos = abovePos.ToVec3d().Add(0.46, 0.54, 0.48);
            parts.AddPos.Set(0.15, 0.17, 0.15);
            var rand = api.World.Rand;
            parts.Color = ColorUtil.HsvToRgba(115, 20 + rand.Next(40), 200 + rand.Next(40), 110 + rand.Next(90));
            manager.Spawn(parts);
        }
    }
}
