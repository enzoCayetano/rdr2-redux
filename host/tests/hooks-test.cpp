// Tests for host/hooks.h, the hook manager: pattern parse and scan, game-build check, resolving a hook
// spec to an address, installing through MinHook, and the log lines. Runs offline in this process.
#include <windows.h>
#include <cstdio>
#include <cstddef>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>
#include "../hooks.h"

static int g_failed = 0;
#define CHECK(cond) do { if (!(cond)) { std::printf("hooks test FAILED line %d: %s\n", __LINE__, #cond); g_failed++; } } while (0)

// Big enough that MinHook's 5-byte jump fits; noinline so calls go through it. Same shape as minhook-smoke.
__attribute__((noinline)) int Target(int x)
{
    volatile int acc = 0;
    for (int i = 0; i < x; i++) acc = acc + i;
    return acc + x;
}
int (*g_original)(int) = nullptr;
int Detour(int x) { return g_original(x) * 10; }

static void TestParse()
{
    hooks::Pattern p;
    CHECK(hooks::ParsePattern("48 8B ? ? 0f aB", p));
    CHECK(p.n == 6);
    CHECK(p.b[0] == 0x48 && p.b[1] == 0x8B && p.any[2] && p.any[3] && p.b[4] == 0x0F && p.b[5] == 0xAB);
    CHECK(!p.any[0] && !p.any[5]);

    std::string s64, s65;
    for (int i = 0; i < 64; i++) s64 += "90 ";
    s65 = s64 + "90";
    CHECK(hooks::ParsePattern(s64.c_str(), p) && p.n == 64);
    CHECK(!hooks::ParsePattern(s65.c_str(), p));
    CHECK(!hooks::ParsePattern("", p));
    CHECK(!hooks::ParsePattern("48 ZZ", p));
    CHECK(!hooks::ParsePattern("48 8", p));
    CHECK(!hooks::ParsePattern(nullptr, p));
}

static void TestScan()
{
    uint8_t buf[64] = {};
    buf[10] = 0xAA; buf[11] = 0xBB; buf[12] = 0xCC;
    hooks::Pattern p;
    hooks::ParsePattern("AA BB ? ", p);
    const uint8_t* out[4] = {};
    CHECK(hooks::Scan(buf, sizeof buf, p, out, 4) == 1 && out[0] == buf + 10);

    hooks::ParsePattern("DD EE", p);
    CHECK(hooks::Scan(buf, sizeof buf, p, out, 4) == 0);

    buf[40] = 0xAA; buf[41] = 0xBB; buf[42] = 0x01;
    hooks::ParsePattern("AA BB ?", p);
    int n = hooks::Scan(buf, sizeof buf, p, out, 4);
    CHECK(n == 2 && out[0] == buf + 10 && out[1] == buf + 40);

    CHECK(hooks::Scan(buf, sizeof buf, p, out, 1) == 1);   // stops at max
    buf[62] = 0xAA; buf[63] = 0xBB;                        // a match that would run past the end is not one
    hooks::ParsePattern("AA BB CC", p);
    CHECK(hooks::Scan(buf + 61, 3, p, out, 4) == 0);
}

static void TestBuild()
{
    const char* const supported[] = { "1.0.1491.50", "1.0.1491.51" };
    CHECK(hooks::BuildSupported("1.0.1491.50", supported, 2));
    CHECK(hooks::BuildSupported("1.0.1491.51", supported, 2));
    CHECK(!hooks::BuildSupported("1.0.1491.49", supported, 2));
    CHECK(!hooks::BuildSupported("1.0.1491.5", supported, 2));
    CHECK(!hooks::BuildSupported("", supported, 2));
    CHECK(!hooks::BuildSupported(nullptr, supported, 2));
    CHECK(!hooks::BuildSupported("1.0.1491.50", supported, 0));
}

static void TestResolveBuffer()
{
    uint8_t buf[128] = {};
    buf[20] = 0x11; buf[21] = 0x22; buf[22] = 0x33; buf[23] = 0x44;
    hooks::Spec one = { "one", "11 22 33 44", 0, nullptr, nullptr };
    hooks::Result r = hooks::ResolveIn(one, true, buf, sizeof buf);
    CHECK(r.status == hooks::Status::Installed || r.status == hooks::Status::NotTried);   // resolved, not yet installed
    CHECK(r.address == buf + 20);

    hooks::Spec shifted = { "shifted", "11 22 33 44", -4, nullptr, nullptr };
    CHECK(hooks::ResolveIn(shifted, true, buf, sizeof buf).address == buf + 16);

    hooks::Spec missing = { "missing", "55 66 77", 0, nullptr, nullptr };
    r = hooks::ResolveIn(missing, true, buf, sizeof buf);
    CHECK(r.status == hooks::Status::PatternMissing && r.address == nullptr);

    buf[90] = 0x11; buf[91] = 0x22; buf[92] = 0x33; buf[93] = 0x44;
    r = hooks::ResolveIn(one, true, buf, sizeof buf);
    CHECK(r.status == hooks::Status::PatternAmbiguous && r.address == nullptr);

    r = hooks::ResolveIn(one, false, buf, sizeof buf);   // unsupported build: no scan, nothing to patch
    CHECK(r.status == hooks::Status::BuildMismatch && r.address == nullptr);

    hooks::Spec bad = { "bad", "11 ZZ", 0, nullptr, nullptr };
    CHECK(hooks::ResolveIn(bad, true, buf, sizeof buf).status == hooks::Status::PatternMissing);
}

