using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using OverShell.App.Terminal.ConPty;
using OverShell.Core.Agents;

namespace OverShell.App.Hosting;

internal sealed record ReviewedLaunch(string Executable, ProgramResume Program);

/// <summary>A session or archive carries an opaque reference, not a command. Each
/// record is protected for this user and can be claimed only once by its original tab.</summary>
internal sealed class ProgramResumeStore(string poolRoot)
{
    private static readonly Lazy<bool> StandardUser = new(() =>
    {
        try
        {
            using var user = WindowsIdentity.GetCurrent();
            return !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (SystemException) { return false; }
    });
    public static bool Available => StandardUser.Value;
    private readonly string _directory = Path.Combine(poolRoot, "program-resume");
    private string FileFor(string ticket) => Path.Combine(_directory, ticket + ".bin");
    private static byte[] Context(string id, string ticket) => Encoding.UTF8.GetBytes($"OverShell/7577/1/{id}/{ticket}");

    public string Save(string id, ProgramResume proposal)
    {
        var ticket = Guid.NewGuid().ToString("N");
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(proposal), Context(id, ticket), DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(_directory);
        try
        {
            using var file = new FileStream(FileFor(ticket), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(bytes);
            file.Flush(true);
            return ticket;
        }
        catch (IOException) { Remove(ticket); throw; }
    }

    public void Remove(string? ticket)
    {
        if (!Guid.TryParseExact(ticket, "N", out _)) return;
        try { File.Delete(FileFor(ticket)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public ProgramResume? Take(string id, string ticket)
    {
        if (!Guid.TryParseExact(ticket, "N", out _)) return null;
        try
        {
            var path = FileFor(ticket);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete);
            if (file.Length is <= 0 or > 65536) return null;
            var data = new byte[file.Length];
            file.ReadExactly(data);
            var clear = ProtectedData.Unprotect(data, Context(id, ticket), DataProtectionScope.CurrentUser);
            var proposal = JsonSerializer.Deserialize<ProgramResume>(clear);
            if (proposal?.Argv is not { Length: > 0 and <= 64 }) return null;
            // Keep the exclusive read until deletion. Even two concurrent
            // restores must not offer two launches for the same saved job.
            File.Delete(path);
            return proposal;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }

    public static string? Resolve(ProgramResume proposal, bool reloadEnvironment)
    {
        var name = proposal.Argv[0];
        if (proposal.Directory is not { } cwd || !ProgramResume.LocalPath(cwd) || !Directory.Exists(cwd)) return null;
        try
        {
            // Resolve exactly once, prior to review. Pass the reviewed full
            // path as CreateProcess's application, even for a bare argv[0].
            if (ProgramResume.LocalPath(name))
                return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(name) ? Path.GetFullPath(name) : null;
            if (name.AsSpan().ContainsAny("/\\:") || name.StartsWith('-')) return null;
            var path = reloadEnvironment ? UserEnvironment.FromRegistry()?.GetValueOrDefault("PATH") : null;
            path ??= Environment.GetEnvironmentVariable("PATH");
            foreach (var directory in (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var local = directory.Trim(' ', '"');
                if (!ProgramResume.LocalPath(local)) continue;
                var candidate = Path.Combine(local, name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe");
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { }
        return null;
    }
}
