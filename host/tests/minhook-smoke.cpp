// Proves the vendored MinHook, as host/build-minhook.sh builds it, hooks a function on this machine:
// the hook changes the result, disabling it gives the original back.
#include <windows.h>
#include <cstdio>
#include "../third_party/minhook/include/MinHook.h"

// Big enough that the 5-byte jump MinHook writes fits inside it; noinline so the call goes through it.
__attribute__((noinline)) int Target(int x)
{
    volatile int acc = 0;
    for (int i = 0; i < x; i++) acc = acc + i;
    return acc + x;
}

int (*g_original)(int) = nullptr;

int Detour(int x)
{
    return g_original(x) * 10;
}

int Fail(const char* what, MH_STATUS s)
{
    std::printf("minhook smoke FAILED: %s (%s)\n", what, MH_StatusToString(s));
    return 1;
}

int main()
{
    int (*volatile call)(int) = Target;   // volatile: the compiler can't fold the calls away
    const int plain = call(4);             // 0+1+2+3 + 4 = 10

    MH_STATUS s = MH_Initialize();
    if (s != MH_OK) return Fail("MH_Initialize", s);
    s = MH_CreateHook((LPVOID)&Target, (LPVOID)&Detour, (LPVOID*)&g_original);
    if (s != MH_OK) return Fail("MH_CreateHook", s);
    s = MH_EnableHook((LPVOID)&Target);
    if (s != MH_OK) return Fail("MH_EnableHook", s);

    const int hooked = call(4);
    if (hooked != plain * 10) {
        std::printf("minhook smoke FAILED: hooked call gave %d, wanted %d\n", hooked, plain * 10);
        return 1;
    }

    s = MH_DisableHook((LPVOID)&Target);
    if (s != MH_OK) return Fail("MH_DisableHook", s);
    const int restored = call(4);
    if (restored != plain) {
        std::printf("minhook smoke FAILED: after disable gave %d, wanted %d\n", restored, plain);
        return 1;
    }

    s = MH_Uninitialize();
    if (s != MH_OK) return Fail("MH_Uninitialize", s);
    std::printf("minhook smoke ok\n");
    return 0;
}
