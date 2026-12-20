using System.IO;
using System.Security.Cryptography;
using OverShell.Core;
using OverShell.Core.Shelf;

namespace OverShell.App.Hosting;

internal sealed class WindowsShelf : IShelfProtection
{
    public static ShelfStore Open(string? pool, string? isolatedRoot = null)
    {
        var root = isolatedRoot ?? new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, pool).Root;
        return new(Path.Combine(root, "saved-work"), new WindowsShelf());
    }

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}