static void TestInstall()
{
    int (*volatile call)(int) = Target;
    const int plain = call(4);

    char pat[16 * 3 + 1] = {};
    for (int i = 0; i < 16; i++) std::snprintf(pat + i * 3, 4, "%02X ", ((const uint8_t*)&Target)[i]);

    HMODULE self = GetModuleHandleW(nullptr);
    hooks::Spec specs[2] = {
        { "target", pat, 0, (void*)&Detour, (void**)&g_original },
        { "ghost", "DE AD BE EF 01 23 45 67 89 AB CD EF FE DC BA 98", 0, (void*)&Detour, (void**)&g_original },
    };
    hooks::Result res[2];
    int n = hooks::Install(specs, 2, true, self, res);
    CHECK(n == 1);
    CHECK(res[0].status == hooks::Status::Installed && res[0].address == (uint8_t*)&Target);
    CHECK(res[1].status == hooks::Status::PatternMissing && res[1].address == nullptr);
    CHECK(call(4) == plain * 10);

    std::string line0 = hooks::StatusLine(specs[0], res[0], (const uint8_t*)self);
    CHECK(line0.rfind("hook target: installed at RDR2.exe+0x", 0) == 0);
    CHECK(hooks::StatusLine(specs[1], res[1], (const uint8_t*)self) == "hook ghost: off (pattern not found)");
    CHECK(hooks::SummaryLine(res, 2) == "hooks: 1 of 2 installed");

    hooks::Uninstall();
    CHECK(call(4) == plain);

    // An unsupported build installs nothing, and leaves the function alone.
    hooks::Result res2[2];
    CHECK(hooks::Install(specs, 2, false, self, res2) == 0);
    CHECK(res2[0].status == hooks::Status::BuildMismatch && res2[1].status == hooks::Status::BuildMismatch);
    CHECK(call(4) == plain);
    CHECK(hooks::StatusLine(specs[0], res2[0], (const uint8_t*)self) == "hook target: off (game build not supported)");
    hooks::Uninstall();

    // No hooks at all (the loader ships with an empty list): nothing happens, nothing to undo.
    CHECK(hooks::Install(nullptr, 0, true, self, nullptr) == 0);
    CHECK(hooks::SummaryLine(nullptr, 0) == "hooks: 0 of 0 installed");
    hooks::Uninstall();
}

