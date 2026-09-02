using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EternalStew
{
    /// <summary>
    /// Loads ES visual token catalogs from assets and provides runtime token-to-texture resolution.
    /// </summary>
    public sealed class EsVisualTokenRegistry
    {
        private const string AssetTokenFilePrefix = "config/internal/visual-tokens";
        private const string DirectVisualTagPrefix = "eternalstew-";

        private readonly ICoreAPI api;
        private readonly Dictionary<string, EsVisualTokenDefinition> tokenMappings = new Dictionary<string, EsVisualTokenDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> sourceSummaries = new List<string>();
        private readonly List<CompiledTagMapping> directTagMappings = new List<CompiledTagMapping>();

        public static EsVisualTokenRegistry Current { get; private set; } = new EsVisualTokenRegistry();

        public IReadOnlyDictionary<string, EsVisualTokenDefinition> TokenMappings => tokenMappings;

        public IReadOnlyList<string> SourceSummaries => sourceSummaries;

        private EsVisualTokenRegistry()
        {
        }

        private EsVisualTokenRegistry(ICoreAPI api)
        {
            this.api = api;
        }

        public static void Load(ICoreAPI api)
        {
            var registry = new EsVisualTokenRegistry(api);
            registry.Reload();
            Current = registry;
        }

        public void Reload()
        {
            tokenMappings.Clear();
            sourceSummaries.Clear();
            directTagMappings.Clear();

            if (api == null)
            {
                return;
            }

            Dictionary<AssetLocation, EsVisualTokenCatalog> assets = api.Assets.GetMany<EsVisualTokenCatalog>(api.Logger, AssetTokenFilePrefix);
            if (assets == null || assets.Count == 0)
            {
                api.Logger.Warning("[EternalStew] No visual token catalogs found under assets/*/{0}.", AssetTokenFilePrefix);
                return;
            }

            var compiledTokens = new List<CompiledToken>();
            int insertOrder = 0;

            foreach (KeyValuePair<AssetLocation, EsVisualTokenCatalog> entry in assets
                .Where(val => val.Value != null)
                .OrderByDescending(val => val.Value.Priority)
                .ThenBy(val => val.Key.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                int added = AddCatalog(compiledTokens, entry.Key.ToString(), entry.Value, ref insertOrder);
                if (added > 0)
                {
                    sourceSummaries.Add($"{entry.Key} ({added})");
                }
            }

            foreach (CompiledToken token in compiledTokens
                .OrderByDescending(val => val.Priority)
                .ThenBy(val => val.InsertOrder))
            {
                if (tokenMappings.ContainsKey(token.Token))
                {
                    continue;
                }

                tokenMappings[token.Token] = new EsVisualTokenDefinition
                {
                    Token = token.Token,
                    Priority = token.Priority,
                    BroadCategory = token.BroadCategory,
                    TextureCode = token.TextureCode,
                    TextureName = token.TextureName
                };
            }

            BuildDirectTagMappings();

            api.Logger.Notification(
                "[EternalStew] Visual token registry loaded {0} token(s) from {1} source(s).",
                tokenMappings.Count,
                sourceSummaries.Count
            );
        }

        public bool TryGetMapping(string token, out string textureCode, out string textureName)
        {
            textureCode = null;
            textureName = null;

            if (string.IsNullOrWhiteSpace(token) || !tokenMappings.TryGetValue(token.Trim(), out EsVisualTokenDefinition mapping))
            {
                return false;
            }

            textureCode = mapping.TextureCode;
            textureName = mapping.TextureName;
            return !string.IsNullOrWhiteSpace(textureCode) && !string.IsNullOrWhiteSpace(textureName);
        }

        public bool TryGetBroadCategory(string token, out string broadCategory)
        {
            broadCategory = null;

            if (string.IsNullOrWhiteSpace(token) || !tokenMappings.TryGetValue(token.Trim(), out EsVisualTokenDefinition mapping))
            {
                return false;
            }

            broadCategory = Normalize(mapping.BroadCategory);
            return !string.IsNullOrWhiteSpace(broadCategory);
        }

        public bool TryResolveFromTags(TagSet stackTags, out string broadCategory, out string visualToken, out string matchedTag)
        {
            broadCategory = null;
            visualToken = null;
            matchedTag = null;

            if (stackTags.IsEmpty)
            {
                return false;
            }

            for (int i = 0; i < directTagMappings.Count; i++)
            {
                CompiledTagMapping mapping = directTagMappings[i];
                if (!stackTags.Overlaps(mapping.TagSet))
                {
                    continue;
                }

                broadCategory = mapping.BroadCategory;
                visualToken = mapping.VisualToken;
                matchedTag = mapping.TagName;
                return !string.IsNullOrWhiteSpace(broadCategory) && !string.IsNullOrWhiteSpace(visualToken);
            }

            return false;
        }

        private static int AddCatalog(List<CompiledToken> compiledTokens, string sourceLabel, EsVisualTokenCatalog catalog, ref int insertOrder)
        {
            if (catalog?.Tokens == null || catalog.Tokens.Count == 0)
            {
                return 0;
            }

            int added = 0;

            foreach (EsVisualTokenDefinition token in catalog.Tokens
                .Where(token => token != null && token.Enabled)
                .OrderByDescending(token => token.Priority)
                .ThenBy(token => token.Token ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                string tokenName = Normalize(token.Token);
                string textureCode = Normalize(token.TextureCode);
                string textureName = Normalize(token.TextureName);
                if (string.IsNullOrWhiteSpace(tokenName) || string.IsNullOrWhiteSpace(textureCode) || string.IsNullOrWhiteSpace(textureName))
                {
                    continue;
                }

                compiledTokens.Add(new CompiledToken
                {
                    Token = tokenName,
                    Priority = catalog.Priority + token.Priority,
                    InsertOrder = insertOrder++,
                    BroadCategory = Normalize(token.BroadCategory),
                    TextureCode = textureCode,
                    TextureName = textureName,
                    SourceLabel = sourceLabel
                });
                added++;
            }

            return added;
        }

        private static string Normalize(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private void BuildDirectTagMappings()
        {
            if (api?.CollectibleTagRegistry == null || tokenMappings.Count == 0)
            {
                return;
            }

            foreach (EsVisualTokenDefinition mapping in tokenMappings.Values)
            {
                string tagName = BuildDirectTagName(mapping.Token);
                if (string.IsNullOrWhiteSpace(tagName))
                {
                    continue;
                }

                api.CollectibleTagRegistry.TryCreateTagSet(out TagSet tagSet, new[] { tagName });
                if (tagSet.IsEmpty)
                {
                    continue;
                }

                directTagMappings.Add(new CompiledTagMapping
                {
                    TagName = tagName,
                    TagSet = tagSet,
                    BroadCategory = Normalize(mapping.BroadCategory),
                    VisualToken = Normalize(mapping.Token)
                });
            }

            directTagMappings.Sort((left, right) =>
            {
                int bySegments = right.PathSegments.CompareTo(left.PathSegments);
                if (bySegments != 0)
                {
                    return bySegments;
                }

                return right.TagName.Length.CompareTo(left.TagName.Length);
            });
        }

        private static string BuildDirectTagName(string token)
        {
            string normalized = Normalize(token);
            return string.IsNullOrWhiteSpace(normalized)
                ? null
                : DirectVisualTagPrefix + normalized.Replace('.', '-');
        }

        private sealed class CompiledToken
        {
            public string Token { get; set; }

            public int Priority { get; set; }

            public int InsertOrder { get; set; }

            public string BroadCategory { get; set; }

            public string TextureCode { get; set; }

            public string TextureName { get; set; }

            public string SourceLabel { get; set; }
        }

        private sealed class CompiledTagMapping
        {
            public string TagName { get; set; }

            public TagSet TagSet { get; set; }

            public string BroadCategory { get; set; }

            public string VisualToken { get; set; }

            public int PathSegments => string.IsNullOrWhiteSpace(TagName) ? 0 : TagName.Count(ch => ch == '/');
        }
    }
}
