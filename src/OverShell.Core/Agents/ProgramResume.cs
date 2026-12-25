using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OverShell.Core.Agents;

/// <summary>Arguments are data. A program proposal must never become a shell command or a harness rule.</summary>
public sealed record ProgramResume(string[] Argv, string? Directory)
{
    public static bool LocalPath(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        path[2] is '/' or '\\' && !path.AsSpan(2).ContainsAny("<>:\"|?*") && !path.Any(char.IsControl);

    internal static bool Executable(string value) => LocalPath(value) || value.Length > 0 && value[0] != '-' &&
        !string.IsNullOrWhiteSpace(value) && !value.AsSpan().ContainsAny("/\\<>:\"|?*");
}

/// <summary>A null return ignores the report. A verified change with no proposal clears only its owner.</summary>
public sealed record ResumeChange(int Owner, ProgramResume? Proposal);

/// <summary>OSC 7577 v0.6. Each live PTY has its own verifier and monotonic per-owner timestamps.</summary>
public sealed class ProgramResumeProtocol(string token)
{
    private readonly Dictionary<int, long> _last = [];
    public static string CreateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public ResumeChange? Verify(string body, DateTimeOffset now, bool bel = false)
    {
        // Authenticate the unmodified body, including unknown extensions, before
        // accepting a clear or invalidating an older proposal. Never log it.
        var cut = body.Length - 69;
        if (cut <= 0 || Encoding.UTF8.GetByteCount(body) > 4096 - (bel ? 8 : 9) ||
            !body.AsSpan(cut, 5).SequenceEqual(":mac=") || body.AsSpan(cut + 5).ContainsAnyExcept("0123456789abcdef")) return null;
        var content = body.AsSpan(0, cut);
        Span<byte> data = stackalloc byte[Encoding.UTF8.GetByteCount(content) + 1 + Encoding.UTF8.GetByteCount(token)];
        var n = Encoding.UTF8.GetBytes(content, data);
        data[n++] = (byte)':';
        Encoding.UTF8.GetBytes(token, data[n..]);
        // The protocol specifies SHA-256(body + ':' + token).
        var expected = SHA256.HashData(data);
        CryptographicOperations.ZeroMemory(data);
        if (!CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(body.AsSpan(cut + 5)))) return null;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var valid = true;
        foreach (var part in content.Split(':'))
        {
            var pair = content[part];
            var equals = pair.IndexOf('=');
            if (equals <= 0) { valid = false; continue; }
            var key = pair[..equals];
            var value = pair[(equals + 1)..];
            if (key is "mac" || key.ContainsAnyExceptInRange('a', 'z') ||
                value.ContainsAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.,+/=-") ||
                !fields.TryAdd(key.ToString(), value.ToString())) valid = false;
        }
        if (fields.GetValueOrDefault("time") is not { Length: > 0 } time || time[0] == '0' ||
            !long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var at) || Math.Abs(now.ToUnixTimeSeconds() - at) > 60 ||
            fields.GetValueOrDefault("pid") is not { Length: > 0 } pid || pid[0] == '0' ||
            !int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out var owner) ||
            _last.TryGetValue(owner, out var previous) && previous > at) return null;
        var clear = new ResumeChange(owner, null);
        if (!valid || fields.GetValueOrDefault("need") is { } need &&
            need.Split(',').Any(k => k is not ("pid" or "time" or "argv" or "cwd" or "clear" or "need" or "mac"))) return clear;
        if (_last.Count >= 128 && !_last.ContainsKey(owner))
        {
            foreach (var pair in _last.Where(p => p.Value < now.ToUnixTimeSeconds() - 60).ToArray()) _last.Remove(pair.Key);
            if (_last.Count >= 128) return null;
        }
        _last[owner] = at;
        if (fields.ContainsKey("clear") || !fields.TryGetValue("argv", out var args)) return clear;
        var argv = args.Split(',');
        if (argv.Length > 64) return clear;
        for (var i = 0; i < argv.Length; i++)
            if (!ProgramText.TryDecode(argv[i], 3072, out argv[i])) return clear;
        if (!ProgramResume.Executable(argv[0])) return clear;
        string? cwd = null;
        if (fields.TryGetValue("cwd", out var directory) &&
            (!ProgramText.TryDecode(directory, 3072, out cwd) || !ProgramResume.LocalPath(cwd))) return clear;
        return new(owner, new(argv, cwd));
    }
}