// Memory the way the game's module looks to the scanner: adjacent regions with different protections.
static void TestScanMemory()
{
    const size_t page = 4096;
    uint8_t* m = (uint8_t*)VirtualAlloc(nullptr, page * 4, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    CHECK(m != nullptr);
    if (!m) return;
    hooks::Pattern p;
    hooks::ParsePattern("A1 B2 C3 D4", p);
    const uint8_t* out[4] = {};
    DWORD old;

    // A match across the boundary of two readable regions is found (and is the only one).
    m[page - 2] = 0xA1; m[page - 1] = 0xB2; m[page] = 0xC3; m[page + 1] = 0xD4;
    VirtualProtect(m, page, PAGE_READONLY, &old);                 // page 0 read-only, page 1 read-write: two regions
    bool incomplete = true;
    CHECK(hooks::ScanMemory(m, page * 2, p, out, 4, &incomplete) == 1 && out[0] == m + page - 2);
    CHECK(!incomplete);

    // The same bytes elsewhere make it two: a unique-looking pattern is not unique when a region hides one.
    VirtualProtect(m, page, PAGE_READWRITE, &old);
    m[10] = 0xA1; m[11] = 0xB2; m[12] = 0xC3; m[13] = 0xD4;
    VirtualProtect(m, page, PAGE_READONLY, &old);
    CHECK(hooks::ScanMemory(m, page * 2, p, out, 4, &incomplete) == 2);

    // An unreadable page is reported, never silently skipped.
    VirtualProtect(m + page * 2, page, PAGE_NOACCESS, &old);
    incomplete = false;
    hooks::ScanMemory(m, page * 4, p, out, 4, &incomplete);
    CHECK(incomplete);

    // A guard page is not touched and does not crash the scan.
    VirtualProtect(m + page * 3, page, PAGE_READWRITE | PAGE_GUARD, &old);
    incomplete = false;
    hooks::ScanMemory(m, page * 4, p, out, 4, &incomplete);
    CHECK(incomplete);

    // Memory that is not there at all is reported too.
    incomplete = false;
    CHECK(hooks::ScanMemory(m + page * 4, page, p, out, 4, &incomplete) == 0);
    CHECK(incomplete);

    VirtualFree(m, 0, MEM_RELEASE);
}

// An unsupported build installs nothing, and MinHook is never started for it.
static void TestNoInitWhenBuildUnsupported()
{
    hooks::Spec spec = { "x", "90 90 90 90", 0, (void*)&Detour, (void**)&g_original };
    hooks::Result res[1];
    HMODULE self = GetModuleHandleW(nullptr);
    hooks::Uninstall();
    CHECK(hooks::Install(&spec, 1, false, self, res) == 0);
    CHECK(res[0].status == hooks::Status::BuildMismatch);
    CHECK(MH_Initialize() == MH_OK);   // it was not initialized by Install
    CHECK(MH_Uninitialize() == MH_OK);
    hooks::Uninstall();                // nothing installed: harmless
}

static void TestLines()
{
    CHECK(hooks::BuildLine("1.0.1491.50", true) == "hooks: game build 1.0.1491.50 (supported)");
    CHECK(hooks::BuildLine("1.0.1491.99", false) == "hooks: game build 1.0.1491.99 (not supported: all hooks off)");
    CHECK(hooks::BuildLine("", false) == "hooks: game build unknown (not supported: all hooks off)");
    CHECK(std::string(hooks::StatusText(hooks::Status::PatternAmbiguous)) == "pattern matches more than once");
    CHECK(std::string(hooks::StatusText(hooks::Status::HookFailed)) == "MinHook failed");
    CHECK(std::string(hooks::StatusText(hooks::Status::ScanIncomplete)) == "module not fully readable");
}

// ---- the damage-event hook (host/hooks.h): what it records, in what order, and how the queue behaves ----

static uint8_t* AllocPage(DWORD protect = PAGE_READWRITE)
{
    return (uint8_t*)VirtualAlloc(nullptr, 4096, MEM_RESERVE | MEM_COMMIT, protect);
}

// Fake game memory laid out the way the live probe found it. a1: the hit descriptor (+0x08 source pointer,
// +0x18 input damage, +0x1C weapon, +0x20 second hash). a4: the hit result (+0x09 flag, +0x10 final damage).
struct FakeHit
{
    uint8_t* a1; uint8_t* victim; uint8_t* attacker; uint8_t* a4;
};

static FakeHit MakeFakeHit(float inDamage, uint32_t weapon, uint32_t hash2)
{
    FakeHit h = { AllocPage(), AllocPage(), AllocPage(), AllocPage() };
    *(uint64_t*)(h.a1 + 0x08) = (uint64_t)(uintptr_t)h.attacker;
    *(float*)(h.a1 + 0x18) = inDamage;
    *(uint32_t*)(h.a1 + 0x1C) = weapon;
    *(uint32_t*)(h.a1 + 0x20) = hash2;
    h.victim[0x30] = 4;
    h.attacker[0x30] = 4;
    DWORD old;
    VirtualProtect(h.a1, 4096, PAGE_READONLY, &old);        // the hook only reads these: a stray write faults
    VirtualProtect(h.victim, 4096, PAGE_READONLY, &old);
    VirtualProtect(h.attacker, 4096, PAGE_READONLY, &old);
    return h;
}

static void FreeFakeHit(const FakeHit& h)
{
    VirtualFree(h.a1, 0, MEM_RELEASE); VirtualFree(h.victim, 0, MEM_RELEASE);
    VirtualFree(h.attacker, 0, MEM_RELEASE); VirtualFree(h.a4, 0, MEM_RELEASE);
}

static void* g_seen[6];
static uint32_t g_seen7;
static int g_origCalls;
static bool g_origRan;
static float g_origFinal;

static void FakeOriginal(void* a1, void* a2, void* a3, void* a4, void* a5, void* a6, uint32_t a7)
{
    g_seen[0] = a1; g_seen[1] = a2; g_seen[2] = a3; g_seen[3] = a4; g_seen[4] = a5; g_seen[5] = a6; g_seen7 = a7;
    *(float*)((uint8_t*)a4 + 0x10) = g_origFinal;
    *((uint8_t*)a4 + 0x09) = 1;
    g_origCalls++;
    g_origRan = true;
}

// Records whether the original had already run at the moment of each read.
static const uint8_t* g_a1Page; static const uint8_t* g_a4Page;
static int g_readsA1BeforeOrig, g_readsA1AfterOrig, g_readsA4BeforeOrig, g_readsA4AfterOrig;
static bool OrderedRead(const void* from, void* to, size_t n)
{
    const uint8_t* f = (const uint8_t*)from;
    if (f >= g_a1Page && f < g_a1Page + 4096) { if (g_origRan) g_readsA1AfterOrig++; else g_readsA1BeforeOrig++; }
    if (f >= g_a4Page && f < g_a4Page + 4096) { if (g_origRan) g_readsA4AfterOrig++; else g_readsA4BeforeOrig++; }
    return hooks::GuardedRead(from, to, n);
}

static void TestDamageHookRecordsAndPassesThrough()
{
    FakeHit h = MakeFakeHit(26.195f, 0x169F59F7u, 0xC50B6FE0u);
    hooks::DamageQueue q;
    g_origCalls = 0; g_origRan = false; g_origFinal = 25.5f;
    void* a5 = (void*)0x1111; void* a6 = (void*)0x2222;
    hooks::RunDamageHook(q, hooks::GuardedRead, FakeOriginal, h.a1, h.victim, h.attacker, h.a4, a5, a6, 0xABCD1234u);

    CHECK(g_origCalls == 1);                                   // the game's own function ran, once
    CHECK(g_seen[0] == h.a1 && g_seen[1] == h.victim && g_seen[2] == h.attacker && g_seen[3] == h.a4);
    CHECK(g_seen[4] == a5 && g_seen[5] == a6 && g_seen7 == 0xABCD1234u);   // all seven arguments untouched

    hooks::DamageEvent ev[4] = {};
    CHECK(q.Drain(ev, 4) == 1);
    CHECK(ev[0].victim == (uint64_t)(uintptr_t)h.victim);
    CHECK(ev[0].attacker == (uint64_t)(uintptr_t)h.attacker);
    CHECK(ev[0].source == (uint64_t)(uintptr_t)h.attacker);
    CHECK(ev[0].weapon == 0x169F59F7u && ev[0].hash2 == 0xC50B6FE0u);
    CHECK(ev[0].inputDamage == 26.195f && ev[0].finalDamage == 25.5f);
    CHECK(ev[0].flag9 == 1);
    CHECK(ev[0].timeMs != 0);
    CHECK(q.Drain(ev, 4) == 0);                                // drained means gone
    CHECK(q.Dropped() == 0);
    FreeFakeHit(h);
}

static void TestDamageHookReadsInputsBeforeTheOriginal()
{
    FakeHit h = MakeFakeHit(10.0f, 0x63F46DE6u, 1u);
    hooks::DamageQueue q;
    g_origCalls = 0; g_origRan = false; g_origFinal = 9.0f;
    g_a1Page = h.a1; g_a4Page = h.a4;
    g_readsA1BeforeOrig = g_readsA1AfterOrig = g_readsA4BeforeOrig = g_readsA4AfterOrig = 0;
    hooks::RunDamageHook(q, OrderedRead, FakeOriginal, h.a1, h.victim, h.attacker, h.a4, nullptr, nullptr, 0);
    CHECK(g_readsA1BeforeOrig >= 1 && g_readsA1AfterOrig == 0);   // the original can kill and free the victim: inputs first
    CHECK(g_readsA4AfterOrig >= 1);                               // the result only exists after it ran
    hooks::DamageEvent ev[2] = {};
    CHECK(q.Drain(ev, 2) == 1 && ev[0].finalDamage == 9.0f);
    FreeFakeHit(h);
}

static void TestDamageHookSurvivesUnreadableMemory()
{
    FakeHit h = MakeFakeHit(5.0f, 7u, 8u);
    uint8_t* freed = AllocPage();
    VirtualFree(freed, 0, MEM_RELEASE);                         // a pointer into memory that is gone
    hooks::DamageQueue q;
    g_origCalls = 0; g_origRan = false; g_origFinal = 4.0f;
    hooks::RunDamageHook(q, hooks::GuardedRead, FakeOriginal, freed, h.victim, nullptr, h.a4, nullptr, nullptr, 0);
    CHECK(g_origCalls == 1);                                    // the game's function still runs
    hooks::DamageEvent ev[2] = {};
    CHECK(q.Drain(ev, 2) == 1);
    CHECK(ev[0].weapon == 0 && ev[0].inputDamage == 0.0f && ev[0].source == 0 && ev[0].attacker == 0);
    CHECK(ev[0].finalDamage == 4.0f);                           // the readable part is still recorded
    uint8_t out[4];
    CHECK(!hooks::GuardedRead(freed, out, 4));                  // the real reader reports it instead of faulting
    CHECK(!hooks::GuardedRead(nullptr, out, 4));
    CHECK(hooks::GuardedRead(h.victim, out, 4));
    FreeFakeHit(h);
}

static hooks::DamageEvent MakeEvent(uint64_t n)
{
    hooks::DamageEvent e = {};
    e.victim = n * 3 + 1; e.attacker = n * 5 + 2; e.source = n * 7 + 3;
    e.weapon = (uint32_t)n; e.hash2 = (uint32_t)(n * 11);
    e.inputDamage = (float)n; e.finalDamage = (float)(n + 1);
    e.flag9 = (uint8_t)(n & 0xFF); e.timeMs = n * 13 + 7;
    return e;
}

static bool ValidEvent(const hooks::DamageEvent& e)             // every field derives from one number: a torn record fails
{
    uint64_t n = e.weapon;
    hooks::DamageEvent want = MakeEvent(n);
    return e.victim == want.victim && e.attacker == want.attacker && e.source == want.source && e.hash2 == want.hash2
        && e.inputDamage == want.inputDamage && e.finalDamage == want.finalDamage && e.flag9 == want.flag9 && e.timeMs == want.timeMs;
}

// The mod reads these records out of the loader's memory (src/Net/DamageEvents.cs DamageRecord): same layout.
static void TestDamageEventLayout()
{
    CHECK(sizeof(hooks::DamageEvent) == 56);
    CHECK(offsetof(hooks::DamageEvent, victim) == 0 && offsetof(hooks::DamageEvent, attacker) == 8 && offsetof(hooks::DamageEvent, source) == 16);
    CHECK(offsetof(hooks::DamageEvent, weapon) == 24 && offsetof(hooks::DamageEvent, hash2) == 28);
    CHECK(offsetof(hooks::DamageEvent, inputDamage) == 32 && offsetof(hooks::DamageEvent, finalDamage) == 36);
    CHECK(offsetof(hooks::DamageEvent, flag9) == 40 && offsetof(hooks::DamageEvent, timeMs) == 48);
}
static void TestDamageQueueOverflowAndOrder()
{
    hooks::DamageQueue q;
    for (uint64_t n = 0; n < 300; n++) q.Push(MakeEvent(n));
    std::vector<hooks::DamageEvent> ev(300);
    int got = q.Drain(ev.data(), 300);
    CHECK(got == 256);                                          // the last 256 are kept
    CHECK(q.Dropped() == 44);                                   // the 44 overwritten ones are counted
    bool ordered = true;
    for (int i = 0; i < got; i++) ordered = ordered && ValidEvent(ev[i]) && ev[i].weapon == (uint32_t)(44 + i);
    CHECK(ordered);                                             // oldest first

    q.Push(MakeEvent(1000)); q.Push(MakeEvent(1001)); q.Push(MakeEvent(1002));
    CHECK(q.Drain(ev.data(), 2) == 2 && ev[0].weapon == 1000 && ev[1].weapon == 1001);   // max respected
    CHECK(q.Drain(ev.data(), 2) == 1 && ev[0].weapon == 1002);                          // the rest stays queued
    CHECK(q.Dropped() == 44);
}

struct WriterArgs { hooks::DamageQueue* q; uint64_t base; };
static DWORD WINAPI WriterThread(LPVOID p)
{
    WriterArgs* a = (WriterArgs*)p;
    for (uint64_t i = 0; i < 5000; i++) a->q->Push(MakeEvent(a->base + i));
    return 0;
}

static void TestDamageQueueManyWriters()
{
    hooks::DamageQueue q;
    WriterArgs args[4] = { { &q, 0 }, { &q, 100000 }, { &q, 200000 }, { &q, 300000 } };
    HANDLE th[4];
    for (int i = 0; i < 4; i++) th[i] = CreateThread(nullptr, 0, WriterThread, &args[i], 0, nullptr);
    uint64_t drained = 0; bool allValid = true;
    std::vector<hooks::DamageEvent> ev(64);
    for (;;)
    {
        int got = q.Drain(ev.data(), 64);
        for (int i = 0; i < got; i++) allValid = allValid && ValidEvent(ev[i]);
        drained += (uint64_t)got;
        if (WaitForMultipleObjects(4, th, TRUE, 0) == WAIT_OBJECT_0) break;
        if (got == 0) Sleep(0);
    }
    for (int i = 0; i < 4; i++) CloseHandle(th[i]);
    for (;;)
    {
        int got = q.Drain(ev.data(), 64);
        if (got == 0) break;
        for (int i = 0; i < got; i++) allValid = allValid && ValidEvent(ev[i]);
        drained += (uint64_t)got;
    }
    CHECK(allValid);                                            // no torn record was handed out
    CHECK(drained + q.Dropped() == 20000);                      // every record was either read or counted as dropped
}

static void TestDamageHookCost()
{
    FakeHit h = MakeFakeHit(1.0f, 1u, 2u);
    hooks::DamageQueue q;
    g_origFinal = 1.0f;
    LARGE_INTEGER f, a, b;
    QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&a);
    const int calls = 20000;
    for (int i = 0; i < calls; i++)
        hooks::RunDamageHook(q, hooks::GuardedRead, FakeOriginal, h.a1, h.victim, h.attacker, h.a4, nullptr, nullptr, 0);
    QueryPerformanceCounter(&b);
    double us = (double)(b.QuadPart - a.QuadPart) * 1e6 / (double)f.QuadPart / calls;
    if (us >= 20.0) std::printf("hooks test: damage hook took %.2f us per call\n", us);
    CHECK(us < 20.0);
    FreeFakeHit(h);
}
// The manifest entry for the bullet-damage function: the pattern has the shape the spec fixes, and, when the
// decrypted module dump is at hand (RDR2_DUMP=<path to RDR2.bin>), it matches exactly once, at its RVA.
static void TestPedBulletDamageManifest()
{
    hooks::Pattern p;
    CHECK(hooks::ParsePattern(hooks::manifest::kPedBulletDamagePattern, p));
    CHECK(p.n == 48);
    bool anyWildcard = false;
    for (int i = 0; i < p.n; i++) anyWildcard = anyWildcard || p.any[i];
    CHECK(!anyWildcard);
    CHECK(p.b[0] == 0x48 && p.b[1] == 0x8B && p.b[2] == 0xC4);
    CHECK(hooks::manifest::kPedBulletDamageRva == 0x29E2B0);

    const char* path = std::getenv("RDR2_DUMP");
    if (!path || !*path)
    {
        std::printf("hooks test: RDR2_DUMP not set, dump match check skipped\n");
        return;
    }
    FILE* f = std::fopen(path, "rb");
    CHECK(f != nullptr);
    if (!f) return;
    std::fseek(f, 0, SEEK_END);
    long size = std::ftell(f);
    std::fseek(f, 0, SEEK_SET);
    std::string dump((size_t)(size > 0 ? size : 0), '\0');
    CHECK(size > 0 && std::fread(&dump[0], 1, dump.size(), f) == dump.size());
    std::fclose(f);
    const uint8_t* out[4] = {};
    const uint8_t* base = (const uint8_t*)dump.data();
    int n = hooks::Scan(base, dump.size(), p, out, 4);
    CHECK(n == 1);
    CHECK(n == 1 && out[0] - base == hooks::manifest::kPedBulletDamageRva);
}

