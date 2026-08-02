namespace Com.H.GraphAPI.Mail;

/// <summary>
/// Small internal helpers. Kept private to the assembly so they never leak into the
/// public surface or collide with a consumer's own extension methods.
/// </summary>
internal static class EmbeddedExt
{
    /// <summary>
    /// Characters rejected in an attachment file name.
    /// </summary>
    /// <remarks>
    /// Deliberately a fixed set rather than <see cref="Path.GetInvalidFileNameChars"/>, which
    /// returns only <c>\0</c> and <c>/</c> on Unix. Using the platform set would mean the same
    /// attachment name throws on Windows but is accepted on Linux — for a name that is only
    /// ever sent to Graph, never written to the local disk. A fixed set keeps the behaviour
    /// identical wherever the library runs.
    /// </remarks>
    private static readonly char[] _invalidFileNameChars = BuildInvalidFileNameChars();

    private static char[] BuildInvalidFileNameChars()
    {
        var chars = new List<char>(42);
        for (char c = '\0'; c < ' '; c++) chars.Add(c);   // control characters
        chars.Add((char)0x7F);                            // DEL
        chars.AddRange(new[] { '"', '<', '>', '|', ':', '*', '?', '\\', '/' });
        return chars.ToArray();
    }

    internal static bool ContainsInvalidFileNameChars(this string str)
        => str.IndexOfAny(_invalidFileNameChars) >= 0;

    /// <summary>
    /// Reads <paramref name="input"/> to its end and returns the bytes.
    /// </summary>
    internal static byte[] ReadFully(this Stream input)
    {
        if (input is MemoryStream alreadyBuffered) return alreadyBuffered.ToArray();

        using var ms = CreateBuffer(input);
        input.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Reads <paramref name="input"/> to its end and returns the bytes, without blocking
    /// the calling thread on I/O.
    /// </summary>
    internal static async Task<byte[]> ReadFullyAsync(
        this Stream input, CancellationToken cancellationToken = default)
    {
        if (input is MemoryStream alreadyBuffered) return alreadyBuffered.ToArray();

        using var ms = CreateBuffer(input);
        await input.CopyToAsync(ms, 81920, cancellationToken).ConfigureAwait(false);
        return ms.ToArray();
    }

    /// <summary>
    /// Pre-sizes the destination buffer when the source length is known, so a large
    /// attachment doesn't walk MemoryStream's doubling growth (and the reallocation and
    /// copy at every step along the way).
    /// </summary>
    private static MemoryStream CreateBuffer(Stream input)
    {
        if (!input.CanSeek) return new MemoryStream();

        long remaining = input.Length - input.Position;
        return remaining > 0 && remaining <= int.MaxValue
            ? new MemoryStream((int)remaining)
            : new MemoryStream();
    }
}
