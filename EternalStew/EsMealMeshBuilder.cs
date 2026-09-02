using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace EternalStew
{
    public class EsMealMeshBuilder : ModSystem
    {
        private const string MeshCacheKey = "eternalstewMealMeshRefs";
        private static readonly Dictionary<string, (string textureCode, string textureName)> BroadCategoryFallbacks =
            new Dictionary<string, (string textureCode, string textureName)>(StringComparer.OrdinalIgnoreCase)
            {
                ["meat"] = ("meat", "group6"),
                ["grain"] = ("grain", "group6"),
                ["vegetable"] = ("vegetable", "group10"),
                ["fruit"] = ("fruit", "group5"),
                ["egg"] = ("egg", "group6"),
                ["topping"] = ("topping", "honey"),
                ["liquid"] = ("water", "group2"),
                ["cheese"] = ("cheese", "group5")
            };

        private static readonly LayoutDefinition VegetableStewLayout = new LayoutDefinition(
            new AssetLocation("block/food/meal/vegetable-stew"),
            new[]
            {
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 1/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 2/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 3/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 4/*", MatchCategory("vegetable"))
            }
        );

        private static readonly LayoutDefinition MeatyStewLayout = new LayoutDefinition(
            new AssetLocation("block/food/meal/meaty-stew"),
            new[]
            {
                SlotDefinition.Fixed("meat", "bowl/meat stew/*", MatchCategory("meat")),
                SlotDefinition.Fixed("egg", "bowl/egg/*", MatchCategory("egg")),
                SlotDefinition.Fixed("egg", "bowl/egg2/*", MatchCategory("egg")),
                SlotDefinition.Dynamic("meat", ingredient => GetMeatyExtraElement(ingredient, false), MatchCategory("meat")),
                SlotDefinition.Dynamic("meat", ingredient => GetMeatyExtraElement(ingredient, true), MatchCategory("meat")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 1/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 2/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("fruit", "bowl/fruit 1/*", MatchCategory("fruit")),
                SlotDefinition.Fixed("topping", "bowl/topping/*", MatchCategory("topping"))
            }
        );

        private static readonly LayoutDefinition SoupLayout = new LayoutDefinition(
            new AssetLocation("block/food/meal/soup"),
            new[]
            {
                SlotDefinition.Water("water", "bowl/water", "group2"),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable base 1/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable base 2/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable base 3/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("meat", "bowl/meat/*", MatchCategory("meat")),
                SlotDefinition.Fixed("egg", "bowl/egg/*", MatchCategory("egg"))
            }
        );

        private static readonly LayoutDefinition PorridgeLayout = new LayoutDefinition(
            new AssetLocation("block/food/meal/porridge"),
            new[]
            {
                SlotDefinition.Fixed("grain", "bowl/grain/*", MatchCategory("grain")),
                SlotDefinition.Fixed("fruit", "bowl/fruit 1/*", MatchCategory("fruit")),
                SlotDefinition.Fixed("fruit", "bowl/fruit 2/*", MatchCategory("fruit")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 1/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable 2/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("topping", "bowl/topping/*", MatchCategory("topping"))
            }
        );

        private static readonly LayoutDefinition ScrambledEggsLayout = new LayoutDefinition(
            new AssetLocation("block/food/meal/scrambledeggs"),
            new[]
            {
                SlotDefinition.Fixed("scrambledegg", "bowl/egg1/*", MatchCategory("egg"), defaultTextureName: "group7"),
                SlotDefinition.Fixed("scrambledegg", "bowl/egg2/*", MatchCategory("egg"), defaultTextureName: "group7"),
                SlotDefinition.Fixed("scrambledegg", "bowl/egg3/*", MatchCategory("egg"), defaultTextureName: "group7"),
                SlotDefinition.Fixed("cheese", "bowl/cheese2/*", MatchCategory("cheese"), defaultTextureName: "group5"),
                SlotDefinition.Fixed("cheese", "bowl/cheese3/*", MatchCategory("cheese"), defaultTextureName: "group5"),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable2/*", MatchCategory("vegetable")),
                SlotDefinition.Fixed("vegetable", "bowl/vegetable3/*", MatchCategory("vegetable"))
            }
        );

        private ICoreClientAPI capi;
        private Block textureSourceBlock;
        private readonly Dictionary<string, string[]> exactTextureMappings = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        public override bool ShouldLoad(EnumAppSide forSide)
        {
            return forSide == EnumAppSide.Client;
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            base.StartClientSide(api);
            capi = api;
            api.Event.LeaveWorld += OnLeaveWorld;
            api.Event.BlockTexturesLoaded += OnBlockTexturesLoaded;
        }

        public override void Dispose()
        {
            DisposeMeshCache();
            base.Dispose();
        }

        public MultiTextureMeshRef GetOrCreateMealInContainerMeshRef(Block containerBlock, EsVisualDescriptor descriptor, Vec3f foodTranslate = null)
        {
            if (capi == null || containerBlock == null || descriptor == null || !descriptor.HasRenderableContents)
            {
                return null;
            }

            if (Environment.CurrentManagedThreadId == capi.TesselationThreadId)
            {
                capi.Event.EnqueueMainThreadTask(
                    () => GetOrCreateMealInContainerMeshRef(containerBlock, descriptor, foodTranslate),
                    "eternalstew-createmealmesh"
                );
                return null;
            }

            Dictionary<int, MultiTextureMeshRef> meshrefs = GetMeshRefs();
            int hash = GetMeshHash(containerBlock, descriptor, foodTranslate);
            if (!meshrefs.TryGetValue(hash, out MultiTextureMeshRef meshref))
            {
                MeshData mesh = GenMealInContainerMesh(containerBlock, descriptor, foodTranslate);
                if (mesh == null)
                {
                    return null;
                }

                meshrefs[hash] = meshref = capi.Render.UploadMultiTextureMesh(mesh);
            }

            return meshref;
        }

        public MeshData GenMealInContainerMesh(Block containerBlock, EsVisualDescriptor descriptor, Vec3f foodTranslate = null)
        {
            if (capi == null || containerBlock?.Shape == null)
            {
                return null;
            }

            CompositeShape cShape = containerBlock.Shape;
            AssetLocation loc = cShape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            Shape shape = Shape.TryGet(capi, loc);
            if (shape == null)
            {
                return null;
            }

            capi.Tesselator.TesselateShape(
                "eternalstewmeal",
                shape,
                out MeshData wholeMesh,
                capi.Tesselator.GetTextureSource(containerBlock),
                new Vec3f(cShape.rotateX, cShape.rotateY, cShape.rotateZ)
            );

            MeshData mealMesh = GenFoodMixMesh(descriptor, foodTranslate);
            if (mealMesh != null)
            {
                wholeMesh.AddMeshData(mealMesh);
            }

            return wholeMesh;
        }

        public MeshData GenFoodMixMesh(EsVisualDescriptor descriptor, Vec3f foodTranslate = null)
        {
            if (capi == null || descriptor == null || !descriptor.HasRenderableContents)
            {
                return null;
            }

            EnsureTextureSourceBlock();
            if (textureSourceBlock == null)
            {
                return null;
            }

            EsTextureSource textureSource = new EsTextureSource(capi, textureSourceBlock);

            if (descriptor.Rotten)
            {
                Shape rotShape = Shape.TryGet(capi, new AssetLocation("shapes/block/food/meal/rot.json"));
                if (rotShape == null)
                {
                    return null;
                }

                capi.Tesselator.TesselateShape("eternalstewrot", rotShape, out MeshData rotMesh, textureSource);
                if (foodTranslate != null)
                {
                    rotMesh.Translate(foodTranslate);
                }

                return rotMesh;
            }

            LayoutDefinition layout = ResolveLayout(descriptor.Layout);
            if (layout == null)
            {
                return null;
            }

            Shape shape = ResolveShape(layout.ShapeBase);
            if (shape == null)
            {
                return null;
            }

            MeshData merged = null;
            foreach (SlotAssignment assignment in BuildAssignments(layout, descriptor))
            {
                if (string.IsNullOrWhiteSpace(assignment.ShapeElement) || string.IsNullOrWhiteSpace(assignment.TextureCode) || string.IsNullOrWhiteSpace(assignment.TextureName))
                {
                    continue;
                }

                TextureAtlasPosition brothTexturePosition = assignment.IsBrothSurface
                    ? ResolveBrothTexturePosition(descriptor.BrothTexture)
                    : null;
                if (brothTexturePosition != null)
                {
                    textureSource.SetCurrentTexture(assignment.TextureCode, brothTexturePosition);
                }
                else
                {
                    textureSource.SetCurrentMapping(assignment.TextureCode, assignment.TextureName);
                }
                capi.Tesselator.TesselateShape(
                    "eternalstewmealpart",
                    shape,
                    out MeshData part,
                    textureSource,
                    null,
                    0,
                    0,
                    0,
                    null,
                    new[] { assignment.ShapeElement }
                );

                if (merged == null)
                {
                    merged = part;
                }
                else
                {
                    merged.AddMeshData(part);
                }
            }

            if (merged != null && foodTranslate != null)
            {
                merged.Translate(foodTranslate);
            }

            return merged;
        }

        private TextureAtlasPosition ResolveBrothTexturePosition(AssetLocation texture)
        {
            if (capi == null || texture == null) return null;

            try
            {
                if (capi.BlockTextureAtlas.GetOrInsertTexture(texture, out _, out TextureAtlasPosition position))
                {
                    return position;
                }
            }
            catch
            {
            }

            AssetLocation fallback = EsBrothVisuals.DefaultTexture;
            try
            {
                return capi.BlockTextureAtlas.GetOrInsertTexture(fallback, out _, out TextureAtlasPosition position)
                    ? position
                    : null;
            }
            catch
            {
                return null;
            }
        }

        private void EnsureTextureSourceBlock()
        {
            if (textureSourceBlock != null || capi?.World == null)
            {
                return;
            }

            textureSourceBlock = capi.World.GetBlock(new AssetLocation("game:claypot-blue-cooked"))
                ?? capi.World.GetBlock(new AssetLocation("claypot-blue-cooked"));

            RebuildExactTextureMappings();
        }

        private Shape ResolveShape(AssetLocation shapeBase)
        {
            if (capi == null || shapeBase == null)
            {
                return null;
            }

            AssetLocation shapePath = shapeBase.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            return Shape.TryGet(capi, shapePath);
        }

        private IEnumerable<SlotAssignment> BuildAssignments(LayoutDefinition layout, EsVisualDescriptor descriptor)
        {
            List<SlotAssignment> assignments = new List<SlotAssignment>();
            EsVisualIngredient[] ingredients = descriptor.Ingredients ?? Array.Empty<EsVisualIngredient>();
            bool[] used = new bool[ingredients.Length];

            foreach (SlotDefinition slot in layout.Slots)
            {
                if (slot.IsWaterSlot)
                {
                    if (descriptor.HasBroth)
                    {
                        assignments.Add(new SlotAssignment(
                            slot.ShapeElementFor(null),
                            slot.TextureCode,
                            slot.FixedTextureName ?? "group2",
                            descriptor.BrothTexture != null));
                    }
                    continue;
                }

                int ingredientIndex = FindMatchingIngredient(slot, ingredients, used);
                if (ingredientIndex < 0)
                {
                    continue;
                }

                EsVisualIngredient ingredient = ingredients[ingredientIndex];
                used[ingredientIndex] = true;

                string textureName = ResolveTextureName(slot, ingredient);
                if (string.IsNullOrWhiteSpace(textureName))
                {
                    continue;
                }

                assignments.Add(new SlotAssignment(slot.ShapeElementFor(ingredient), slot.TextureCode, textureName));
            }

            return assignments;
        }

        private int FindMatchingIngredient(SlotDefinition slot, EsVisualIngredient[] ingredients, bool[] used)
        {
            for (int i = 0; i < ingredients.Length; i++)
            {
                if (used[i])
                {
                    continue;
                }

                if (slot.Matches(ingredients[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private string ResolveTextureName(SlotDefinition slot, EsVisualIngredient ingredient)
        {
            if (!string.IsNullOrWhiteSpace(slot.FixedTextureName))
            {
                return slot.FixedTextureName;
            }

            if (ingredient?.SourceCode != null
                && exactTextureMappings.TryGetValue(ingredient.SourceCode.Path, out string[] exact)
                && exact?.Length >= 2
                && exact[0] == slot.TextureCode)
            {
                return exact[1];
            }

            if (!string.IsNullOrWhiteSpace(ingredient?.VisualToken)
                && EsVisualTokenRegistry.Current.TryGetMapping(ingredient.VisualToken, out string tokenTextureCode, out string tokenTextureName)
                && tokenTextureCode == slot.TextureCode)
            {
                return tokenTextureName;
            }

            if (!string.IsNullOrWhiteSpace(ingredient?.BroadCategory)
                && BroadCategoryFallbacks.TryGetValue(ingredient.BroadCategory, out (string textureCode, string textureName) fallback)
                && fallback.textureCode == slot.TextureCode)
            {
                return fallback.textureName;
            }

            return slot.DefaultTextureName;
        }

        private LayoutDefinition ResolveLayout(EsMealVisualLayout layout)
        {
            switch (layout)
            {
                case EsMealVisualLayout.MeatyStew:
                    return MeatyStewLayout;
                case EsMealVisualLayout.Soup:
                    return SoupLayout;
                case EsMealVisualLayout.Porridge:
                    return PorridgeLayout;
                case EsMealVisualLayout.ScrambledEggs:
                    return ScrambledEggsLayout;
                case EsMealVisualLayout.VegetableStew:
                    return VegetableStewLayout;
                default:
                    return VegetableStewLayout;
            }
        }

        private int GetMeshHash(Block containerBlock, EsVisualDescriptor descriptor, Vec3f foodTranslate)
        {
            string translateKey = foodTranslate == null
                ? string.Empty
                : string.Concat(foodTranslate.X.ToString("0.###"), "/", foodTranslate.Y.ToString("0.###"), "/", foodTranslate.Z.ToString("0.###"));

            string hashKey = string.Concat(
                containerBlock?.Code?.ToShortString() ?? "null",
                "|",
                descriptor?.GetCacheKey() ?? "null",
                "|",
                translateKey
            );

            return hashKey.GetHashCode();
        }

        private Dictionary<int, MultiTextureMeshRef> GetMeshRefs()
        {
            if (capi.ObjectCache.TryGetValue(MeshCacheKey, out object obj) && obj is Dictionary<int, MultiTextureMeshRef> cached)
            {
                return cached;
            }

            Dictionary<int, MultiTextureMeshRef> meshrefs = new Dictionary<int, MultiTextureMeshRef>();
            capi.ObjectCache[MeshCacheKey] = meshrefs;
            return meshrefs;
        }

        private void OnBlockTexturesLoaded()
        {
            textureSourceBlock = capi?.World?.GetBlock(new AssetLocation("game:claypot-blue-cooked"))
                ?? capi?.World?.GetBlock(new AssetLocation("claypot-blue-cooked"));

            RebuildExactTextureMappings();
        }

        private void OnLeaveWorld()
        {
            DisposeMeshCache();
        }

        private void DisposeMeshCache()
        {
            if (capi?.ObjectCache.TryGetValue(MeshCacheKey, out object obj) == true && obj is Dictionary<int, MultiTextureMeshRef> meshrefs)
            {
                foreach (KeyValuePair<int, MultiTextureMeshRef> entry in meshrefs)
                {
                    entry.Value?.Dispose();
                }

                capi.ObjectCache.Remove(MeshCacheKey);
            }
        }

        private void RebuildExactTextureMappings()
        {
            exactTextureMappings.Clear();
            Dictionary<string, string[]> mappings = textureSourceBlock?.Attributes?["textureMapping"]?.AsObject<Dictionary<string, string[]>>();
            if (mappings == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string[]> entry in mappings)
            {
                if (entry.Value == null || entry.Value.Length < 2)
                {
                    continue;
                }

                exactTextureMappings[entry.Key] = entry.Value;
            }
        }

        private static System.Func<EsVisualIngredient, bool> MatchCategory(string broadCategory)
        {
            return ingredient => ingredient != null && broadCategory.Equals(ingredient.BroadCategory, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetMeatyExtraElement(EsVisualIngredient ingredient, bool secondary)
        {
            bool fish = string.Equals(ingredient?.VisualToken, "meat.fish", StringComparison.OrdinalIgnoreCase);
            bool poultry = string.Equals(ingredient?.VisualToken, "meat.poultry", StringComparison.OrdinalIgnoreCase);

            if (fish)
            {
                return secondary ? "bowl/fish 2/*" : "bowl/fish/*";
            }

            if (poultry)
            {
                return secondary ? "bowl/poultry 2/*" : "bowl/poultry/*";
            }

            return secondary ? "bowl/red meat 2/*" : "bowl/red meat/*";
        }

        private sealed class SlotAssignment
        {
            public string ShapeElement { get; }

            public string TextureCode { get; }

            public string TextureName { get; }

            public bool IsBrothSurface { get; }

            public SlotAssignment(string shapeElement, string textureCode, string textureName, bool isBrothSurface = false)
            {
                ShapeElement = shapeElement;
                TextureCode = textureCode;
                TextureName = textureName;
                IsBrothSurface = isBrothSurface;
            }
        }

        private sealed class LayoutDefinition
        {
            public AssetLocation ShapeBase { get; }

            public SlotDefinition[] Slots { get; }

            public LayoutDefinition(AssetLocation shapeBase, SlotDefinition[] slots)
            {
                ShapeBase = shapeBase;
                Slots = slots ?? Array.Empty<SlotDefinition>();
            }
        }

        private sealed class SlotDefinition
        {
            public string TextureCode { get; }

            public string DefaultTextureName { get; }

            public string FixedTextureName { get; }

            public bool IsWaterSlot { get; }

            private readonly string shapeElement;
            private readonly System.Func<EsVisualIngredient, string> shapeElementResolver;
            private readonly System.Func<EsVisualIngredient, bool> matcher;

            private SlotDefinition(string textureCode, string defaultTextureName, string fixedTextureName, bool isWaterSlot, string shapeElement, System.Func<EsVisualIngredient, string> shapeElementResolver, System.Func<EsVisualIngredient, bool> matcher)
            {
                TextureCode = textureCode;
                DefaultTextureName = defaultTextureName;
                FixedTextureName = fixedTextureName;
                IsWaterSlot = isWaterSlot;
                this.shapeElement = shapeElement;
                this.shapeElementResolver = shapeElementResolver;
                this.matcher = matcher;
            }

            public static SlotDefinition Fixed(string textureCode, string shapeElement, System.Func<EsVisualIngredient, bool> matcher, string fixedTextureName = null, string defaultTextureName = null)
            {
                return new SlotDefinition(textureCode, defaultTextureName, fixedTextureName, false, shapeElement, null, matcher);
            }

            public static SlotDefinition Dynamic(string textureCode, System.Func<EsVisualIngredient, string> shapeElementResolver, System.Func<EsVisualIngredient, bool> matcher, string fixedTextureName = null, string defaultTextureName = null)
            {
                return new SlotDefinition(textureCode, defaultTextureName, fixedTextureName, false, null, shapeElementResolver, matcher);
            }

            public static SlotDefinition Water(string textureCode, string shapeElement, string fixedTextureName)
            {
                return new SlotDefinition(textureCode, fixedTextureName, fixedTextureName, true, shapeElement, null, null);
            }

            public bool Matches(EsVisualIngredient ingredient)
            {
                return matcher != null && matcher(ingredient);
            }

            public string ShapeElementFor(EsVisualIngredient ingredient)
            {
                if (!string.IsNullOrWhiteSpace(shapeElement))
                {
                    return shapeElement;
                }

                return shapeElementResolver?.Invoke(ingredient);
            }
        }
    }
}