// ---- the population ped factory hook (spawn probe) ----

static int g_spawnCalls;
static void* g_spawnSeen[21];
static void* g_spawnResult = (void*)0xADA3AEA40;
static void* FakeFactory(void* a1, void* a2, void* a3, void* a4, void* a5, void* a6, void* a7, void* a8, void* a9, void* a10,
                         void* a11, void* a12, void* a13, void* a14, void* a15, void* a16, void* a17, void* a18, void* a19, void* a20, void* a21)
{
    g_spawnCalls++;
    void* in[21] = { a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18, a19, a20, a21 };
    for (int i = 0; i < 21; i++) g_spawnSeen[i] = in[i];
    return g_spawnResult;
}

static void TestSpawnHookRecordsAndPassesThrough()
{
    uint8_t* page = AllocPage();
    float pos[4] = { 338.2f, 1090.45f, 186.37f, 0.0f };
    std::memcpy(page, pos, sizeof pos);

    void* args[21];
    for (int i = 0; i < 21; i++) args[i] = (void*)(uintptr_t)(0xFFFF000000000001ull + (uint64_t)i);   // high bits set: nothing may truncate
    args[0] = (void*)(uintptr_t)0x7FF700000004ull;   // kind 4 sits in the low 16 bits
    args[3] = (void*)(uintptr_t)419;                 // r9d
    args[4] = page;                                  // the position pointer

    hooks::SpawnQueue q;
    g_spawnCalls = 0;
    void* r = hooks::RunSpawnHook(q, hooks::GuardedRead, FakeFactory, 0xBF2BC3, args);

    CHECK(r == g_spawnResult);                       // the result goes back untouched
    CHECK(g_spawnCalls == 1);
    bool same = true;
    for (int i = 0; i < 21; i++) same = same && g_spawnSeen[i] == args[i];
    CHECK(same);                                     // all 21 arguments arrive intact

    hooks::SpawnEvent ev[4] = {};
    CHECK(q.Drain(ev, 4) == 1);
    CHECK(ev[0].kind == 4 && ev[0].model == 419);
    CHECK(ev[0].x == 338.2f && ev[0].y == 1090.45f && ev[0].z == 186.37f);
    CHECK(ev[0].callerRva == 0xBF2BC3);
    CHECK(ev[0].resultPtr == (uint64_t)(uintptr_t)g_spawnResult);
    CHECK(ev[0].timeMs != 0);
    CHECK(q.Drain(ev, 4) == 0);
    VirtualFree(page, 0, MEM_RELEASE);
}

