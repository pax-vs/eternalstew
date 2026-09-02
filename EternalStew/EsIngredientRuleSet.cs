using System.Collections.Generic;

namespace EternalStew
{
    /// <summary>
    /// Root JSON structure for Eternal Stew ingredient compatibility rules.
    /// Multiple rule sets can be shipped by assets; priority is an optional advanced override.
    /// </summary>
    public class EsIngredientRuleSet
    {
        public int Version { get; set; } = 1;

        public int Priority { get; set; } = 0;

        public string Description { get; set; }

        public List<EsIngredientRule> Rules { get; set; } = new List<EsIngredientRule>();
    }

    /// <summary>
    /// One rule for accepting/rejecting a collectible and mapping it to an ES visual token.
    /// All populated selector groups must match; within a group, any one value is sufficient.
    /// Rules are ranked automatically by source and matcher specificity; priority is optional.
    /// </summary>
    public class EsIngredientRule
    {
        public string Id { get; set; }

        public int Priority { get; set; } = 0;

        public bool Enabled { get; set; } = true;

        public bool Accept { get; set; } = true;

        public string BroadCategory { get; set; }

        public string VisualToken { get; set; }

        public string[] Domains { get; set; }

        public string[] Codes { get; set; }

        public string[] TagsAny { get; set; }

        public string[] TagsAll { get; set; }
    }
}
