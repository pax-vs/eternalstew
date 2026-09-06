using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace EternalStew
{
    internal sealed class EsBowlContainerData
    {
        public const string AttributeKey = "esBowlContainer";
        public const float MaximumServingCapacity = 64f;

        private const int CurrentVersion = 1;
        private const string CompatibilityAttribute = "eternalStewBowl";
        private const string EmptyBowlKey = "emptyBowl";
        private const string MealBlockCodeKey = "mealBlockCode";
        private const string ServingCapacityKey = "servingCapacity";
        private const string LiquidCapacityKey = "liquidCapacityLitres";

        public ItemStack EmptyBowl { get; private set; }
        public AssetLocation MealBlockCode { get; private set; }
        public float ServingCapacity { get; private set; }
        public float LiquidCapacityLitres { get; private set; }

        private EsBowlContainerData()
        {
        }

        public static bool TryCreate(
            IWorldAccessor world,
            ItemStack emptyBowl,
            out EsBowlContainerData data)
        {
            data = null;
            if (world == null || emptyBowl?.Block == null || emptyBowl.Collectible is IBlockMealContainer)
            {
                return false;
            }

            JsonObject attributes = emptyBowl.Collectible.Attributes;
            if (attributes == null || !attributes["mealContainer"].AsBool(false) || !IsBowlClassified(emptyBowl))
            {
                return false;
            }

            float servingCapacity = attributes[ServingCapacityKey].AsFloat(1f);
            if (!IsValidCapacity(servingCapacity))
            {
                return false;
            }

            string mealCodeText = attributes[MealBlockCodeKey].AsString(null);
            AssetLocation mealCode = CreateLocation(mealCodeText, emptyBowl.Collectible.Code?.Domain);
            Block mealBlock = mealCode == null ? null : world.GetBlock(mealCode);
            if (mealBlock is not BlockMeal)
            {
                return false;
            }

            string eatenCodeText = mealBlock.Attributes?["eatenBlock"].AsString(null);
            AssetLocation eatenCode = CreateLocation(eatenCodeText, mealBlock.Code?.Domain);
            Block returnedBlock = eatenCode == null ? null : world.GetBlock(eatenCode);
            if (returnedBlock?.Code == null || !returnedBlock.Code.Equals(emptyBowl.Block.Code))
            {
                return false;
            }

            float liquidCapacity = attributes["liquidContainerProps"]["capacityLitres"].AsFloat(servingCapacity);
            if (!float.IsFinite(liquidCapacity) || liquidCapacity <= 0f)
            {
                liquidCapacity = servingCapacity;
            }

            ItemStack emptyClone = emptyBowl.Clone();
            emptyClone.StackSize = 1;
            data = new EsBowlContainerData
            {
                EmptyBowl = emptyClone,
                MealBlockCode = mealBlock.Code.Clone(),
                ServingCapacity = servingCapacity,
                LiquidCapacityLitres = Math.Min(MaximumServingCapacity, liquidCapacity)
            };
            return true;
        }

        public static EsBowlContainerData FromAttributes(
            ItemStack bowl,
            IWorldAccessor world,
            bool validateAgainstWorld = false)
        {
            ITreeAttribute tree = bowl?.Attributes?.GetTreeAttribute(AttributeKey);
            if (tree == null || tree.GetInt("version", 0) != CurrentVersion)
            {
                return null;
            }

            float servingCapacity = tree.GetFloat(ServingCapacityKey, 0f);
            float liquidCapacity = tree.GetFloat(LiquidCapacityKey, servingCapacity);
            if (!IsValidCapacity(servingCapacity)
                || !float.IsFinite(liquidCapacity)
                || liquidCapacity <= 0f
                || liquidCapacity > MaximumServingCapacity)
            {
                return null;
            }

            AssetLocation mealCode = CreateLocation(tree.GetString(MealBlockCodeKey, null), null);
            if (mealCode == null)
            {
                return null;
            }

            ItemStack emptyBowl = tree.GetItemstack(EmptyBowlKey);
            if (emptyBowl?.Collectible == null && world != null)
            {
                try
                {
                    if (!emptyBowl.ResolveBlockOrItem(world))
                    {
                        emptyBowl = null;
                    }
                }
                catch
                {
                    emptyBowl = null;
                }
            }

            if (emptyBowl != null)
            {
                emptyBowl.StackSize = 1;
                if (validateAgainstWorld && world != null)
                {
                    if (!TryCreate(world, emptyBowl, out EsBowlContainerData validated)
                        || !validated.MealBlockCode.Equals(mealCode))
                    {
                        return null;
                    }

                    return validated;
                }
            }
            else if (validateAgainstWorld && world != null)
            {
                return null;
            }

            return new EsBowlContainerData
            {
                EmptyBowl = emptyBowl,
                MealBlockCode = mealCode,
                ServingCapacity = servingCapacity,
                LiquidCapacityLitres = liquidCapacity
            };
        }

        public static void SaveToAttributes(ItemStack bowl, EsBowlContainerData data)
        {
            if (bowl == null) return;
            bowl.Attributes ??= new TreeAttribute();
            if (data?.EmptyBowl == null || data.MealBlockCode == null)
            {
                bowl.Attributes.RemoveAttribute(AttributeKey);
                return;
            }

            TreeAttribute tree = new TreeAttribute();
            tree.SetInt("version", CurrentVersion);
            tree.SetItemstack(EmptyBowlKey, data.EmptyBowl.Clone());
            tree.SetString(MealBlockCodeKey, data.MealBlockCode.ToShortString());
            tree.SetFloat(ServingCapacityKey, data.ServingCapacity);
            tree.SetFloat(LiquidCapacityKey, data.LiquidCapacityLitres);
            bowl.Attributes[AttributeKey] = tree;
        }

        public Block ResolveMealBlock(IWorldAccessor world)
        {
            if (world == null || MealBlockCode == null) return null;
            Block block = world.GetBlock(MealBlockCode);
            return block is BlockMeal ? block : null;
        }

        public ItemStack ResolveEmptyBowl(IWorldAccessor world)
        {
            if (EmptyBowl == null) return null;
            ItemStack result = EmptyBowl.Clone();
            result.StackSize = 1;
            if (result.Collectible != null || world == null) return result;

            try
            {
                return result.ResolveBlockOrItem(world) ? result : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsBowlClassified(ItemStack stack)
        {
            JsonObject explicitSetting = stack?.Collectible?.Attributes?[CompatibilityAttribute];
            if (explicitSetting?.Exists == true)
            {
                return explicitSetting.AsBool(false);
            }

            string path = stack?.Collectible?.Code?.Path ?? string.Empty;
            return path.IndexOf("bowl", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsValidCapacity(float capacity)
        {
            return float.IsFinite(capacity)
                && capacity > 0f
                && capacity <= MaximumServingCapacity;
        }

        private static AssetLocation CreateLocation(string code, string defaultDomain)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            try
            {
                return string.IsNullOrWhiteSpace(defaultDomain)
                    ? new AssetLocation(code)
                    : AssetLocation.Create(code, defaultDomain);
            }
            catch
            {
                return null;
            }
        }
    }
}
