using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EternalStew
{
    /// <summary>
    /// Dedicated filled-bowl collectible for Eternal Stew.
    /// We keep vanilla bowl input/output, but own the filled state so we don't patch game:bowl-meal.
    /// </summary>
    public class BlockMealEternalStewBowl : BlockMealStewBonus, IContainedCustomName
    {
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
    }
}
