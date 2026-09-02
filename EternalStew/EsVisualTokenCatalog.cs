using System.Collections.Generic;

namespace EternalStew
{
    /// <summary>
    /// Root JSON structure for Eternal Stew visual token catalogs.
    /// Catalogs map ES visual tokens to existing vanilla meal texture targets.
    /// </summary>
    public class EsVisualTokenCatalog
    {
        public int Version { get; set; } = 1;

        public int Priority { get; set; } = 0;

        public string Description { get; set; }

        public List<EsVisualTokenDefinition> Tokens { get; set; } = new List<EsVisualTokenDefinition>();
    }

    /// <summary>
    /// One visual token to vanilla texture mapping.
    /// </summary>
    public class EsVisualTokenDefinition
    {
        public string Token { get; set; }

        public int Priority { get; set; } = 0;

        public bool Enabled { get; set; } = true;

        public string BroadCategory { get; set; }

        public string TextureCode { get; set; }

        public string TextureName { get; set; }
    }
}
