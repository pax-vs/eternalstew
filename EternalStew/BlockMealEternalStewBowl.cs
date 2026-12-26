using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EternalStew
{
    /// <summary>
    /// Dedicated filled-bowl collectible for Eternal Stew.
    /// The filled state remains ours while per-stack metadata preserves the source bowl.
    /// </summary>
    public class BlockMealEternalStewBowl : BlockMealStewBonus, IContainedCustomName
    {
        public override List<ItemStack> GetHandBookStacks(ICoreClientAPI capi)
        {
            return Code?.Path == "bowl-earthyorange-meal"
                ? new List<ItemStack> { new ItemStack(this) }
                : null;
        }

        protected override bool tryFinishEatMeal(
            float secondsUsed,
            ItemSlot slot,
            EntityAgent byEntity,
            bool handleAllServingsConsumed)
        {
            ItemStack emptyBowl = ResolveSavedEmptyBowl(slot?.Itemstack, byEntity?.World);
            bool handled = base.tryFinishEatMeal(secondsUsed, slot, byEntity, handleAllServingsConsumed);
            if (handled && handleAllServingsConsumed && emptyBowl != null && WasConvertedToFallback(slot?.Itemstack))
            {
                slot.Itemstack = emptyBowl;
                slot.MarkDirty();
            }

            return handled;
        }

        public override TransitionState[] UpdateAndGetTransitionStates(IWorldAccessor world, ItemSlot inslot)
        {
            if (inslot?.Itemstack != null
                && inslot.Inventory != null
                && inslot.Inventory.GetSlotId(inslot) < 0)
            {
                return base.UpdateAndGetTransitionStates(
                    world,
                    new DummySlot(inslot.Itemstack.Clone()));
            }

            ItemStack emptyBowl = ResolveSavedEmptyBowl(inslot?.Itemstack, world);
            TransitionState[] states = base.UpdateAndGetTransitionStates(world, inslot);
            if (emptyBowl != null && WasConvertedToFallback(inslot?.Itemstack))
            {
                inslot.Itemstack = emptyBowl;
                inslot.MarkDirty();
            }

            return states;
        }

        public override void OnGroundIdle(EntityItem entityItem)
        {
            ItemStack emptyBowl = ResolveSavedEmptyBowl(entityItem?.Itemstack, entityItem?.World);
            base.OnGroundIdle(entityItem);
            if (emptyBowl != null && WasConvertedToFallback(entityItem?.Itemstack))
            {
                entityItem.Itemstack = emptyBowl;
                entityItem.WatchedAttributes.MarkPathDirty("itemstack");
            }
        }

        public override string GetHeldItemName(ItemStack itemStack)
        {
            ItemStack[] stacks = api?.World == null ? System.Array.Empty<ItemStack>() : GetNonEmptyContents(api.World, itemStack);
            if (MealMeshCache.ContentsRotten(stacks))
            {
                return Lang.Get("Rotten Food");
            }

            string key = Attributes?["displayNameLangCode"]?.AsString(null);
            return !string.IsNullOrEmpty(key) ? Lang.Get(key) : base.GetHeldItemName(itemStack);
        }

        public override string GetPlacedBlockName(IWorldAccessor world, BlockPos pos)
        {
            string key = Attributes?["displayNameLangCode"]?.AsString(null);
            return !string.IsNullOrEmpty(key) ? Lang.Get(key) : base.GetPlacedBlockName(world, pos);
        }

        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
        {
            string info = base.GetPlacedBlockInfo(world, pos, forPlayer);
            if (string.IsNullOrWhiteSpace(info))
            {
                return info;
            }

            string key = Attributes?["displayNameLangCode"]?.AsString(null);
            string displayName = !string.IsNullOrEmpty(key) ? Lang.Get(key) : Lang.Get("eternalstew:bowl-name");
            return ReplacePlacedStackLine(info, LowercaseFirst(displayName));
        }

        public new string GetContainedName(ItemSlot inSlot, int quantity)
        {
            return GetHeldItemName(inSlot?.Itemstack);
        }

        public new string GetContainedInfo(ItemSlot inSlot)
        {
            string info = base.GetContainedInfo(inSlot);
            string key = Attributes?["displayNameLangCode"]?.AsString(null);
            string displayName = !string.IsNullOrEmpty(key) ? Lang.Get(key) : Lang.Get("eternalstew:bowl-name");
            return ReplaceContainedInfoName(info, LowercaseFirst(displayName));
        }

        private static string ReplacePlacedStackLine(string info, string displayName)
        {
            string newline = info.Contains("\r\n") ? "\r\n" : "\n";
            string[] lines = info.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                string trimmed = line.TrimStart();
                int leadingWhitespace = line.Length - trimmed.Length;
                int prefixEnd = GetQuantityPrefixEnd(trimmed);
                bool looksLikeMealBowl = trimmed.IndexOf("ceramic bowl", StringComparison.OrdinalIgnoreCase) >= 0;
                if (prefixEnd < 0 && !looksLikeMealBowl) continue;

                string prefix = prefixEnd >= 0 ? trimmed.Substring(0, prefixEnd) : "1x ";
                int suffixStart = trimmed.IndexOf(", ", StringComparison.Ordinal);
                string suffix = suffixStart >= 0 ? trimmed.Substring(suffixStart) : string.Empty;
                lines[i] = line.Substring(0, leadingWhitespace) + prefix + displayName + suffix;
                break;
            }

            return string.Join(newline, lines);
        }

        private static string ReplaceContainedInfoName(string info, string displayName)
        {
            if (string.IsNullOrWhiteSpace(info))
            {
                return displayName;
            }

            int suffixStart = info.IndexOf(", ", StringComparison.Ordinal);
            return suffixStart >= 0 ? displayName + info.Substring(suffixStart) : displayName;
        }

        private static int GetQuantityPrefixEnd(string line)
        {
            int index = line.IndexOf("x ", StringComparison.Ordinal);
            if (index <= 0) return -1;

            for (int i = 0; i < index; i++)
            {
                if (!char.IsDigit(line[i])) return -1;
            }

            return index + 2;
        }

        private static string LowercaseFirst(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            return char.ToLowerInvariant(value[0]) + value.Substring(1);
        }

        private static ItemStack ResolveSavedEmptyBowl(ItemStack bowl, IWorldAccessor world)
        {
            return EsBowlContainerData.FromAttributes(bowl, world, true)?.ResolveEmptyBowl(world);
        }

        private static bool WasConvertedToFallback(ItemStack stack)
        {
            return stack == null || !EsPreparedMealResolver.IsEternalStewBowl(stack);
        }
    }
}