static void TestSpawnHookSurvivesUnreadablePosition()
{
    uint8_t* freed = AllocPage();
    VirtualFree(freed, 0, MEM_RELEASE);
    void* args[21] = {};
    args[0] = (void*)(uintptr_t)3;
    args[4] = freed;
    hooks::SpawnQueue q;
    g_spawnCalls = 0;
    void* r = hooks::RunSpawnHook(q, hooks::GuardedRead, FakeFactory, 0xC42166, args);
    CHECK(r == g_spawnResult && g_spawnCalls == 1);  // the game's function still runs
    hooks::SpawnEvent ev[2] = {};
    CHECK(q.Drain(ev, 2) == 1);
    CHECK(ev[0].x != ev[0].x && ev[0].y != ev[0].y && ev[0].z != ev[0].z);   // NaN: no position
    CHECK(ev[0].kind == 3);
}

static void TestSpawnEventLayout()
{
    // src/Net/SpawnHooks.cs SpawnRecord reads these bytes.
    CHECK(sizeof(hooks::SpawnEvent) == 48);
    CHECK(offsetof(hooks::SpawnEvent, resultPtr) == 0);
    CHECK(offsetof(hooks::SpawnEvent, callerRva) == 8);
    CHECK(offsetof(hooks::SpawnEvent, x) == 16);
    CHECK(offsetof(hooks::SpawnEvent, y) == 20);
    CHECK(offsetof(hooks::SpawnEvent, z) == 24);
    CHECK(offsetof(hooks::SpawnEvent, kind) == 28);
    CHECK(offsetof(hooks::SpawnEvent, model) == 32);
    CHECK(offsetof(hooks::SpawnEvent, flags) == 36);
    CHECK(offsetof(hooks::SpawnEvent, timeMs) == 40);
}

