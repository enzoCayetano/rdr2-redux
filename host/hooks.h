// The loader's hook manager: find a function by a byte pattern in the executable sections of the main
// module, patch it through MinHook, and describe the outcome in the log. Header-only so the loader and
// host/tests/hooks-test.cpp build from the same code. Every entry point returns a value instead of
// throwing: a wrong pattern or a busier function must leave the game alone, not take it down.
#pragma once
#include <windows.h>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include "MinHook.h"

namespace hooks
{
    enum class Status
    {
        NotTried,
        Installed,
        BuildMismatch,
        PatternMissing,
        PatternAmbiguous,
        HookFailed,
        ScanIncomplete,
    };

    inline const char* StatusText(Status status)
    {
        switch (status)
        {
        case Status::Installed: return "installed";
        case Status::BuildMismatch: return "game build not supported";
        case Status::PatternMissing: return "pattern not found";
        case Status::PatternAmbiguous: return "pattern matches more than once";
        case Status::HookFailed: return "MinHook failed";
        case Status::ScanIncomplete: return "module not fully readable";
        case Status::NotTried: break;
        }
        return "not tried";
    }

    struct Pattern
    {
        uint8_t b[64];
        bool any[64];
        int n;
    };

    inline int HexDigit(char c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1;
    }

    // "48 8B ? 0f aB": two hex digits per byte, '?' as a wildcard byte. A one-digit byte is an error,
    // not a second chance: a typo must not silently match somewhere else.
    inline bool ParsePattern(const char* text, Pattern& out)
    {
        out = Pattern{};
        if (!text) return false;
        while (*text)
        {
            while (*text == ' ') text++;
            if (!*text) break;
            if (out.n >= 64) return false;
            if (text[0] == '?' && (text[1] == '\0' || text[1] == ' '))
            {
                out.any[out.n++] = true;
                text++;
                continue;
            }
            int hi = HexDigit(text[0]);
            int lo = text[1] ? HexDigit(text[1]) : -1;
            if (hi < 0 || lo < 0) return false;
            if (text[2] && text[2] != ' ') return false;   // a token longer than two digits
            out.b[out.n++] = (uint8_t)(hi * 16 + lo);
            text += 2;
        }
        return out.n > 0;
    }

    // Every match that fits wholly inside [buf, buf + len), left to right, at most max.
    inline int Scan(const uint8_t* buf, size_t len, const Pattern& p, const uint8_t** out, int max)
    {
        int found = 0;
        if (!buf || p.n <= 0 || max <= 0) return 0;
        for (size_t i = 0; i + (size_t)p.n <= len; i++)
        {
            int k = 0;
            while (k < p.n && (p.any[k] || buf[i + k] == p.b[k])) k++;
            if (k != p.n) continue;
            if (out) out[found] = buf + i;
            if (++found == max) break;
        }
        return found;
    }

    inline bool BuildSupported(const char* build, const char* const* list, int n)
    {
        if (!build || !*build || !list || n <= 0) return false;
        for (int i = 0; i < n; i++)
        {
            if (list[i] && std::string(list[i]) == build) return true;
        }
        return false;
    }

    struct Spec
    {
        const char* name;
        const char* pattern;
        int offset;         // added to the match: a function's prologue habitually starts a few bytes before the signature
        void* detour;
        void** original;
    };

    struct Result
    {
        Status status;
        uint8_t* address;
    };

    inline Result ResolveIn(const Spec& spec, bool buildOk, const uint8_t* buf, size_t len)
    {
        Result r = { Status::NotTried, nullptr };
        if (!buildOk)
        {
            r.status = Status::BuildMismatch;
            return r;
        }
        Pattern p;
        if (!ParsePattern(spec.pattern, p))
        {
            r.status = Status::PatternMissing;
            return r;
        }
        const uint8_t* matches[2] = {};
        int found = Scan(buf, len, p, matches, 2);
        if (found == 0) r.status = Status::PatternMissing;
        else if (found > 1) r.status = Status::PatternAmbiguous;
        else r.address = const_cast<uint8_t*>(matches[0]) + spec.offset;
        return r;
    }

