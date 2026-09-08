namespace TranscriptService.Infrastructure.Interfaces;

public interface IAudioObjectStorage
{
    /// <summary>Byte length of the object at <paramref name="path"/>.</summary>
    Task<long> GetLengthAsync(string path, CancellationToken ct);

    /// <summary>
    /// Opens a stream for chunked reading. Callers control chunk size via
    /// their own read buffer - the stream itself does not load the object
    /// into memory.
    /// </summary>
    Task<Stream> OpenReadStreamAsync(string path, CancellationToken ct);

    /// <summary>
    /// Opens a stream over the byte range [offset, offset + length) of the object at <paramref name="path"/>.
    /// The caller passes an absolute start offset and a byte count; no tail math is done here.
    /// </summary>
    Task<Stream> ReadRangeStreamAsync(string path, long offset, long length, CancellationToken ct);
    Task<bool> UploadChunkAsync(string path, Stream content, CancellationToken ct);
}
