using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Core.Util;

/// <summary>Single-owner durable FIFO outbox. The handler must deduplicate effects using the operation ID.</summary>
public sealed class DurableOperationJournal : IDisposable
{
    public const int MaxPayloadBytes = 1024 * 1024;
    private readonly object _gate = new();
    private readonly FileStream _stream;
    private readonly Queue<Entry> _pending = new();
    private readonly HashSet<Guid> _ids = new();
    private readonly long _maxBytes;
    private bool _disposed, _faulted, _replaying;
    private sealed record Entry(Guid Id, byte[] Payload);

    public DurableOperationJournal(string path, long maxBytes = 64 * 1024 * 1024)
    {
        if (maxBytes < MaxPayloadBytes + 128 || maxBytes > 1024L * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        _maxBytes = maxBytes;
        _stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try { Recover(); }
        catch { _stream.Dispose(); throw; }
    }

    public int PendingCount { get { lock (_gate) return _pending.Count; } }

    private void Check()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_faulted) throw new IOException("Journal faulted; reopen before continuing.");
    }

    // Frame: 4-byte little-endian body length, kind, GUID, payload, SHA256(body).
    private void Recover()
    {
        if (_stream.Length > _maxBytes) throw new InvalidDataException("Journal exceeds configured limit.");
        using var reader = new BinaryReader(_stream, System.Text.Encoding.UTF8, true);
        while (_stream.Position < _stream.Length)
        {
            long start = _stream.Position;
            if (_stream.Length - start < 4) { Truncate(start); break; }
            int length = reader.ReadInt32();
            if (length < 17 || length > MaxPayloadBytes + 17) throw new InvalidDataException("Invalid journal frame length.");
            if (_stream.Length - _stream.Position < length + 32L) { Truncate(start); break; }
            byte[] body = reader.ReadBytes(length);
            byte[] digest = reader.ReadBytes(32);
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(body), digest)) throw new InvalidDataException("Journal checksum mismatch.");
            Guid id = new Guid(body.AsSpan(1, 16));
            if (id == Guid.Empty) throw new InvalidDataException("Invalid operation ID.");
            if (body[0] == 1 && _ids.Add(id)) _pending.Enqueue(new Entry(id, body.AsSpan(17).ToArray()));
            else if (body[0] == 2 && length == 17 && _pending.TryPeek(out var entry) && entry.Id == id) _pending.Dequeue();
            else throw new InvalidDataException("Invalid journal operation sequence.");
        }
        if (_stream.Length + _pending.Count * 53L > _maxBytes)
            throw new InvalidDataException("Journal has insufficient reserved acknowledgement space.");
    }

    private void Truncate(long position)
    {
        _stream.SetLength(position);
        _stream.Position = position;
        _stream.Flush(true);
    }

    private void Append(byte kind, Guid id, ReadOnlySpan<byte> payload)
    {
        byte[] body = new byte[17 + payload.Length];
        body[0] = kind;
        id.TryWriteBytes(body.AsSpan(1, 16));
        payload.CopyTo(body.AsSpan(17));
        byte[] digest = SHA256.HashData(body);
        try
        {
            using var writer = new BinaryWriter(_stream, System.Text.Encoding.UTF8, true);
            writer.Write(body.Length);
            writer.Write(body);
            writer.Write(digest);
            writer.Flush();
            _stream.Flush(true);
        }
        catch { _faulted = true; throw; }
    }

    public void Enqueue(Guid id, ReadOnlySpan<byte> payload)
    {
        if (id == Guid.Empty || payload.Length > MaxPayloadBytes) throw new ArgumentException("Invalid operation.");
        lock (_gate)
        {
            Check();
            if (_ids.Contains(id)) throw new InvalidOperationException("Operation ID already recorded.");
            // Reserve space for every outstanding acknowledgement, including this one.
            if (_stream.Length + payload.Length + 53L + (_pending.Count + 1L) * 53L > _maxBytes) throw new IOException("Journal capacity exhausted.");
            var entry = new Entry(id, payload.ToArray());
            Append(1, id, entry.Payload);
            try { _ids.Add(id); _pending.Enqueue(entry); }
            catch { _faulted = true; throw; }
        }
    }

    /// <summary>Replays one entry. Failure or cancellation leaves it pending. Only one replay may run at a time.</summary>
    public async Task<bool> ReplayOneAsync(Func<Guid, ReadOnlyMemory<byte>, CancellationToken, Task> handler, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Entry entry;
        lock (_gate)
        {
            Check();
            ct.ThrowIfCancellationRequested();
            if (_replaying) throw new InvalidOperationException("Replay already running.");
            if (!_pending.TryPeek(out var next)) return false;
            entry = next;
            _replaying = true;
        }
        try
        {
            await handler(entry.Id, (byte[])entry.Payload.Clone(), ct).ConfigureAwait(false);
            lock (_gate)
            {
                Check();
                Append(2, entry.Id, Array.Empty<byte>());
                _pending.Dequeue();
            }
            return true;
        }
        finally { lock (_gate) _replaying = false; }
    }

    /// <summary>Reclaims a drained journal. Completed IDs are forgotten; durable downstream deduplication is required.</summary>
    public bool TryResetDrained()
    {
        lock (_gate)
        {
            Check();
            if (_replaying || _pending.Count != 0) return false;
            try
            {
                Truncate(0);
                _ids.Clear();
                return true;
            }
            catch { _faulted = true; throw; }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_replaying) throw new InvalidOperationException("Wait for replay before disposing.");
            _disposed = true;
            _stream.Dispose();
        }
    }
}
