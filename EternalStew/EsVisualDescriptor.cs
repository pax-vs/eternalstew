using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    public enum EsMealVisualLayout
    {
        None,
        VegetableStew,
        MeatyStew,
        Soup,
        Porridge,
        ScrambledEggs,
        Rot
    }

    public sealed class EsVisualIngredient
    {
        public string BroadCategory { get; }

        public string VisualToken { get; }

        public AssetLocation SourceCode { get; }

        public float Weight { get; }

        public EsVisualIngredient(string broadCategory, string visualToken, AssetLocation sourceCode, float weight)
        {
            BroadCategory = broadCategory ?? string.Empty;
            VisualToken = visualToken ?? string.Empty;
            SourceCode = sourceCode?.Clone();
            Weight = weight;
        }
    }

    public sealed class EsVisualDescriptor
    {
        public const string AttributeKey = "esVisualDescriptor";
        public static readonly EsVisualDescriptor Empty = new EsVisualDescriptor(EsMealVisualLayout.None, false, false, Array.Empty<EsVisualIngredient>());

        public EsMealVisualLayout Layout { get; }

        public bool HasBroth { get; }

        public bool Rotten { get; }

        public EsVisualIngredient[] Ingredients { get; }

        public AssetLocation BrothTexture { get; }

        public bool HasRenderableContents => Rotten || HasBroth || (Ingredients?.Length ?? 0) > 0;

        public EsVisualDescriptor(
            EsMealVisualLayout layout,
            bool hasBroth,
            bool rotten,
            EsVisualIngredient[] ingredients,
            AssetLocation brothTexture = null)
        {
            Layout = layout;
            HasBroth = hasBroth;
            Rotten = rotten;
            Ingredients = ingredients ?? Array.Empty<EsVisualIngredient>();
            BrothTexture = brothTexture?.Clone();
        }

        public string GetCacheKey()
        {
            string[] parts = new string[Ingredients.Length + 4];
            parts[0] = Layout.ToString();
            parts[1] = HasBroth ? "1" : "0";
            parts[2] = Rotten ? "1" : "0";
            parts[3] = BrothTexture?.ToShortString() ?? string.Empty;

            for (int i = 0; i < Ingredients.Length; i++)
            {
                EsVisualIngredient ingredient = Ingredients[i];
                parts[i + 4] = string.Concat(
                    ingredient?.BroadCategory ?? string.Empty,
                    ":",
                    ingredient?.VisualToken ?? string.Empty,
                    ":",
                    ingredient?.SourceCode?.ToShortString() ?? string.Empty
                );
            }

            return string.Join("|", parts);
        }

        public static EsVisualDescriptor FromAttributes(ITreeAttribute attrs)
        {
            ITreeAttribute tree = attrs?.GetTreeAttribute(AttributeKey);
            if (tree == null)
            {
                return null;
            }

            int rawLayout = tree.GetInt("layout", -1);
            if (rawLayout < 0 || rawLayout > (int)EsMealVisualLayout.Rot)
            {
                return null;
            }

            int len = tree.GetInt("len", 0);
            EsVisualIngredient[] ingredients = new EsVisualIngredient[len];
            for (int i = 0; i < len; i++)
            {
                ITreeAttribute entry = tree[$"ingredient{i}"] as ITreeAttribute;
                if (entry == null)
                {
                    continue;
                }

                string sourceCodeRaw = entry.GetString("sourceCode", null);
                AssetLocation sourceCode = string.IsNullOrWhiteSpace(sourceCodeRaw) ? null : new AssetLocation(sourceCodeRaw);
                ingredients[i] = new EsVisualIngredient(
                    entry.GetString("broadCategory", null),
                    entry.GetString("visualToken", null),
                    sourceCode,
                    entry.GetFloat("weight", 0f)
                );
            }

            string brothTextureRaw = tree.GetString("brothTexture", null);
            AssetLocation brothTexture = string.IsNullOrWhiteSpace(brothTextureRaw)
                ? null
                : new AssetLocation(brothTextureRaw);

            return new EsVisualDescriptor(
                (EsMealVisualLayout)rawLayout,
                tree.GetBool("hasBroth", false),
                tree.GetBool("rotten", false),
                ingredients,
                brothTexture
            );
        }

        public static void SaveToAttributes(ItemStack stack, EsVisualDescriptor descriptor)
        {
            if (stack == null)
            {
                return;
            }

            TreeAttribute attrs = stack.Attributes as TreeAttribute;
            if (attrs == null)
            {
                attrs = new TreeAttribute();
                stack.Attributes = attrs;
            }

            if (descriptor == null || !descriptor.HasRenderableContents)
            {
                attrs.RemoveAttribute(AttributeKey);
                return;
            }

            TreeAttribute tree = new TreeAttribute();
            tree.SetInt("layout", (int)descriptor.Layout);
            tree.SetBool("hasBroth", descriptor.HasBroth);
            tree.SetBool("rotten", descriptor.Rotten);
            tree.SetInt("len", descriptor.Ingredients?.Length ?? 0);
            if (descriptor.BrothTexture != null)
            {
                tree.SetString("brothTexture", descriptor.BrothTexture.ToShortString());
            }

            for (int i = 0; i < descriptor.Ingredients.Length; i++)
            {
                EsVisualIngredient ingredient = descriptor.Ingredients[i];
                TreeAttribute entry = new TreeAttribute();
                if (!string.IsNullOrWhiteSpace(ingredient?.BroadCategory))
                {
                    entry.SetString("broadCategory", ingredient.BroadCategory);
                }

                if (!string.IsNullOrWhiteSpace(ingredient?.VisualToken))
                {
                    entry.SetString("visualToken", ingredient.VisualToken);
                }

                if (ingredient?.SourceCode != null)
                {
                    entry.SetString("sourceCode", ingredient.SourceCode.ToShortString());
                }

                entry.SetFloat("weight", ingredient?.Weight ?? 0f);
                tree[$"ingredient{i}"] = entry;
            }

            attrs[AttributeKey] = tree;
        }
    }
}
