// OneDrive online-only saves (upstream 0.9.1-beta.30): when the host-world backup fails because the saves are
// cloud-only files and OneDrive is not running, the guest is told to start OneDrive; other failures keep the old note.
using RDR2Coop.Net;

static class SaveGuardCloudTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(SaveGuard.CloudOnly(unchecked((int)0x80070185), ""), "cloud saves: 0x80070185 is a cloud-only file");
        check(SaveGuard.CloudOnly(0, "The cloud file provider is not running"), "cloud saves: the cloud file message counts too");
        check(!SaveGuard.CloudOnly(unchecked((int)0x80070005), "Access is denied"), "cloud saves: access denied is not a cloud file");
        check(!SaveGuard.CloudOnly(0, null), "cloud saves: no message is not a cloud file");
    }
}
