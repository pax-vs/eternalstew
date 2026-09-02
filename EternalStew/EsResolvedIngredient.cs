namespace EternalStew
{
    /// <summary>
    /// Acceptance and visual category resolved for an ingredient stack.
    /// </summary>
    public class EsResolvedIngredient
    {
        public bool Accepted { get; private set; }

        public string ReasonCode { get; private set; }

        public string BroadCategory { get; private set; }

        public string VisualToken { get; private set; }

        public string MatchedRuleId { get; private set; }

        public string MatchedSource { get; private set; }

        public bool HasVisual => !string.IsNullOrWhiteSpace(VisualToken);

        public static EsResolvedIngredient AcceptedMatch(string reasonCode, string broadCategory, string visualToken, string matchedRuleId, string matchedSource)
        {
            return new EsResolvedIngredient
            {
                Accepted = true,
                ReasonCode = reasonCode,
                BroadCategory = broadCategory,
                VisualToken = visualToken,
                MatchedRuleId = matchedRuleId,
                MatchedSource = matchedSource
            };
        }

        public static EsResolvedIngredient Rejected(string reasonCode, string matchedRuleId = null, string matchedSource = null)
        {
            return new EsResolvedIngredient
            {
                Accepted = false,
                ReasonCode = reasonCode,
                MatchedRuleId = matchedRuleId,
                MatchedSource = matchedSource
            };
        }
    }
}
