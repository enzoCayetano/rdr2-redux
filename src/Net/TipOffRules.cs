namespace RDR2Coop.Net
{
    // Selling a partner out at a sheriff's office: who may, how often, and for how much.
    static class TipOffRules
    {
        public const double Cut = 0.25;
        public const long PerTargetMs = 1800000;   // one tip per betrayer per target, every 30 real minutes
        public const long NeverMs = long.MinValue; // nobody has tipped this target yet
        public const float OfficeMetres = 8f;

        // nearOffice and onFoot are positions from the caller; NeverMs means never tipped this one.
        public static bool CanTip(bool nearOffice, bool onFoot, long myBountyCents, long targetBountyCents,
                                  long now, long lastTipMs, bool tipPending) =>
            nearOffice && onFoot && myBountyCents <= 0 && targetBountyCents > 0 && !tipPending
            && (lastTipMs == NeverMs || now - lastTipMs >= PerTargetMs);

        public static long PayCents(long targetBountyCents) => targetBountyCents * 25 / 100;
    }
}
