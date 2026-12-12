// Tests for host/hooks.h, the hook manager: pattern parse and scan, game-build check, resolving a hook
// spec to an address, installing through MinHook, and the log lines. Runs offline in this process.
#include <windows.h>
#include <cstdio>
#include <cstring>
#include <string>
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
    m[10] = 0xA1; m[11] = 0xB2; m[12] = 0xC3; m[13] = 0xD4;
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

int main()
{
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
