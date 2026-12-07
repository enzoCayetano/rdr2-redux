namespace RDR2Coop.Net
{
    // A partner's H1 B line (src/Net/HuntMessage.cs) is live state: a partner who turns hunts off stops
    // sending, and a stale line would keep them in every hunt from then on (review).
    static class HuntBoardRules
    {
        public const long LiveMs = 90000;

        public static bool Fresh(long now, long receivedMs) => now - receivedMs <= LiveMs;
    }
}
