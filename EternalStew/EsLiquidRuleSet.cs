using System.Collections.Generic;

namespace EternalStew
{
    public sealed class EsLiquidRuleSet
    {
        public int Version { get; set; } = 1;
        public int Priority { get; set; }
        public string Description { get; set; }
        public List<EsLiquidRule> Rules { get; set; } = new List<EsLiquidRule>();
    }

    public sealed class EsLiquidRule
    {
        public string Id { get; set; }
        public int Priority { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Accept { get; set; } = true;
        public string VisualToken { get; set; }
        public string[] Domains { get; set; }
        public string[] Codes { get; set; }
        public string[] TagsAny { get; set; }
        public string[] TagsAll { get; set; }
    }

    public sealed class EsLiquidVisualTokenCatalog
    {
        public int Version { get; set; } = 1;
        public int Priority { get; set; }
        public List<EsLiquidVisualToken> Tokens { get; set; } = new List<EsLiquidVisualToken>();
    }

    public sealed class EsLiquidVisualToken
    {
        public string Token { get; set; }
        public int Priority { get; set; }
        public bool Enabled { get; set; } = true;
        public string Texture { get; set; }
    }
}
