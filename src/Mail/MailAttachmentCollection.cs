using System.Collections;
using System.Text;

namespace Com.H.GraphAPI.Mail;

/// <summary>
/// A single file attachment, serialised as a Graph
/// <c>#microsoft.graph.fileAttachment</c>.
/// </summary>
public sealed class MailAttachment
{
    /// <summary>Name the recipient sees. Required.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Source path, when the attachment was added from disk. Informational only.</summary>
    public string? FilePath { get; set; }

    /// <summary>Raw bytes. Base64-encoded straight into the request payload when sending.</summary>
    public byte[] Content { get; set; } = Array.Empty<byte>();

    /// <summary>Optional MIME type. Graph infers one from <see cref="FileName"/> when null.</summary>
    public string? ContentType { get; set; }

    /// <summary>
    /// When <see langword="true"/>, the attachment is referenced from the HTML body via
    /// <c>&lt;img src="cid:CONTENT-ID"&gt;</c> rather than shown as a separate file.
    /// Requires <see cref="ContentId"/>.
    /// </summary>
    public bool IsInline { get; set; }

    /// <summary>The <c>cid:</c> identifier used by an inline attachment.</summary>
    public string? ContentId { get; set; }

    /// <summary>
    /// Base64 view over <see cref="Content"/>.
    /// </summary>
    [Obsolete("Use Content, which holds the raw bytes. OData round-trips through a base64 " +
              "string on every access; the sender now base64-encodes straight into the " +
              "request buffer, so the intermediate string is pure overhead.")]
    public string OData
    {
        get => Convert.ToBase64String(Content);
        set => Content = string.IsNullOrEmpty(value)
            ? Array.Empty<byte>()
            : Convert.FromBase64String(value);
    }
}

/// <summary>
/// The attachments on a <see cref="Message"/>.
/// </summary>
public sealed class MailAttachmentCollection : IReadOnlyList<MailAttachment>
{
    private readonly List<MailAttachment> _list = new();

    /// <summary>
    /// The underlying list. Prefer the collection itself — it is enumerable and indexable
    /// directly — but this stays public because earlier versions exposed it.
    /// </summary>
    public List<MailAttachment> List => _list;

    /// <inheritdoc />
    public int Count => _list.Count;

    /// <inheritdoc />
    public MailAttachment this[int index] => _list[index];

    /// <summary>
    /// Total size of all attachment content, before base64 expansion. Useful for staying
    /// under <see cref="Message.MaxRequestSizeBytes"/>: base64 inflates this by roughly 4/3.
    /// </summary>
    public long TotalContentLength
    {
        get
        {
            long total = 0;
            foreach (var item in _list) total += item.Content.Length;
            return total;
        }
    }

    /// <summary>Attaches a file read from disk.</summary>
    /// <param name="filePath">Path to an existing file.</param>
    /// <param name="fileName">Name the recipient sees. Defaults to the file's own name.</param>
    public void Add(string filePath, string? fileName = null)
    {
        fileName = ValidateFileArguments(filePath, fileName);
        _list.Add(new MailAttachment
        {
            Content = File.ReadAllBytes(filePath),
            FileName = fileName,
            FilePath = filePath
        });
    }

    /// <summary>
    /// Attaches a file read from disk, without blocking the calling thread on I/O.
    /// </summary>
    public async Task AddAsync(
        string filePath, string? fileName = null, CancellationToken cancellationToken = default)
    {
        fileName = ValidateFileArguments(filePath, fileName);

        byte[] content;
        using (var fs = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 81920, useAsync: true))
        {
            content = await fs.ReadFullyAsync(cancellationToken).ConfigureAwait(false);
        }

        _list.Add(new MailAttachment
        {
            Content = content,
            FileName = fileName,
            FilePath = filePath
        });
    }

    /// <summary>
    /// Attaches the full contents of <paramref name="stream"/>. The stream is read
    /// immediately, so the caller may close it as soon as this returns.
    /// </summary>
    public void Add(Stream stream, string fileName)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        ValidateFileName(fileName);

        _list.Add(new MailAttachment
        {
            FileName = fileName,
            Content = stream.ReadFully()
        });
    }

    /// <summary>
    /// Attaches the full contents of <paramref name="stream"/>, without blocking the
    /// calling thread on I/O. The stream is read immediately, so the caller may close it
    /// as soon as the returned task completes.
    /// </summary>
    public async Task AddAsync(
        Stream stream, string fileName, CancellationToken cancellationToken = default)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        ValidateFileName(fileName);

        var content = await stream.ReadFullyAsync(cancellationToken).ConfigureAwait(false);
        _list.Add(new MailAttachment { FileName = fileName, Content = content });
    }

    /// <summary>Attaches <paramref name="content"/> as a UTF-8 encoded text file.</summary>
    public void AddContent(string content, string fileName)
    {
        if (content is null) throw new ArgumentNullException(nameof(content));
        ValidateFileName(fileName);

        _list.Add(new MailAttachment
        {
            FileName = fileName,
            Content = Encoding.UTF8.GetBytes(content)
        });
    }

    /// <summary>Attaches raw bytes.</summary>
    public void AddContent(byte[] content, string fileName)
    {
        if (content is null) throw new ArgumentNullException(nameof(content));
        ValidateFileName(fileName);

        _list.Add(new MailAttachment { FileName = fileName, Content = content });
    }

    /// <summary>
    /// Removes the first attachment whose <see cref="MailAttachment.FileName"/> or
    /// <see cref="MailAttachment.FilePath"/> matches, ignoring case. No-op when nothing matches.
    /// </summary>
    public void Remove(string fileNameOrFilePath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrFilePath)) return;

        var toBeRemoved = _list.Find(
            x => string.Equals(x.FileName, fileNameOrFilePath, StringComparison.OrdinalIgnoreCase)
              || string.Equals(x.FilePath, fileNameOrFilePath, StringComparison.OrdinalIgnoreCase));

        if (toBeRemoved is null) return;
        _list.Remove(toBeRemoved);
    }

    /// <summary>Removes every attachment.</summary>
    public void Clear() => _list.Clear();

    /// <inheritdoc />
    public IEnumerator<MailAttachment> GetEnumerator() => _list.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _list.GetEnumerator();

    private static string ValidateFileArguments(string filePath, string? fileName)
    {
        if (filePath is null) throw new ArgumentNullException(nameof(filePath));

        if (!string.IsNullOrWhiteSpace(fileName)) ValidateFileName(fileName!);

        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Attachment file not found: {filePath}", filePath);

        return string.IsNullOrWhiteSpace(fileName)
            ? Path.GetFileName(filePath)
            : fileName!;
    }

    private static void ValidateFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) throw new ArgumentNullException(nameof(fileName));
        if (fileName.ContainsInvalidFileNameChars())
            throw new ArgumentException($"Invalid file name: {fileName}", nameof(fileName));
    }
}