// The pattern for the population ped factory: 24 bytes, no wildcards, and, with the decrypted dump at hand, one match at its RVA.
static void TestPedFactoryManifest()
{
    hooks::Pattern p;
    CHECK(hooks::ParsePattern(hooks::manifest::kPedFactoryPattern, p));
    CHECK(p.n == 24);
    bool anyWildcard = false;
    for (int i = 0; i < p.n; i++) anyWildcard = anyWildcard || p.any[i];
    CHECK(!anyWildcard);
    CHECK(p.b[0] == 0x48 && p.b[1] == 0x8B && p.b[2] == 0xC4);
    CHECK(hooks::manifest::kPedFactoryRva == 0xBF23D4);

    const char* path = std::getenv("RDR2_DUMP");
    if (!path || !*path)
    {
        std::printf("hooks test: RDR2_DUMP not set, ped factory dump match check skipped\n");
        return;
    }
    FILE* f = std::fopen(path, "rb");
    CHECK(f != nullptr);
    if (!f) return;
    std::fseek(f, 0, SEEK_END);
    long size = std::ftell(f);
    std::fseek(f, 0, SEEK_SET);
    std::string dump((size_t)(size > 0 ? size : 0), '\0');
    CHECK(size > 0 && std::fread(&dump[0], 1, dump.size(), f) == dump.size());
    std::fclose(f);
    const uint8_t* out[4] = {};
    const uint8_t* base = (const uint8_t*)dump.data();
    int n = hooks::Scan(base, dump.size(), p, out, 4);
    CHECK(n == 1);
    CHECK(n == 1 && out[0] - base == hooks::manifest::kPedFactoryRva);
}

// ---- the spawn block (spawn probe, phase C) ----