    // The readable test shared with host/RDR2Coop.cpp's FindPattern: committed pages the scanner may read.
    inline bool Readable(const MEMORY_BASIC_INFORMATION& mbi)
    {
        return mbi.State == MEM_COMMIT && !(mbi.Protect & (PAGE_GUARD | PAGE_NOACCESS))
            && (mbi.Protect & (PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_READONLY | PAGE_READWRITE | PAGE_EXECUTE_WRITECOPY | PAGE_WRITECOPY));
    }

    // Scan inside __try: a page freed or reprotected under us must not take the game down. No C++ objects
    // with destructors here (SEH cannot unwind them); a fault drops this span's matches.
    inline int ScanSpan(const uint8_t* at, size_t len, const Pattern& p, const uint8_t** out, int max, bool& faulted)
    {
        __try
        {
            return Scan(at, len, p, out, max);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            faulted = true;
            return 0;
        }
    }

    // Scan [start, start + len). Adjacent readable regions are one span, so a match across a region
    // boundary is found; anything unreadable or unqueryable is skipped unread and sets *incomplete.
    inline int ScanMemory(const uint8_t* start, size_t len, const Pattern& p, const uint8_t** out, int max, bool* incomplete)
    {
        if (incomplete) *incomplete = false;
        int found = 0;
        if (!start || p.n <= 0 || max <= 0) return 0;
        const uint8_t* at = start;
        const uint8_t* end = start + len;
        while (at < end)
        {
            MEMORY_BASIC_INFORMATION mbi;
            if (!VirtualQuery(at, &mbi, sizeof mbi))
            {
                if (incomplete) *incomplete = true;
                break;
            }
            const uint8_t* regionEnd = (const uint8_t*)mbi.BaseAddress + mbi.RegionSize;
            if (regionEnd > end) regionEnd = end;
            if (regionEnd <= at)
            {
                if (incomplete) *incomplete = true;
                break;
            }
            if (!Readable(mbi))
            {
                if (incomplete) *incomplete = true;
                at = regionEnd;
                continue;
            }
            const uint8_t* spanStart = at;
            const uint8_t* spanEnd = regionEnd;
            at = regionEnd;
            for (;;)
            {
                if (at >= end) break;
                MEMORY_BASIC_INFORMATION next;
                if (!VirtualQuery(at, &next, sizeof next))
                {
                    if (incomplete) *incomplete = true;
                    at = end;
                    break;
                }
                const uint8_t* nextEnd = (const uint8_t*)next.BaseAddress + next.RegionSize;
                if (nextEnd > end) nextEnd = end;
                if (nextEnd <= at)
                {
                    if (incomplete) *incomplete = true;
                    at = end;
                    break;
                }
                if (!Readable(next))
                {
                    if (incomplete) *incomplete = true;
                    at = nextEnd;   // the hole ends this span; it is skipped unread
                    break;
                }
                spanEnd = nextEnd;
                at = nextEnd;
            }
            bool faulted = false;
            found += ScanSpan(spanStart, (size_t)(spanEnd - spanStart), p, out + found, max - found, faulted);
            if (faulted && incomplete) *incomplete = true;
            if (found >= max) return found;
        }
        return found;
    }

    // Matches across the module's executable sections, through ScanMemory so a pattern that spans two
    // pages is still found and unreadable memory is reported rather than trusted. A second match
    // anywhere makes the pattern ambiguous.
    inline int ScanModule(HMODULE module, const Pattern& p, const uint8_t** out, int max, bool* incomplete)
    {
        if (incomplete) *incomplete = false;
        int found = 0;
        if (!module || p.n <= 0 || max <= 0) return 0;
        auto base = (uint8_t*)module;
        auto dos = (IMAGE_DOS_HEADER*)base;
        if (dos->e_magic != IMAGE_DOS_SIGNATURE) return 0;
        auto nt = (IMAGE_NT_HEADERS64*)(base + dos->e_lfanew);
        if (nt->Signature != IMAGE_NT_SIGNATURE) return 0;
        auto sec = IMAGE_FIRST_SECTION(nt);
        for (int i = 0; i < nt->FileHeader.NumberOfSections; i++, sec++)
        {
            if (!(sec->Characteristics & IMAGE_SCN_MEM_EXECUTE)) continue;
            uint8_t* at = base + sec->VirtualAddress;
            bool partial = false;
            found += ScanMemory(at, (size_t)sec->Misc.VirtualSize, p, out + found, max - found, &partial);
            if (partial && incomplete) *incomplete = true;
            if (found >= max) break;
        }
        return found;
    }

