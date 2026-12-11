// A scenario blocking area's handle goes back to the game as the same 32 bits it came out as: `(ulong)int` sign-extends
// a negative handle, and REMOVE_SCENARIO_BLOCKING_AREA on that crashed the game (11 Dec).
namespace RDR2Coop.Net
{
    public static class ScenarioBlock
    {
        public static ulong ToNative(int handle) => (ulong)(uint)handle;
    }
}