static void TestSpawnPathBits()
{
    CHECK(hooks::SpawnPathBit(0xBF2BC3) == 1);      // in_car
    CHECK(hooks::SpawnPathBit(0xC42166) == 2);      // ambient
    CHECK(hooks::SpawnPathBit(0xC16F28) == 4);      // scheduled
    CHECK(hooks::SpawnPathBit(0x1DAE04A) == 8);     // scenario
    CHECK(hooks::SpawnPathBit(0x1DADF79) == 8);
    CHECK(hooks::SpawnPathBit(0x123456) == 16);     // anything else
    CHECK(hooks::SpawnPathBit(0) == 16);
}

struct BlockRun { void* result; int origCalls; hooks::SpawnEvent ev; int drained; };

// One factory call at (x,y,z) through a hook that has `block`, with the caller `rva`.
static BlockRun RunBlocked(hooks::SpawnBlocks* block, uint64_t rva, float x, float y, float z)
{
    uint8_t* page = AllocPage();
    float pos[4] = { x, y, z, 0.0f };
    std::memcpy(page, pos, sizeof pos);
    void* args[21] = {};
    args[0] = (void*)(uintptr_t)3;
    args[3] = (void*)(uintptr_t)419;
    args[4] = page;
    hooks::SpawnQueue q;
    g_spawnCalls = 0;
    BlockRun r = {};
    r.result = hooks::RunSpawnHook(q, hooks::GuardedRead, FakeFactory, rva, args, block);
    r.origCalls = g_spawnCalls;
    r.drained = q.Drain(&r.ev, 1);
    VirtualFree(page, 0, MEM_RELEASE);
    return r;
}

static void TestSpawnBlockRefusesInsideTheBox()
{
    hooks::SpawnBlocks block;
    block.Set(0, 100.0f, 200.0f, 50.0f, 30.0f, 14, 300, GetTickCount64());

    BlockRun in = RunBlocked(&block, 0xC42166, 110.0f, 210.0f, 50.0f);      // ambient, ~14 m from the centre
    CHECK(in.result == nullptr && in.origCalls == 0);                       // refused: the game's function never ran
    CHECK(in.drained == 1 && (in.ev.flags & 1) == 1 && in.ev.resultPtr == 0);
    CHECK(in.ev.x == 110.0f && in.ev.callerRva == 0xC42166);                // still logged, with where it would have been
    CHECK(block.Refused(0) == 1);

    BlockRun out = RunBlocked(&block, 0xC42166, 400.0f, 200.0f, 50.0f);     // 300 m away
    CHECK(out.result == g_spawnResult && out.origCalls == 1 && (out.ev.flags & 1) == 0);
    CHECK(block.Refused(0) == 1);

    BlockRun edge = RunBlocked(&block, 0x1DAE04A, 100.0f, 200.0f, 80.0f);  // exactly on the radius: inside
    CHECK(edge.result == nullptr && block.Refused(0) == 2);
    BlockRun just = RunBlocked(&block, 0x1DAE04A, 100.0f, 200.0f, 80.1f);  // just past it: outside
    CHECK(just.result == g_spawnResult);
}

static void TestSpawnBlockMaskAndOffSwitches()
{
    hooks::SpawnBlocks block;
    block.Set(0, 0.0f, 0.0f, 0.0f, 100.0f, 14, 300, GetTickCount64());        // ambient, scheduled, scenario; not in_car

    BlockRun inCar = RunBlocked(&block, 0xBF2BC3, 1.0f, 1.0f, 1.0f);
    CHECK(inCar.result == g_spawnResult && inCar.origCalls == 1 && block.Refused(0) == 0);   // masked out: passes
    BlockRun other = RunBlocked(&block, 0x123456, 1.0f, 1.0f, 1.0f);
    CHECK(other.result == g_spawnResult);                                   // "other" is bit 16, not in 14

    block.Set(0, 0.0f, 0.0f, 0.0f, 100.0f, 31, 300, GetTickCount64());        // every path
    CHECK(RunBlocked(&block, 0xBF2BC3, 1.0f, 1.0f, 1.0f).result == nullptr);
    CHECK(RunBlocked(&block, 0x123456, 1.0f, 1.0f, 1.0f).result == nullptr);

    block.Set(0, 0.0f, 0.0f, 0.0f, 0.0f, 31, 300, GetTickCount64());          // radius 0: off
    CHECK(RunBlocked(&block, 0xC42166, 0.0f, 0.0f, 0.0f).result == g_spawnResult);
    block.Set(0, 0.0f, 0.0f, 0.0f, 100.0f, 31, 0, GetTickCount64());          // zero seconds: off
    CHECK(RunBlocked(&block, 0xC42166, 0.0f, 0.0f, 0.0f).result == g_spawnResult);
    block.Set(0, 0.0f, 0.0f, 0.0f, 100.0f, 0, 300, GetTickCount64());         // empty mask: nothing refused
    CHECK(RunBlocked(&block, 0xC42166, 0.0f, 0.0f, 0.0f).result == g_spawnResult);
}

