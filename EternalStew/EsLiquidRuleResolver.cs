using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace EternalStew
{
    internal sealed class EsLiquidRuleMatch
    {
        public bool Accepted { get; set; }
        public string VisualToken { get; set; }
    }

    internal sealed class EsLiquidRuleResolver
    {
        private const string AssetRuleFilePrefix = "config/liquids-visuals-and-acceptance";
        private const string TokenFilePrefix = "config/internal/liquid-visual-tokens";
        private const string UserRuleFileName = "eternalstew_liquid_rules.json";
        private const int UserRulePriorityBonus = 100000;
        private const string DefaultUserRuleFileJson =
@"{
  ""version"": 1,
  ""description"": ""Local Eternal Stew liquid compatibility rules. These rules override the shipped defaults. Add entries to the rules array; leave it empty if you do not need custom compatibility."",
  ""rules"": [
  ]
}";

        private static readonly JsonSerializerOptions UserJsonOptions = new JsonSerializerOptions
        {
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip
        };

        private readonly ICoreAPI api;
        private readonly List<CompiledRule> rules = new List<CompiledRule>();
        private readonly Dictionary<string, (int Priority, AssetLocation Texture)> tokens =
            new Dictionary<string, (int Priority, AssetLocation Texture)>(StringComparer.OrdinalIgnoreCase);
        private int nextInsertOrder;

        public static EsLiquidRuleResolver Current { get; private set; } = new EsLiquidRuleResolver();

        private EsLiquidRuleResolver()
        {
        }

        private EsLiquidRuleResolver(ICoreAPI api)
        {
            this.api = api;
        }

        public static void Load(ICoreAPI api)
        {
            EsLiquidRuleResolver resolver = new EsLiquidRuleResolver(api);
            resolver.Reload();
            Current = resolver;
        }

        public void Reload()
        {
            rules.Clear();
            tokens.Clear();
            nextInsertOrder = 0;
            if (api == null) return;

            LoadVisualTokens();
            LoadAssetRuleSets();
            LoadUserRuleSet();
            api.Logger.Notification(
                "[EternalStew] Liquid resolver loaded {0} rules and {1} visual tokens.",
                rules.Count,
                tokens.Count);
        }

        public EsLiquidRuleMatch Resolve(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null) return null;

            TagSet tags = stack.Collectible.GetTags(stack);
            AssetLocation liquidCode = EsLiquidRules.TryGetLiquidCode(stack, out AssetLocation alias)
                ? alias
                : null;
            CompiledRule best = null;
            int bestScore = int.MinValue;
            foreach (CompiledRule rule in rules)
            {
                bool matched = rule.TryGetMatchScore(code, tags, out int score);
                if (liquidCode != null && rule.TryGetMatchScore(liquidCode, tags, out int aliasScore))
                {
                    matched = true;
                    score = Math.Max(score, aliasScore);
                }
                if (!matched) continue;
                if (best == null || IsBetterMatch(rule, score, best, bestScore))
                {
                    best = rule;
                    bestScore = score;
                }
            }

            return best == null
                ? null
                : new EsLiquidRuleMatch { Accepted = best.Accept, VisualToken = best.VisualToken };
        }

        public AssetLocation ResolveTexture(ItemStack stack)
        {
            EsLiquidRuleMatch match = Resolve(stack);
            if (match?.Accepted != true || string.IsNullOrWhiteSpace(match.VisualToken)) return null;

            AssetLocation texture = null;
            if (tokens.TryGetValue(match.VisualToken, out var mapped))
            {
                texture = mapped.Texture;
            }
            else if (match.VisualToken.Contains(":"))
            {
                try
                {
                    texture = AssetLocation.Create(match.VisualToken, "game");
                }
                catch
                {
                    return null;
                }
            }

            if (texture == null || api?.Assets == null) return null;
            AssetLocation path = texture.Clone()
                .WithPathPrefixOnce("textures/")
                .WithPathAppendixOnce(".png");
            return api.Assets.Exists(path) ? texture.Clone() : null;
        }

        private void LoadVisualTokens()
        {
            Dictionary<AssetLocation, EsLiquidVisualTokenCatalog> assets =
                api.Assets.GetMany<EsLiquidVisualTokenCatalog>(api.Logger, TokenFilePrefix);
            if (assets == null) return;

            foreach (KeyValuePair<AssetLocation, EsLiquidVisualTokenCatalog> entry in assets
                .Where(entry => entry.Value?.Tokens != null)
                .OrderBy(entry => entry.Key.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                foreach (EsLiquidVisualToken token in entry.Value.Tokens.Where(token => token?.Enabled == true))
                {
                    string name = NormalizeSingle(token.Token);
                    string rawTexture = NormalizeSingle(token.Texture);
                    if (name == null || rawTexture == null) continue;

                    try
                    {
                        AssetLocation texture = AssetLocation.Create(rawTexture, "game");
                        int priority = entry.Value.Priority + token.Priority;
                        if (!tokens.TryGetValue(name, out var existing) || priority > existing.Priority)
                        {
                            tokens[name] = (priority, texture);
                        }
                    }
                    catch (Exception ex)
                    {
                        api.Logger.Warning(
                            "[EternalStew] Invalid liquid visual token {0} in {1}: {2}",
                            name,
                            entry.Key,
                            ex.Message);
                    }
                }
            }
        }

        private void LoadAssetRuleSets()
        {
            Dictionary<AssetLocation, EsLiquidRuleSet> assets =
                api.Assets.GetMany<EsLiquidRuleSet>(api.Logger, AssetRuleFilePrefix);
            if (assets == null) return;

            foreach (KeyValuePair<AssetLocation, EsLiquidRuleSet> entry in assets
                .Where(entry => entry.Value != null)
                .OrderByDescending(entry => entry.Value.Priority)
                .ThenBy(entry => entry.Key.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                AddRuleSet(entry.Value, entry.Key.ToString(), 0);
            }
        }

        private void LoadUserRuleSet()
        {
            string directory = api.GetOrCreateDataPath("ModConfig");
            if (string.IsNullOrEmpty(directory)) return;
            string file = Path.Combine(directory, UserRuleFileName);

            if (!File.Exists(file))
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(file, DefaultUserRuleFileJson + Environment.NewLine);
                    api.Logger.Notification("[EternalStew] Created default user liquid rules file at {0}", file);
                }
                catch (Exception ex)
                {
                    api.Logger.Warning("[EternalStew] Failed to create user liquid rules file at {0}: {1}", file, ex.Message);
                    return;
                }
            }

            try
            {
                string json = File.ReadAllText(file);
                if (string.IsNullOrWhiteSpace(json)) return;
                EsLiquidRuleSet ruleSet = JsonSerializer.Deserialize<EsLiquidRuleSet>(json, UserJsonOptions);
                if (ruleSet != null) AddRuleSet(ruleSet, file, UserRulePriorityBonus);
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[EternalStew] Failed to load user liquid rules from {0}: {1}", file, ex.Message);
            }
        }

        private void AddRuleSet(EsLiquidRuleSet ruleSet, string sourceLabel, int priorityBonus)
        {
            if (ruleSet?.Rules == null) return;
            int sourcePriority = priorityBonus + ruleSet.Priority;
            foreach (EsLiquidRule rule in ruleSet.Rules.Where(rule => rule?.Enabled == true))
            {
                string[] domains = NormalizeStrings(rule.Domains);
                string[] codes = NormalizeStrings(rule.Codes);
                string[] tagsAny = NormalizeStrings(rule.TagsAny);
                string[] tagsAll = NormalizeStrings(rule.TagsAll);
                if (domains.Length == 0 && codes.Length == 0 && tagsAny.Length == 0 && tagsAll.Length == 0)
                {
                    continue;
                }

                if ((tagsAny.Length > 0 || tagsAll.Length > 0) && api.CollectibleTagRegistry == null)
                {
                    continue;
                }

                TagSet tagsAnySet = TagSet.Empty;
                TagSet tagsAllSet = TagSet.Empty;
                if (tagsAny.Length > 0)
                {
                    api.CollectibleTagRegistry.TryCreateTagSetAndLogIssues(out tagsAnySet, tagsAny);
                }
                if (tagsAll.Length > 0)
                {
                    api.CollectibleTagRegistry.TryCreateTagSetAndLogIssues(out tagsAllSet, tagsAll);
                }

                rules.Add(new CompiledRule
                {
                    SourcePriority = sourcePriority,
                    RulePriority = rule.Priority,
                    InsertOrder = nextInsertOrder++,
                    Accept = rule.Accept,
                    VisualToken = NormalizeSingle(rule.VisualToken),
                    Domains = domains,
                    Codes = codes,
                    TagsAny = tagsAny,
                    TagsAll = tagsAll,
                    TagsAnySet = tagsAnySet,
                    TagsAllSet = tagsAllSet
                });
            }
        }

        private static bool IsBetterMatch(CompiledRule candidate, int candidateScore, CompiledRule current, int currentScore)
        {
            int bySource = candidate.SourcePriority.CompareTo(current.SourcePriority);
            if (bySource != 0) return bySource > 0;
            int byPriority = candidate.RulePriority.CompareTo(current.RulePriority);
            if (byPriority != 0) return byPriority > 0;
            int byScore = candidateScore.CompareTo(currentScore);
            if (byScore != 0) return byScore > 0;
            if (candidate.Accept != current.Accept) return !candidate.Accept;
            return candidate.InsertOrder < current.InsertOrder;
        }

        private static string[] NormalizeStrings(string[] values)
        {
            return values == null
                ? Array.Empty<string>()
                : values.Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
        }

        private static string NormalizeSingle(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static bool MatchesCodePattern(string pattern, AssetLocation code)
        {
            if (string.IsNullOrWhiteSpace(pattern) || code == null) return false;
            string fullCode = code.Domain + ":" + code.Path;
            return pattern.Contains(":")
                ? WildcardUtil.Match(pattern, fullCode)
                : WildcardUtil.Match(pattern, code.Path);
        }

        private static int GetCodePatternSpecificity(string pattern)
        {
            bool exact = pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0;
            int literalChars = pattern.Count(ch => ch != '*' && ch != '?');
            return (exact ? 10000 : 6000) + literalChars;
        }

        private sealed class CompiledRule
        {
            public int SourcePriority;
            public int RulePriority;
            public int InsertOrder;
            public bool Accept;
            public string VisualToken;
            public string[] Domains = Array.Empty<string>();
            public string[] Codes = Array.Empty<string>();
            public string[] TagsAny = Array.Empty<string>();
            public string[] TagsAll = Array.Empty<string>();
            public TagSet TagsAnySet = TagSet.Empty;
            public TagSet TagsAllSet = TagSet.Empty;

            public bool TryGetMatchScore(AssetLocation code, TagSet stackTags, out int score)
            {
                score = 0;
                if (Domains.Length > 0)
                {
                    if (!Domains.Contains(code.Domain, StringComparer.OrdinalIgnoreCase)) return false;
                    score += 100 + Domains.Max(domain => domain.Length);
                }

                if (Codes.Length > 0)
                {
                    int bestCodeScore = -1;
                    foreach (string pattern in Codes)
                    {
                        if (MatchesCodePattern(pattern, code))
                        {
                            bestCodeScore = Math.Max(bestCodeScore, GetCodePatternSpecificity(pattern));
                        }
                    }
                    if (bestCodeScore < 0) return false;
                    score += bestCodeScore;
                }

                if (TagsAny.Length > 0)
                {
                    if (stackTags.IsEmpty || !stackTags.Overlaps(TagsAnySet)) return false;
                    score += 7000 + TagsAny.Max(tag => tag.Length);
                }

                if (TagsAll.Length > 0)
                {
                    if (stackTags.IsEmpty || !TagsAllSet.IsFullyContainedIn(stackTags)) return false;
                    score += 8000 + TagsAll.Max(tag => tag.Length);
                }

                return true;
            }
        }
    }
}