    inline Result Resolve(const Spec& spec, bool buildOk, HMODULE module)
    {
        Result r = { Status::NotTried, nullptr };
        if (!buildOk)
        {
            r.status = Status::BuildMismatch;
            return r;
        }
        Pattern p;
        if (!ParsePattern(spec.pattern, p))
        {
            r.status = Status::PatternMissing;
            return r;
        }
        const uint8_t* matches[2] = {};
        bool incomplete = false;
        int found = ScanModule(module, p, matches, 2, &incomplete);
        if (found > 1) r.status = Status::PatternAmbiguous;
        else if (incomplete) r.status = Status::ScanIncomplete;   // a hidden second match can't be ruled out
        else if (found == 0) r.status = Status::PatternMissing;
        else r.address = const_cast<uint8_t*>(matches[0]) + spec.offset;
        return r;
    }

    namespace detail
    {
        inline bool& MhInitialized()
        {
            static bool initialized = false;
            return initialized;
        }
    }

    // Resolve and install every spec. Fills out[i] for each spec (out may be null) and returns how many
    // went live. A spec that fails is off, and nothing else is affected. Uninstall clears MinHook, so a
    // later Install initializes it again.
    inline int Install(const Spec* specs, int n, bool buildOk, HMODULE module, Result* out)
    {
        if (n <= 0 || !specs) return 0;
        if (!buildOk)
        {
            if (out)
            {
                for (int i = 0; i < n; i++) out[i] = { Status::BuildMismatch, nullptr };
            }
            return 0;   // nothing to patch on a build the hooks were not written for, so MinHook stays off
        }
        if (!detail::MhInitialized() && MH_Initialize() == MH_OK) detail::MhInitialized() = true;
        int installed = 0;
        for (int i = 0; i < n; i++)
        {
            Result r = Resolve(specs[i], buildOk, module);
            if (r.status == Status::NotTried)
            {
                bool created = MH_CreateHook(r.address, specs[i].detour, specs[i].original) == MH_OK;
                if (created && MH_EnableHook(r.address) == MH_OK)
                {
                    r.status = Status::Installed;
                    installed++;
                }
                else
                {
                    if (created) MH_RemoveHook(r.address);
                    r.status = Status::HookFailed;
                    r.address = nullptr;
                }
            }
            if (out) out[i] = r;
        }
        return installed;
    }

    inline void Uninstall()
    {
        if (!detail::MhInitialized()) return;
        MH_DisableHook(MH_ALL_HOOKS);
        MH_Uninitialize();
        detail::MhInitialized() = false;
    }

    inline std::string StatusLine(const Spec& spec, const Result& result, const uint8_t* moduleBase)
    {
        const char* name = spec.name ? spec.name : "";
        if (result.status != Status::Installed) return std::string("hook ") + name + ": off (" + StatusText(result.status) + ")";
        unsigned long long offset = (result.address && moduleBase) ? (unsigned long long)(result.address - moduleBase) : 0;
        char text[32];
        std::snprintf(text, sizeof text, "%llx", offset);
        return std::string("hook ") + name + ": installed at RDR2.exe+0x" + text;
    }

    inline std::string SummaryLine(const Result* results, int n)
    {
        int installed = 0;
        for (int i = 0; results && i < n; i++)
        {
            if (results[i].status == Status::Installed) installed++;
        }
        return "hooks: " + std::to_string(installed) + " of " + std::to_string(n > 0 ? n : 0) + " installed";
    }

    inline std::string BuildLine(const char* build, bool supported)
    {
        return "hooks: game build " + std::string((build && *build) ? build : "unknown")
            + (supported ? " (supported)" : " (not supported: all hooks off)");
    }