static void TestSpawnBlockExpiresAndSparesUnreadablePositions()
{
    hooks::SpawnBlocks block;
    block.Set(0, 0.0f, 0.0f, 0.0f, 100.0f, 31, 1, GetTickCount64() - 10000);  // set 10 s ago for 1 s: over
    CHECK(RunBlocked(&block, 0xC42166, 0.0f, 0.0f, 0.0f).result == g_spawnResult);

    block.Set(0, 0.0f, 0.0f, 0.0f, 100.0f, 31, 300, GetTickCount64());
    uint8_t* freed = AllocPage();
    VirtualFree(freed, 0, MEM_RELEASE);
    void* args[21] = {};
    args[0] = (void*)(uintptr_t)3;
    args[4] = freed;
    hooks::SpawnQueue q;
    g_spawnCalls = 0;
    void* r = hooks::RunSpawnHook(q, hooks::GuardedRead, FakeFactory, 0xC42166, args, &block);
    CHECK(r == g_spawnResult && g_spawnCalls == 1);                         // no position: never refused
    CHECK(block.Refused(0) == 0);

    // a null block is Phase B's behaviour exactly
    BlockRun plain = RunBlocked(nullptr, 0xC42166, 0.0f, 0.0f, 0.0f);
    CHECK(plain.result == g_spawnResult && plain.origCalls == 1 && (plain.ev.flags & 1) == 0);
}

static void TestSpawnBoxSlots()
{
    hooks::SpawnBlocks blocks;
    uint64_t now = GetTickCount64();
    CHECK(hooks::SpawnBlocks::kSlots == 9);

    // two boxes in slots 1 and 3, far apart
    blocks.Set(1, 0.0f, 0.0f, 0.0f, 50.0f, 14, 3, now);
    blocks.Set(3, 1000.0f, 0.0f, 0.0f, 50.0f, 2, 3, now);

    BlockRun a = RunBlocked(&blocks, 0xC42166, 10.0f, 0.0f, 0.0f);
    CHECK(a.result == nullptr && a.origCalls == 0);
    CHECK(a.drained == 1 && (a.ev.flags & 1) == 1 && ((a.ev.flags >> 8) & 15) == 1);   // refused by slot 1
    BlockRun b = RunBlocked(&blocks, 0xC42166, 1010.0f, 0.0f, 0.0f);
    CHECK(b.result == nullptr && ((b.ev.flags >> 8) & 15) == 3);                       // refused by slot 3
    BlockRun c = RunBlocked(&blocks, 0x1DAE04A, 1010.0f, 0.0f, 0.0f);                  // scenario: slot 3's mask is ambient only
    CHECK(c.result == g_spawnResult && (c.ev.flags & 1) == 0);
    BlockRun d = RunBlocked(&blocks, 0xC42166, 500.0f, 0.0f, 0.0f);                    // in neither box
    CHECK(d.result == g_spawnResult);
    CHECK(blocks.Refused(1) == 1 && blocks.Refused(3) == 1 && blocks.Refused(2) == 0 && blocks.RefusedTotal() == 2);

    // a slot off or out of range changes nothing
    blocks.Set(1, 0.0f, 0.0f, 0.0f, 0.0f, 14, 3, now);                                 // slot 1 off
    CHECK(RunBlocked(&blocks, 0xC42166, 10.0f, 0.0f, 0.0f).result == g_spawnResult);
    blocks.Set(9, 0.0f, 0.0f, 0.0f, 50.0f, 14, 3, now);                                // out of range: ignored, no crash
    blocks.Set(-1, 0.0f, 0.0f, 0.0f, 50.0f, 14, 3, now);
    CHECK(RunBlocked(&blocks, 0xC42166, 10.0f, 0.0f, 0.0f).result == g_spawnResult);
    CHECK(blocks.Refused(9) == 0 && blocks.Refused(-1) == 0);

    // a box lapses on its own after its seconds
    blocks.Set(2, 0.0f, 0.0f, 0.0f, 50.0f, 14, 3, now - 10000);
    CHECK(RunBlocked(&blocks, 0xC42166, 10.0f, 0.0f, 0.0f).result == g_spawnResult);

    // slot 0 keeps reporting flags bits 8..11 as 0
    blocks.Set(0, 0.0f, 0.0f, 0.0f, 50.0f, 14, 300, GetTickCount64());
    BlockRun z = RunBlocked(&blocks, 0xC42166, 10.0f, 0.0f, 0.0f);
    CHECK(z.result == nullptr && (z.ev.flags & 1) == 1 && ((z.ev.flags >> 8) & 15) == 0);
}

int main()
{
    TestSpawnBoxSlots();
    TestSpawnPathBits();
    TestSpawnBlockRefusesInsideTheBox();
    TestSpawnBlockMaskAndOffSwitches();
    TestSpawnBlockExpiresAndSparesUnreadablePositions();
    TestPedFactoryManifest();
    TestSpawnHookRecordsAndPassesThrough();
    TestSpawnHookSurvivesUnreadablePosition();
    TestSpawnEventLayout();
    TestPedBulletDamageManifest();
    TestDamageHookRecordsAndPassesThrough();
    TestDamageHookReadsInputsBeforeTheOriginal();
    TestDamageHookSurvivesUnreadableMemory();
    TestDamageEventLayout();
    TestDamageQueueOverflowAndOrder();
    TestDamageQueueManyWriters();
    TestDamageHookCost();
    TestParse();
    TestScan();
    TestBuild();
    TestResolveBuffer();
    TestInstall();
    TestScanMemory();
    TestNoInitWhenBuildUnsupported();
    TestLines();
    if (g_failed) { std::printf("hooks test: %d check(s) failed\n", g_failed); return 1; }
    std::printf("hooks test ok\n");
    return 0;
}
