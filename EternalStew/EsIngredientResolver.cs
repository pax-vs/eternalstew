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
    /// <summary>
    /// Loads ES ingredient compatibility rules from assets and user config, then resolves
    /// whether a given stack is accepted and what visual token it should map to.
    /// </summary>
    public sealed class EsIngredientResolver
    {
        private const string AssetRuleFilePrefix = "config/ingredient-visuals-and-acceptance";
        private const string UserRuleFileName = "eternalstew_ingredient_rules.json";
        private const int UserRulePriorityBonus = 100000;
        private static readonly string[] DirectRejectTag = { "eternalstew-reject" };
        private const string DefaultUserRuleFileJson =
@"{
  ""version"": 1,
  ""description"": ""Local Eternal Stew ingredient compatibility rules. These rules override the shipped defaults. Add entries to the rules array; leave it empty if you do not need custom compatibility."",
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
        private readonly List<CompiledRule> compiledRules = new List<CompiledRule>();
        private readonly List<string> sourceSummaries = new List<string>();
        private int nextInsertOrder = 0;
        private TagSet directRejectTagSet = TagSet.Empty;

        public static EsIngredientResolver Current { get; private set; } = new EsIngredientResolver();

        public IReadOnlyList<string> SourceSummaries => sourceSummaries;

        private EsIngredientResolver()
        {
        }

        private EsIngredientResolver(ICoreAPI api)
        {
            this.api = api;
        }

        public static void Load(ICoreAPI api)
        {
            var resolver = new EsIngredientResolver(api);
            resolver.Reload();
            Current = resolver;
        }

        public static string GetUserRuleFilePath(ICoreAPI api)
        {
            string path = api?.GetOrCreateDataPath("ModConfig");
            return string.IsNullOrEmpty(path) ? null : Path.Combine(path, UserRuleFileName);
        }

        public void Reload()
        {
            compiledRules.Clear();
            sourceSummaries.Clear();
            nextInsertOrder = 0;

            if (api == null)
            {
                return;
            }

            if (api.CollectibleTagRegistry != null)
            {
                api.CollectibleTagRegistry.TryCreateTagSet(out directRejectTagSet, DirectRejectTag);
            }

            LoadAssetRuleSets();
            LoadUserRuleSet();

            api.Logger.Notification(
                "[EternalStew] Ingredient resolver loaded {0} rules from {1} source(s).",
                compiledRules.Count,
                sourceSummaries.Count
            );
        }

        public EsResolvedIngredient Resolve(ItemStack stack)
        {
            if (stack?.Collectible?.Code == null)
            {
                return EsResolvedIngredient.Rejected("null-stack");
            }

            AssetLocation code = stack.Collectible.Code;
            TagSet tags = stack.Collectible.GetTags(stack);

            if (IsRotCode(code))
            {
                return EsResolvedIngredient.Rejected("rot-not-allowed", "game:rot", "built-in");
            }

            if (EsLiquidRules.IsDisallowedLiquidIngredient(stack))
            {
                return EsResolvedIngredient.Rejected("liquid-not-solid-ingredient", code.ToShortString(), "built-in");
            }

            if (!directRejectTagSet.IsEmpty && !tags.IsEmpty && tags.Overlaps(directRejectTagSet))
            {
                return EsResolvedIngredient.Rejected("tag-reject", DirectRejectTag[0], "built-in");
            }

            CompiledRule bestRule = FindBestMatchingRule(code, tags);
            if (bestRule != null && bestRule.SourcePriority >= UserRulePriorityBonus)
            {
                return BuildRuleResult(bestRule);
            }

            if (EsVisualTokenRegistry.Current.TryResolveFromTags(tags, out string directBroadCategory, out string directVisualToken, out string matchedTag))
            {
                return EsResolvedIngredient.AcceptedMatch("direct-tag", directBroadCategory, directVisualToken, matchedTag, "visual-token-registry");
            }

            if (bestRule != null)
            {
                return BuildRuleResult(bestRule);
            }

            EsResolvedIngredient fallback = ResolveByHeuristic(code);
            if (fallback != null)
            {
                return fallback;
            }

            return EsResolvedIngredient.Rejected("no-match");
        }

        private void LoadAssetRuleSets()
        {
            Dictionary<AssetLocation, EsIngredientRuleSet> assets = api.Assets.GetMany<EsIngredientRuleSet>(api.Logger, AssetRuleFilePrefix);
            if (assets == null || assets.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<AssetLocation, EsIngredientRuleSet> entry in assets
                .Where(val => val.Value != null)
                .OrderByDescending(val => val.Value.Priority)
                .ThenBy(val => val.Key.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                AddRuleSet(entry.Value, entry.Key.ToString(), 0);
            }
        }

        private void LoadUserRuleSet()
        {
            string file = GetUserRuleFilePath(api);
            if (string.IsNullOrWhiteSpace(file))
            {
                return;
            }

            EnsureUserRuleFileExists(file);

            if (!File.Exists(file))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(file);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return;
                }

                EsIngredientRuleSet ruleSet = JsonSerializer.Deserialize<EsIngredientRuleSet>(json, UserJsonOptions);
                if (ruleSet != null)
                {
                    AddRuleSet(ruleSet, file, UserRulePriorityBonus);
                }
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[EternalStew] Failed to load user ingredient rules from {0}: {1}", file, ex.Message);
            }
        }

        private void EnsureUserRuleFileExists(string file)
        {
            if (File.Exists(file))
            {
                return;
            }

            try
            {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(file, DefaultUserRuleFileJson + Environment.NewLine);
                api.Logger.Notification("[EternalStew] Created default user ingredient rules file at {0}", file);
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[EternalStew] Failed to create user ingredient rules file at {0}: {1}", file, ex.Message);
            }
        }

        private void AddRuleSet(EsIngredientRuleSet ruleSet, string sourceLabel, int priorityBonus)
        {
            if (ruleSet?.Rules == null || ruleSet.Rules.Count == 0)
            {
                return;
            }

            int added = 0;
            int sourcePriority = priorityBonus + ruleSet.Priority;

            foreach (EsIngredientRule rule in ruleSet.Rules.Where(rule => rule != null && rule.Enabled))
            {
                if (TryCompileRule(rule, sourceLabel, sourcePriority, out CompiledRule compiled))
                {
                    compiledRules.Add(compiled);
                    added++;
                }
            }

            if (added > 0)
            {
                sourceSummaries.Add($"{sourceLabel} ({added})");
            }
        }

        private bool TryCompileRule(EsIngredientRule rule, string sourceLabel, int sourcePriority, out CompiledRule compiled)
        {
            compiled = null;

            string[] domains = NormalizeStrings(rule.Domains);
            string[] codes = NormalizeStrings(rule.Codes);
            string[] tagsAny = NormalizeStrings(rule.TagsAny);
            string[] tagsAll = NormalizeStrings(rule.TagsAll);

            bool hasMatcher = domains.Length > 0 || codes.Length > 0 || tagsAny.Length > 0 || tagsAll.Length > 0;
            if (!hasMatcher)
            {
                return false;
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

            compiled = new CompiledRule
            {
                Id = string.IsNullOrWhiteSpace(rule.Id) ? "(unnamed-rule)" : rule.Id.Trim(),
                SourceLabel = sourceLabel,
                SourcePriority = sourcePriority,
                RulePriority = rule.Priority,
                InsertOrder = nextInsertOrder++,
                Accept = rule.Accept,
                BroadCategory = ResolveBroadCategory(rule),
                VisualToken = NormalizeSingle(rule.VisualToken),
                Domains = domains,
                Codes = codes,
                TagsAny = tagsAny,
                TagsAll = tagsAll,
                TagsAnySet = tagsAnySet,
                TagsAllSet = tagsAllSet,
                HasTagsAny = tagsAny.Length > 0,
                HasTagsAll = tagsAll.Length > 0
            };

            return true;
        }

        private CompiledRule FindBestMatchingRule(AssetLocation code, TagSet tags)
        {
            CompiledRule bestRule = null;
            int bestScore = int.MinValue;

            foreach (CompiledRule rule in compiledRules)
            {
                if (!rule.TryGetMatchScore(code, tags, out int score))
                {
                    continue;
                }

                if (bestRule == null || IsBetterMatch(rule, score, bestRule, bestScore))
                {
                    bestRule = rule;
                    bestScore = score;
                }
            }

            return bestRule;
        }

        private static bool IsBetterMatch(CompiledRule candidate, int candidateScore, CompiledRule current, int currentScore)
        {
            int bySource = candidate.SourcePriority.CompareTo(current.SourcePriority);
            if (bySource != 0) return bySource > 0;

            int byRulePriority = candidate.RulePriority.CompareTo(current.RulePriority);
            if (byRulePriority != 0) return byRulePriority > 0;

            int byScore = candidateScore.CompareTo(currentScore);
            if (byScore != 0) return byScore > 0;

            if (candidate.Accept != current.Accept)
            {
                return !candidate.Accept;
            }

            return candidate.InsertOrder < current.InsertOrder;
        }

        private static EsResolvedIngredient BuildRuleResult(CompiledRule rule)
        {
            return rule.Accept
                ? EsResolvedIngredient.AcceptedMatch("matched-rule", rule.BroadCategory, rule.VisualToken, rule.Id, rule.SourceLabel)
                : EsResolvedIngredient.Rejected("rule-reject", rule.Id, rule.SourceLabel);
        }

        private static bool IsRotCode(AssetLocation code)
        {
            return string.Equals(code?.Path, "rot", StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveBroadCategory(EsIngredientRule rule)
        {
            string broadCategory = NormalizeSingle(rule?.BroadCategory);
            if (!string.IsNullOrWhiteSpace(broadCategory))
            {
                return broadCategory;
            }

            string visualToken = NormalizeSingle(rule?.VisualToken);
            return !string.IsNullOrWhiteSpace(visualToken)
                && EsVisualTokenRegistry.Current.TryGetBroadCategory(visualToken, out string inferredCategory)
                    ? inferredCategory
                    : null;
        }

        private static string[] NormalizeStrings(string[] values)
        {
            if (values == null || values.Length == 0)
            {
                return Array.Empty<string>();
            }

            return values
                .Where(val => !string.IsNullOrWhiteSpace(val))
                .Select(val => val.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string NormalizeSingle(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static bool MatchesCodePattern(string pattern, AssetLocation code)
        {
            if (string.IsNullOrWhiteSpace(pattern) || code == null)
            {
                return false;
            }

            string fullCode = code.Domain + ":" + code.Path;
            return pattern.Contains(":")
                ? WildcardUtil.Match(pattern, fullCode)
                : WildcardUtil.Match(pattern, code.Path);
        }

        private static int GetCodePatternSpecificity(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                return 0;
            }

            bool exact = pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0;
            int literalChars = pattern.Count(ch => ch != '*' && ch != '?');
            return (exact ? 10000 : 6000) + literalChars;
        }

        private static int GetStringSpecificity(string[] values)
        {
            if (values == null || values.Length == 0)
            {
                return 0;
            }

            return values.Max(value => value?.Length ?? 0);
        }

        private static EsResolvedIngredient ResolveByHeuristic(AssetLocation code)
        {
            string path = code?.Path?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            if (path.Contains("waterportion")) return AcceptedHeuristic("liquid", "liquid.water");
            if (path.Contains("egg")) return AcceptedHeuristic("egg", "egg.basic");
            if (path.Contains("redmeat") || path.Contains("meat") || path.Contains("bushmeat") || path.Contains("sausage")) return AcceptedHeuristic("meat", "meat.red");
            if (path.Contains("poultry")) return AcceptedHeuristic("meat", "meat.poultry");
            if (path.Contains("fish")) return AcceptedHeuristic("meat", "meat.fish");
            if (path.Contains("grain") || path.Contains("flour") || path.StartsWith("bread-")) return AcceptedHeuristic("grain", "grain.generic");
            if (path.Contains("cabbage")) return AcceptedHeuristic("vegetable", "vegetable.cabbage");
            if (path.Contains("carrot") || path.Contains("parsnip") || path.Contains("turnip")) return AcceptedHeuristic("vegetable", "vegetable.root");
            if (path.Contains("onion")) return AcceptedHeuristic("vegetable", "vegetable.onion");
            if (path.Contains("pumpkin")) return AcceptedHeuristic("vegetable", "vegetable.pumpkin");
            if (path.Contains("bellpepper")) return AcceptedHeuristic("vegetable", "vegetable.pepper");
            if (string.Equals(path, "vegetable-cassava", StringComparison.OrdinalIgnoreCase)) return AcceptedHeuristic("vegetable", "vegetable.cassava");
            if (path.Contains("mushroom")) return AcceptedHeuristic("vegetable", "vegetable.mushroom");
            if (path.Contains("legume") || path.Contains("peanut") || path.Contains("soybean")) return AcceptedHeuristic("vegetable", "vegetable.legume");
            if (path.Contains("olive")) return AcceptedHeuristic("vegetable", "vegetable.olive");
            if (path.Contains("fennel")) return AcceptedHeuristic("vegetable", "vegetable.fennel");
            if (path.Contains("vegetable") || path.Contains("pickledvegetable") || path.Contains("pickledlegume")) return AcceptedHeuristic("vegetable", "vegetable.generic");
            if (path.Contains("fruit") || path.Contains("berry") || path.Contains("currant") || path.Contains("apple") || path.Contains("pear") || path.Contains("peach") || path.Contains("cherry") || path.Contains("lychee")) return AcceptedHeuristic("fruit", "fruit.generic");

            return null;
        }

        private static EsResolvedIngredient AcceptedHeuristic(string broadCategory, string visualToken)
        {
            return EsResolvedIngredient.AcceptedMatch("fallback-heuristic", broadCategory, visualToken, "(heuristic)", "built-in");
        }

        private class CompiledRule
        {
            public string Id;
            public string SourceLabel;
            public int SourcePriority;
            public int RulePriority;
            public int InsertOrder;
            public bool Accept;
            public string BroadCategory;
            public string VisualToken;
            public string[] Domains = Array.Empty<string>();
            public string[] Codes = Array.Empty<string>();
            public string[] TagsAny = Array.Empty<string>();
            public string[] TagsAll = Array.Empty<string>();
            public TagSet TagsAnySet = TagSet.Empty;
            public TagSet TagsAllSet = TagSet.Empty;
            public bool HasTagsAny;
            public bool HasTagsAll;

            public bool TryGetMatchScore(AssetLocation code, TagSet stackTags, out int score)
            {
                score = 0;

                if (Domains.Length > 0 && !Domains.Contains(code.Domain, StringComparer.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (Domains.Length > 0)
                {
                    score += 100 + Domains.Max(domain => domain?.Length ?? 0);
                }

                if (Codes.Length > 0)
                {
                    bool codeMatched = false;
                    int bestCodeScore = 0;
                    for (int i = 0; i < Codes.Length; i++)
                    {
                        if (MatchesCodePattern(Codes[i], code))
                        {
                            codeMatched = true;
                            bestCodeScore = Math.Max(bestCodeScore, GetCodePatternSpecificity(Codes[i]));
                        }
                    }

                    if (!codeMatched)
                    {
                        return false;
                    }

                    score += bestCodeScore;
                }

                if (HasTagsAny && (stackTags.IsEmpty || !stackTags.Overlaps(TagsAnySet)))
                {
                    return false;
                }

                if (HasTagsAny)
                {
                    score += 7000 + GetStringSpecificity(TagsAny);
                }

                if (HasTagsAll && (stackTags.IsEmpty || !TagsAllSet.IsFullyContainedIn(stackTags)))
                {
                    return false;
                }

                if (HasTagsAll)
                {
                    score += 8000 + GetStringSpecificity(TagsAll);
                }

                return true;
            }
        }
    }
}
