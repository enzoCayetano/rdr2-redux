// A scenario blocking area's handle goes back to the game as the same 32 bits it came out as (the guest reload crash,
// 11 Dec: `(ulong)int` sign-extends a negative handle to 0xFFFFFFFF........, and REMOVE_SCENARIO_BLOCKING_AREA crashed).
using RDR2Coop.Net;

static class ScenarioBlockTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(ScenarioBlock.ToNative(5) == 5UL, "scenario block: a small handle stays as it is");
        check(ScenarioBlock.ToNative(-2) == 0xFFFFFFFEUL, "scenario block: a negative handle is not sign-extended");
        check(ScenarioBlock.ToNative(int.MinValue) == 0x80000000UL, "scenario block: the top bit stays in the low 32 bits");
        check(ScenarioBlock.ToNative(0) == 0UL, "scenario block: none is none");
    }
}