    // The main exe's file version, e.g. "1.0.1491.50", or "" when it can't be read. version.dll is loaded
    // by hand: the loader imports only kernel32, user32 and the CRT (host/check-pe.py).
    inline std::string GameBuild()
    {
        HMODULE version = LoadLibraryExW(L"version.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!version) return std::string();
        typedef DWORD (WINAPI *GetSizeW_t)(LPCWSTR, LPDWORD);
        typedef BOOL (WINAPI *GetInfoW_t)(LPCWSTR, DWORD, DWORD, LPVOID);
        typedef BOOL (WINAPI *QueryValueW_t)(LPCVOID, LPCWSTR, LPVOID*, PUINT);
        auto getSize = (GetSizeW_t)GetProcAddress(version, "GetFileVersionInfoSizeW");
        auto getInfo = (GetInfoW_t)GetProcAddress(version, "GetFileVersionInfoW");
        auto query = (QueryValueW_t)GetProcAddress(version, "VerQueryValueW");
        std::string out;
        wchar_t path[1024];
        if (getSize && getInfo && query && GetModuleFileNameW(nullptr, path, 1024))
        {
            DWORD size = getSize(path, nullptr);
            std::string info(size, '\0');
            if (size && getInfo(path, 0, size, &info[0]))
            {
                VS_FIXEDFILEINFO* ffi = nullptr;
                UINT len = 0;
                if (query(info.data(), L"\\", (LPVOID*)&ffi, &len) && ffi && len >= sizeof *ffi
                    && ffi->dwSignature == 0xFEEF04BD)
                {
                    char text[64];
                    std::snprintf(text, sizeof text, "%u.%u.%u.%u",
                        (unsigned)(ffi->dwFileVersionMS >> 16), (unsigned)(ffi->dwFileVersionMS & 0xFFFF),
                        (unsigned)(ffi->dwFileVersionLS >> 16), (unsigned)(ffi->dwFileVersionLS & 0xFFFF));
                    out = text;
                }
            }
        }
        FreeLibrary(version);
        return out;
    }

    namespace manifest
    {
        // The function every bullet hit on a ped goes through. Game build 1.0.1491.50; found by a call trace
        // and a hardware breakpoint, and pinned here as bytes: an address would not survive a rebuild.
        inline constexpr const char* kPedBulletDamagePattern = "48 8B C4 48 89 58 08 4C 89 40 18 48 89 50 10 55 56 57 41 54 41 55 41 56 41 57 48 8D 68 98 48 81 EC 30 01 00 00 41 F6 41 0A 04 49 8B F9 0F 29 70";
        inline constexpr long long kPedBulletDamageRva = 0x29E2B0;   // offset 0 of the pattern is the function start

        // The function the game's own population (ambient, in-car and scenario people) makes a ped through; the
        // script CreatePed native does not. 21 pointer-size arguments (4 in registers, 17 on the stack), the 5th a
        // pointer to the spawn position (a float vec4), the result the new entity or null. Found by a call trace
        // from CPedPopulation::AddAmbientPedToPopulation and checked live (.plans/2026-12-12-spawn-hook-dossier.md).
        inline constexpr const char* kPedFactoryPattern = "48 8B C4 48 89 58 08 48 89 70 10 48 89 78 18 4C 89 70 20 55 48 8D 68 F1";
        inline constexpr long long kPedFactoryRva = 0xBF23D4;
    }

    // ---- the damage-event hook: read the game's structures before and after its own function, queue a record ----

    // ReadProcessMemory reports a freed or unmapped pointer instead of faulting: __try does not build here.
    typedef bool (*ReadFn)(const void* from, void* to, size_t n);

    inline bool GuardedRead(const void* from, void* to, size_t n)
    {
        if (!from || !to) return false;
        SIZE_T read = 0;
        return ReadProcessMemory(GetCurrentProcess(), from, to, n, &read) && read == n;
    }

    struct DamageEvent
    {
        uint64_t victim, attacker, source;
        uint32_t weapon, hash2;
        float inputDamage, finalDamage;
        uint8_t flag9;
        uint64_t timeMs;
    };

    struct SpawnEvent
    {
        uint64_t resultPtr;     // the new entity, 0 when the game made none
        uint64_t callerRva;     // where the factory was called from, as an offset into the game's module
        float x, y, z;          // the spawn position, NaN when it could not be read
        uint32_t kind;          // the low 16 bits of the first argument
        uint32_t model;         // the fourth argument as the game's 32-bit value
        uint32_t flags;         // bit 0: the spawn was refused by the block (dev probe)
        uint64_t timeMs;
    };

    // Many game threads push, one thread drains, never blocking. Each slot is a seqlock: the seq names the lap
    // that filled it, 2*i+1 while writer i is writing and 2*i+2 once it is done. The fences keep the record
    // writes inside that window, so a reader that sees an unchanged even seq has a whole record. A record the
    // reader was too slow for is counted as dropped rather than handed out torn. A writer stalled through 256 or
    // more pushes could finish over a newer lap's slot and leave one torn record readable; accepted, since that
    // needs a 256-event stall of one thread.
    template <typename T>
    class EventQueue
    {
    public:
        static const int kSlots = 256;

        void Push(const T& event)
        {
            uint64_t index = m_head.fetch_add(1, std::memory_order_relaxed);
            Slot& slot = m_slots[index % kSlots];
            slot.seq.store(2 * index + 1, std::memory_order_relaxed);
            std::atomic_thread_fence(std::memory_order_release);
            slot.event = event;
            slot.seq.store(2 * index + 2, std::memory_order_release);
        }

        // Oldest first, at most max. Only one thread may call this at a time.
        int Drain(T* out, int max)
        {
            uint64_t head = m_head.load(std::memory_order_acquire);
            if (head - m_tail > (uint64_t)kSlots)
            {
                m_dropped += head - m_tail - kSlots;
                m_tail = head - kSlots;
            }
            int count = 0;
            while (m_tail < head && count < max)
            {
                Slot& slot = m_slots[m_tail % kSlots];
                uint64_t seq = slot.seq.load(std::memory_order_acquire);
                uint64_t done = 2 * m_tail + 2;
                if (seq == done)
                {
                    out[count] = slot.event;
                    std::atomic_thread_fence(std::memory_order_acquire);
                    if (slot.seq.load(std::memory_order_relaxed) == done)
                    {
                        count++;
                        m_tail++;
                        continue;
                    }
                    m_dropped++;        // overwritten while being read
                    m_tail++;
                    continue;
                }
                if (seq > done)
                {
                    m_dropped++;        // a later lap took the slot before this record was read
                    m_tail++;
                    continue;
                }
                break;                  // claimed but not finished: a later Drain picks it up
            }
            return count;
        }

        uint64_t Dropped() const
        {
            return m_dropped.load(std::memory_order_relaxed);
        }

        uint64_t Pushed() const
        {
            return m_head.load(std::memory_order_relaxed);
        }

    private:
        struct Slot
        {
            std::atomic<uint64_t> seq{ 0 };
            T event{};
        };

        Slot m_slots[kSlots];
        std::atomic<uint64_t> m_head{ 0 };
        uint64_t m_tail = 0;            // only Drain touches it
        std::atomic<uint64_t> m_dropped{ 0 };
    };

    using DamageQueue = EventQueue<DamageEvent>;
    using SpawnQueue = EventQueue<SpawnEvent>;

    typedef void (*DamageFn)(void* a1, void* a2, void* a3, void* a4, void* a5, void* a6, uint32_t a7);

    inline void RunDamageHook(DamageQueue& queue, ReadFn read, DamageFn original,
        void* a1, void* a2, void* a3, void* a4, void* a5, void* a6, uint32_t a7)
    {
        DamageEvent event = {};
        event.timeMs = GetTickCount64();
        event.victim = (uint64_t)(uintptr_t)a2;
        event.attacker = (uint64_t)(uintptr_t)a3;

        // Inputs first: the game's function can kill the victim and free the descriptor.
        uint8_t input[0x24];
        if (read && read(a1, input, sizeof input))
        {
            std::memcpy(&event.source, input + 0x08, sizeof event.source);
            std::memcpy(&event.inputDamage, input + 0x18, sizeof event.inputDamage);
            std::memcpy(&event.weapon, input + 0x1C, sizeof event.weapon);
            std::memcpy(&event.hash2, input + 0x20, sizeof event.hash2);
        }

        original(a1, a2, a3, a4, a5, a6, a7);

        // The result only exists after it ran.
        uint8_t result[0x20];
        if (read && read(a4, result, sizeof result))
        {
            std::memcpy(&event.flag9, result + 0x09, sizeof event.flag9);
            std::memcpy(&event.finalDamage, result + 0x10, sizeof event.finalDamage);
        }

        queue.Push(event);
    }

    inline DamageQueue& GlobalDamageQueue()
    {
        static DamageQueue queue;
        return queue;
    }

    // MinHook writes its trampoline here before the hook goes live.
    inline void*& DamageOriginal()
    {
        static void* original = nullptr;
        return original;
    }

    inline void DamageDetour(void* a1, void* a2, void* a3, void* a4, void* a5, void* a6, uint32_t a7)
    {
        void* original = DamageOriginal();
        if (!original) return;          // hook live before the trampoline address was known
        RunDamageHook(GlobalDamageQueue(), GuardedRead, (DamageFn)original, a1, a2, a3, a4, a5, a6, a7);
    }

    // ---- the spawn hook: the population's ped factory, observed and passed through untouched ----

    typedef void* (*SpawnFn)(void*, void*, void*, void*, void*, void*, void*, void*, void*, void*, void*,
                             void*, void*, void*, void*, void*, void*, void*, void*, void*, void*);

    // args are the factory's 21 arguments in order; they go on to the original exactly as they came.
    // The spawn paths the factory is called from, by the return address the detour sees (game build 1.0.1491.50).
    // The mod's SpawnPaths.Name (src/Net/SpawnHooks.cs) uses the same addresses.
    inline uint32_t SpawnPathBit(uint64_t callerRva)
    {
        switch (callerRva)
        {
            case 0xBF2BC3: return 1;                // in_car
            case 0xC42166: return 2;                // ambient
            case 0xC16F28: return 4;                // scheduled
            case 0x1DAE04A:
            case 0x1DADF79: return 8;               // scenario
            default: return 16;                     // other
        }
    }

    // A box in which the factory is refused (dev probe, off unless set, expires by itself). Set by the script thread, read
    // by every game thread that spawns: the fields are relaxed atomics and a Set disarms the box first and arms it last,
    // so a reader that catches a Set half-way sees no box rather than a wrong one.
    class SpawnBlock
    {
    public:
        void Set(float x, float y, float z, float radius, uint32_t mask, int secs, uint64_t nowMs)
        {
            m_radius.store(0.0f, std::memory_order_relaxed);
            if (!(radius > 0.0f) || secs <= 0) return;
            m_x.store(x, std::memory_order_relaxed);
            m_y.store(y, std::memory_order_relaxed);
            m_z.store(z, std::memory_order_relaxed);
            m_mask.store(mask, std::memory_order_relaxed);
            m_expiryMs.store(nowMs + (uint64_t)secs * 1000u, std::memory_order_relaxed);
            m_radius.store(radius, std::memory_order_release);
        }

        bool Test(uint64_t callerRva, float x, float y, float z, uint64_t nowMs) const
        {
            float radius = m_radius.load(std::memory_order_acquire);
            if (!(radius > 0.0f)) return false;
            if (nowMs > m_expiryMs.load(std::memory_order_relaxed)) return false;
            if (x != x || y != y || z != z) return false;                       // no position: never refused
            if ((m_mask.load(std::memory_order_relaxed) & SpawnPathBit(callerRva)) == 0) return false;
            float dx = x - m_x.load(std::memory_order_relaxed);
            float dy = y - m_y.load(std::memory_order_relaxed);
            float dz = z - m_z.load(std::memory_order_relaxed);
            return dx * dx + dy * dy + dz * dz <= radius * radius;
        }

        void NoteRefused() { m_refused.fetch_add(1, std::memory_order_relaxed); }
        uint64_t Refused() const { return m_refused.load(std::memory_order_relaxed); }

    private:
        std::atomic<float> m_x{ 0.0f }, m_y{ 0.0f }, m_z{ 0.0f }, m_radius{ 0.0f };
        std::atomic<uint32_t> m_mask{ 0 };
        std::atomic<uint64_t> m_expiryMs{ 0 };
        std::atomic<uint64_t> m_refused{ 0 };
    };

    // Nine boxes: slot 0 is the dev probe's, slots 1 to 8 are Bubbles' (one per higher-priority partner). Any armed box that
    // matches refuses the call; Test says which one. A slot out of range is ignored, never an error.
    class SpawnBlocks
    {
    public:
        static const int kSlots = 9;

        void Set(int slot, float x, float y, float z, float radius, uint32_t mask, int secs, uint64_t nowMs)
        {
            if (slot < 0 || slot >= kSlots) return;
            m_box[slot].Set(x, y, z, radius, mask, secs, nowMs);
        }

        // The first slot whose box refuses this call, or -1.
        int Test(uint64_t callerRva, float x, float y, float z, uint64_t nowMs) const
        {
            for (int i = 0; i < kSlots; i++)
            {
                if (m_box[i].Test(callerRva, x, y, z, nowMs)) return i;
            }
            return -1;
        }

        void NoteRefused(int slot)
        {
            if (slot >= 0 && slot < kSlots) m_box[slot].NoteRefused();
        }

        uint64_t Refused(int slot) const
        {
            return (slot >= 0 && slot < kSlots) ? m_box[slot].Refused() : 0;
        }

        uint64_t RefusedTotal() const
        {
            uint64_t total = 0;
            for (int i = 0; i < kSlots; i++) total += m_box[i].Refused();
            return total;
        }

    private:
        SpawnBlock m_box[kSlots];
    };

    inline SpawnBlocks& GlobalSpawnBlocks()
    {
        static SpawnBlocks blocks;
        return blocks;
    }

    // block may be null (phase B's pass-through). A refused call never reaches the original and returns null, which
    // every caller of the factory treats as "no ped made".
    inline void* RunSpawnHook(SpawnQueue& queue, ReadFn read, SpawnFn original, uint64_t callerRva, void* const* args, SpawnBlocks* block = nullptr)
    {
        SpawnEvent event = {};
        event.timeMs = GetTickCount64();
        event.callerRva = callerRva;
        event.kind = (uint32_t)((uintptr_t)args[0] & 0xFFFF);
        event.model = (uint32_t)(uintptr_t)args[3];

        // The position first: it is only an input, and the original may reuse the memory.
        float position[3];
        if (read && read(args[4], position, sizeof position))
        {
            event.x = position[0]; event.y = position[1]; event.z = position[2];
        }
        else
        {
            event.x = event.y = event.z = __builtin_nanf("");
        }

        int slot = block ? block->Test(callerRva, event.x, event.y, event.z, event.timeMs) : -1;
        if (slot >= 0)
        {
            event.flags |= 1u | ((uint32_t)slot << 8);   // bit 0 refused, bits 8..11 the box that refused it
            block->NoteRefused(slot);
            queue.Push(event);
            return nullptr;
        }

        void* result = original(args[0], args[1], args[2], args[3], args[4], args[5], args[6], args[7], args[8], args[9], args[10],
                                args[11], args[12], args[13], args[14], args[15], args[16], args[17], args[18], args[19], args[20]);
        event.resultPtr = (uint64_t)(uintptr_t)result;
        queue.Push(event);
        return result;
    }

    inline SpawnQueue& GlobalSpawnQueue()
    {
        static SpawnQueue queue;
        return queue;
    }

    inline void*& SpawnOriginal()
    {
        static void* original = nullptr;
        return original;
    }

    inline void* SpawnDetour(void* a1, void* a2, void* a3, void* a4, void* a5, void* a6, void* a7, void* a8, void* a9, void* a10, void* a11,
                             void* a12, void* a13, void* a14, void* a15, void* a16, void* a17, void* a18, void* a19, void* a20, void* a21)
    {
        void* original = SpawnOriginal();
        // Hook live before the trampoline address was known: nothing sensible to return, so no ped.
        if (!original) return nullptr;
        // MinHook jumps here, so the return address is still the game's own caller.
        uint64_t caller = (uint64_t)((uintptr_t)__builtin_return_address(0) - (uintptr_t)GetModuleHandleW(nullptr));
        void* args[21] = { a1, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18, a19, a20, a21 };
        return RunSpawnHook(GlobalSpawnQueue(), GuardedRead, (SpawnFn)original, caller, args, &GlobalSpawnBlocks());
    }
}
