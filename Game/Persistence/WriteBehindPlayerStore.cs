// WriteBehindPlayerStore.cs : IPlayerStore 위에 쓰기 지연을 얹는 어댑터. 합치기/배치/재시도/백오프/종료 비우기는 Core.Util.WriteBehindWorker 가 한다.
// 호출한 스레드(Gateway 패킷 처리)는 DB 를 기다리지 않는다. 이 클래스가 하는 일은 PlayerState 를 복사해 넣고(넣은 뒤 바뀌지 않게),
// 읽기에서 아직 DB 에 못 내려간 최신 상태를 먼저 돌려주는 것이다(방금 저장한 상태를 옛 DB 값으로 읽는 일이 없게).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;
using Core.Util;
using Game.ZoneCommon;

namespace Game.Persistence;

public sealed class WriteBehindPlayerStore : IDisposable
{
    private int _disposed;
    [ThreadStatic] private static int _commitObserverDepth;

    private static void RejectObserverReentry()
    {
        if (_commitObserverDepth != 0) throw new InvalidOperationException("Commit observers must not reenter player store mutation or drain APIs.");
    }
    private readonly object _asyncGate = new object();
    private readonly Channel<JournalRequest>? _journalQueue;
    private readonly Task? _journalPump;
    private readonly int _shutdownTimeoutMs;
    private readonly int _journalOutageRetries;
    private readonly int _journalRetryBackoffMs;
    private int _asyncPending;
    private sealed record JournalRequest(PlayerState State, Guid TransferId, bool Release, TaskCompletionSource<bool> Completion);
    public int AsyncJournalPending => Volatile.Read(ref _asyncPending);
    // Compatibility alias; now includes ordinary journal requests.
    public int AsyncOwnedPending => AsyncJournalPending;
    private readonly SemaphoreSlim _durableGate = new SemaphoreSlim(1, 1);
    private readonly DurableOperationJournal? _journal;
    private int _durableFault;
    public bool IsFaulted => Volatile.Read(ref _durableFault) != 0 || (_worker?.HasDataLoss ?? false);
    private long _durableSaved;
    private readonly IPlayerStore _inner;
    private readonly WriteBehindWorker<ulong, PlayerState>? _worker;
    private long _journalFailedRequests;
    private long _journalLastFlushMs;
    private long _journalMaxFlushMs;
    public long JournalFailedRequests => Interlocked.Read(ref _journalFailedRequests);

    public WriteBehindPlayerStore(IPlayerStore inner, int flushIntervalMs = 1000, int batchSize = 100, int maxAttempts = 5, int shutdownTimeoutMs = 10000, int retryBackoffMs = 1000, string journalPath = "", int ownedQueueCapacity = 256, int journalOutageRetries = 5, int journalRetryBackoffMs = 1000)
    {
        if (ownedQueueCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(ownedQueueCapacity));
        if (shutdownTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(shutdownTimeoutMs));
        if (journalOutageRetries < 0 || journalOutageRetries > 20) throw new ArgumentOutOfRangeException(nameof(journalOutageRetries));
        if (journalRetryBackoffMs < 1 || journalRetryBackoffMs > 30000) throw new ArgumentOutOfRangeException(nameof(journalRetryBackoffMs));
        _shutdownTimeoutMs = shutdownTimeoutMs;
        _journalOutageRetries = journalOutageRetries;
        _journalRetryBackoffMs = journalRetryBackoffMs;
        _inner = inner;
        if (!string.IsNullOrWhiteSpace(journalPath))
        {
            _journal = new DurableOperationJournal(journalPath);
            try { ReplayJournalAsync().GetAwaiter().GetResult(); }
            catch { _journal.Dispose(); throw; }
        }
        if (_journal == null)
        {
            _worker = new WriteBehindWorker<ulong, PlayerState>("PlayerStore",
                (items, ct) => SaveBatchCheckedAsync(items.Select(kv => kv.Value).ToList(), ct).GetAwaiter().GetResult(),
                (key, state, ct) => SaveCheckedAsync(state, ct).GetAwaiter().GetResult(),
                flushIntervalMs, batchSize, maxAttempts, shutdownTimeoutMs, retryBackoffMs, isOutage: IsOutage, compareVersion: PlayerState.CompareVersion);
        }
        if (_journal != null)
        {
            _journalQueue = Channel.CreateBounded<JournalRequest>(new BoundedChannelOptions(ownedQueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = false });
            _journalPump = Task.Run(ProcessJournalQueueAsync);
        }
    }

    // Notification is observational: subscriber failures must not retry a committed write.
    // Runs on the saving thread; subscribers must not block or call Flush/Dispose.
    public event Action<ZoneStateSaveAck>? SaveCommitted;
    // Live owned requests only; startup replay has no subscribers. Not a durable receipt queue.
    public event Action<ZoneOwnedSaveAck>? OwnedSaveCommitted;

    private void NotifyOwnedCommitted(JournalRequest request)
    {
        Action<ZoneOwnedSaveAck>? handlers = OwnedSaveCommitted;
        if (handlers == null) return;
        ZoneOwnedSaveAck ack = new ZoneOwnedSaveAck { CharId = request.State.CharId, OwnershipEpoch = request.State.OwnershipEpoch, SaveRevision = request.State.SaveRevision, TransferId = request.TransferId, Release = request.Release };
        foreach (Delegate handler in handlers.GetInvocationList())
        {
            ++_commitObserverDepth;
            try { ((Action<ZoneOwnedSaveAck>)handler)(ack); }
            catch (Exception e) { LogManager.Error("[PlayerStore] owned commit observer failed: {0}", e); }
            finally { --_commitObserverDepth; }
        }
    }

    private void NotifyCommitted(PlayerState state)
    {
        if (state.OwnershipEpoch == 0 || state.SaveRevision == 0) return;
        Action<ZoneStateSaveAck>? handlers = SaveCommitted;
        if (handlers == null) return;
        ZoneStateSaveAck ack = new ZoneStateSaveAck { CharId = state.CharId, OwnershipEpoch = state.OwnershipEpoch, SaveRevision = state.SaveRevision };
        foreach (Delegate handler in handlers.GetInvocationList())
        {
            ++_commitObserverDepth;
            try { ((Action<ZoneStateSaveAck>)handler)(ack); }
            catch (Exception e) { LogManager.Error("[PlayerStore] commit observer failed: {0}", e); }
            finally { --_commitObserverDepth; }
        }
    }

    // A rejected version must never be treated as a successful worker or journal write.
    private void ValidateResult(PlayerState state, PlayerSaveResult result)
    {
        bool accepted = result == PlayerSaveResult.Applied || (state.OwnershipEpoch == 0 && state.SaveRevision == 0 && result == PlayerSaveResult.Unchanged) || (state.OwnershipEpoch != 0 && state.SaveRevision != 0 && result == PlayerSaveResult.DuplicateVersion);
        if (accepted) return;
        Volatile.Write(ref _durableFault, 1);
        throw new InvalidOperationException($"Player save rejected: charId={state.CharId}, epoch={state.OwnershipEpoch}, revision={state.SaveRevision}, result={result}.");
    }

    private async Task SaveCheckedAsync(PlayerState state, CancellationToken ct)
    {
        if (_inner is IPlayerSaveResultStore resultStore)
        {
            ValidateResult(state, await resultStore.SaveWithResultAsync(state, ct).ConfigureAwait(false));
            NotifyCommitted(state);
            return;
        }
        await _inner.SaveAsync(state, ct).ConfigureAwait(false);
    }

    private async Task SaveBatchCheckedAsync(IReadOnlyList<PlayerState> states, CancellationToken ct)
    {
        if (_inner is not IPlayerSaveResultStore resultStore)
        {
            await _inner.SaveBatchAsync(states, ct).ConfigureAwait(false);
            return;
        }
        IReadOnlyDictionary<ulong, PlayerSaveResult> results = await resultStore.SaveBatchWithResultsAsync(states, ct).ConfigureAwait(false);
        foreach (PlayerState state in states)
        {
            if (!results.TryGetValue(state.CharId, out PlayerSaveResult result))
            {
                Volatile.Write(ref _durableFault, 1);
                throw new InvalidOperationException($"Missing player save result: charId={state.CharId}.");
            }
            ValidateResult(state, result);
        }
        foreach (PlayerState state in states)
            NotifyCommitted(state);
    }

    /// <summary>서킷 브레이커가 열려 저장소에 접속하지 않은 것은 실패 횟수에 세지 않는다(저장소가 돌아올 때까지 대기열에 둔다).</summary>
    private static bool IsOutage(Exception e) => e is CircuitOpenException;

    /// <summary>아직 내려 쓰지 못한 캐릭터 수.</summary>
    public int Pending => _journal == null ? _worker!.Pending : Math.Max(_journal.PendingCount, AsyncOwnedPending);
    public long Saved => _journal == null ? _worker!.Saved : Interlocked.Read(ref _durableSaved);
    public long FailedBatches => _worker?.FailedBatches ?? 0;
    public long Dropped => _worker?.Dropped ?? 0;
    /// <summary>가장 최근 한 번 내려 쓰는 데 걸린 시간(ms)과 지금까지의 최대.</summary>
    public long LastFlushMs => _worker?.LastFlushMs ?? Interlocked.Read(ref _journalLastFlushMs);
    public long MaxFlushMs => _worker?.MaxFlushMs ?? Interlocked.Read(ref _journalMaxFlushMs);

    /// <summary>메모리 모드는 병합 대기열에 등록한다. Journal 모드는 저장 완료까지 기다린다. false는 저장 미확정 또는 등록 거부를 뜻한다.</summary>
    public bool Enqueue(PlayerState state)
    {
        RejectObserverReentry();
        if (state.CharId == 0) throw new ArgumentException("Invalid character snapshot.");
        if (Volatile.Read(ref _disposed) != 0 || IsFaulted) return false;
        if (_journal == null) return _worker!.Enqueue(state.CharId, PlayerStateCopy.Clone(state));
        return EnqueueJournalAsync(state).GetAwaiter().GetResult();
    }

    // Ordinary journal saves share the same FIFO as owned saves. Completion means
    // replay finished, not merely that the snapshot entered the memory queue.
    public Task<bool> EnqueueJournalAsync(PlayerState state, CancellationToken ct = default)
    {
        RejectObserverReentry();
        ct.ThrowIfCancellationRequested();
        if (state.CharId == 0) throw new ArgumentException("Invalid character snapshot.");
        if (_journal == null) throw new NotSupportedException("Journal saves require a durable journal.");
        return SubmitJournalRequest(state, Guid.Empty, false, ct);
    }

    // False means not accepted or not confirmed; never interpret it as proof of rollback.
    // Cancellation is admission-only. Once accepted, the request must reach a terminal result.
    // Producers must serialize phase changes and must not mix ordinary journal writes with owned writes for the same character.
    public Task<bool> EnqueueOwnedAsync(PlayerState state, Guid transferId, bool release, CancellationToken ct = default)
    {
        RejectObserverReentry();
        ct.ThrowIfCancellationRequested();
        if (state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision == 0 || transferId == Guid.Empty || state.Interim == release)
            throw new ArgumentException("Invalid owned snapshot.");
        if (_journalQueue == null || _inner is not IDurablePlayerOwnershipStore) throw new NotSupportedException("Owned saves require a durable journal and ownership store.");
        return SubmitJournalRequest(state, transferId, release, ct);
    }

    private Task<bool> SubmitJournalRequest(PlayerState state, Guid transferId, bool release, CancellationToken ct)
    {
        lock (_asyncGate)
        {
            ct.ThrowIfCancellationRequested();
            if (_disposed != 0 || IsFaulted) return Task.FromResult(false);
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var request = new JournalRequest(PlayerStateCopy.Clone(state), transferId, release, completion);
            Interlocked.Increment(ref _asyncPending);
            if (!_journalQueue!.Writer.TryWrite(request))
            {
                Interlocked.Decrement(ref _asyncPending);
                return Task.FromResult(false);
            }
            return completion.Task;
        }
    }

    private async Task ProcessJournalQueueAsync()
    {
        await foreach (JournalRequest request in _journalQueue!.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            bool result = false;
            long started = Stopwatch.GetTimestamp();
            try
            {
                result = await PersistJournalRequestAsync(request.State, request.TransferId, request.Release).ConfigureAwait(false);
                if (result && request.TransferId != Guid.Empty) NotifyOwnedCommitted(request);
            }
            catch (Exception e)
            {
                Volatile.Write(ref _durableFault, 1);
                LogManager.Error("[PlayerStore] async journal save failed: {0}", e);
            }
            finally
            {
                long elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Interlocked.Exchange(ref _journalLastFlushMs, elapsed);
                // Single journal consumer owns the maximum update.
                if (elapsed > Interlocked.Read(ref _journalMaxFlushMs))
                    Interlocked.Exchange(ref _journalMaxFlushMs, elapsed);
                if (!result) Interlocked.Increment(ref _journalFailedRequests);
                lock (_asyncGate)
                {
                    Interlocked.Decrement(ref _asyncPending);
                    request.Completion.TrySetResult(result);
                    Monitor.PulseAll(_asyncGate);
                }
            }
        }
    }

    private bool DrainJournalQueue(int timeoutMs)
    {
        if (timeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
        long start = Environment.TickCount64;
        lock (_asyncGate)
        {
            while (_asyncPending != 0)
            {
                if (IsFaulted) return false;
                long remaining = timeoutMs - (Environment.TickCount64 - start);
                if (remaining <= 0) return false;
                Monitor.Wait(_asyncGate, (int)remaining);
            }
            return !IsFaulted;
        }
    }

    // Owned saves deliberately bypass the coalescing worker. FIFO journal order
    // preserves release operations. Caller must serialize phase changes and producers.
    public bool EnqueueOwned(PlayerState state, Guid transferId, bool release) => EnqueueOwnedAsync(state, transferId, release).GetAwaiter().GetResult();

    private async Task<bool> PersistJournalRequestAsync(PlayerState state, Guid transferId, bool release)
    {
        if (_journal == null) throw new NotSupportedException("Journal required.");
        await _durableGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsFaulted) return false;
            try
            {
                // Keep both existing journal formats readable across upgrades.
                bool owned = transferId != Guid.Empty;
                byte[] payload = new byte[ZoneStateSave.PacketSize + (owned ? 17 : 0)];
                if (owned)
                {
                    payload[0] = release ? (byte)1 : (byte)0;
                    transferId.TryWriteBytes(payload.AsSpan(1, 16));
                }
                new ZoneStateSave { State = state }.Write(payload.AsSpan(owned ? 17 : 0));
                _journal.Enqueue(Guid.NewGuid(), payload);
                await ReplayJournalAsync().ConfigureAwait(false);
                return true;
            }
            catch (Exception e)
            {
                Volatile.Write(ref _durableFault, 1);
                LogManager.Error("[PlayerStore] journal save failed; admission blocked: {0}", e);
                return false;
            }
        }
        finally { _durableGate.Release(); }
    }

    private async Task ReplayOwnedAsync(ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        byte flag = payload.Span[0];
        Guid transferId = new Guid(payload.Span.Slice(1, 16));
        if (flag > 1 || transferId == Guid.Empty || !ZoneStateSave.TryRead(payload.Span.Slice(17), out ZoneStateSave save) || save.State.CharId == 0 || save.State.OwnershipEpoch == 0 || save.State.SaveRevision == 0 || save.State.Interim == (flag == 1))
            throw new System.IO.InvalidDataException("Invalid owned journal record.");
        if (_inner is not IDurablePlayerOwnershipStore owned)
            throw new NotSupportedException("Owned journal requires an ownership store.");
        ValidateResult(save.State, await owned.SaveOwnedAsync(save.State, transferId, flag == 1, ct).ConfigureAwait(false));
        // Owned commits must never publish a legacy ACK. The live queue publishes the transfer-aware receipt after replay.
    }

    private async Task ReplayJournalAsync()
    {
        int failures = 0;
        while (true)
        {
            try
            {
                if (!await _journal!.ReplayOneAsync(ReplayEntryAsync).ConfigureAwait(false)) break;
                Interlocked.Increment(ref _durableSaved);
                failures = 0;
            }
            catch (CircuitOpenException) when (failures < _journalOutageRetries)
            {
                // Only explicit circuit rejection is retried. Never append the request again.
                int ceiling = (int)Math.Min(30000L, (long)_journalRetryBackoffMs << Math.Min(failures++, 20));
                await Task.Delay(Random.Shared.Next(Math.Max(1, ceiling / 2), ceiling + 1)).ConfigureAwait(false);
            }
        }
        _journal.TryResetDrained();
    }

    private Task ReplayEntryAsync(Guid id, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        if (payload.Length == ZoneStateSave.PacketSize + 17) return ReplayOwnedAsync(payload, ct);
        if (!ZoneStateSave.TryRead(payload.Span, out ZoneStateSave save) || save.State.CharId == 0)
            throw new System.IO.InvalidDataException("Invalid player journal record.");
        return SaveCheckedAsync(save.State, ct);
    }

    /// <summary>캐릭터 상태를 읽는다. 대기열에 더 새 상태가 있으면 그것을, 아니면 저장소에서 읽는다. 저장소 읽기 실패는 예외로 전달한다.</summary>
    public async Task<PlayerState?> LoadAsync(ulong charId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(WriteBehindPlayerStore));
        if (IsFaulted) throw new InvalidOperationException("Player store is faulted.");
        if (_worker != null && _worker.TryGetPending(charId, out PlayerState? pending))
            return PlayerStateCopy.Clone(pending);
        PlayerState? loaded = await _inner.LoadAsync(charId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(WriteBehindPlayerStore));
        if (IsFaulted) throw new InvalidOperationException("Player store is faulted.");
        // A save may have been queued while the database read was in progress.
        if (_worker != null && _worker.TryGetPending(charId, out PlayerState? latest))
            return PlayerStateCopy.Clone(latest);
        return loaded;
    }

    /// <summary>대기 중인 것을 모두 내려 쓸 때까지(또는 제한 시간까지) 기다린다. 다 내려 썼으면 true.</summary>
    public bool Flush(int timeoutMs)
    {
        RejectObserverReentry();
        return _journal == null ? !IsFaulted && _worker!.FlushWithoutLoss(timeoutMs) : FlushCharacter(0, timeoutMs);
    }

    /// <summary>Wait for a character to drain; caller must stop producers first. Not a database application acknowledgement.</summary>
    public bool FlushCharacter(ulong charId, int timeoutMs)
    {
        RejectObserverReentry();
        if (timeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
        if (Volatile.Read(ref _disposed) != 0 || IsFaulted) return false;
        if (_journal == null) return _worker!.FlushKeyWithoutLoss(charId, timeoutMs);
        long start = Environment.TickCount64;
        if (!DrainJournalQueue(timeoutMs)) return false;
        int remaining = (int)Math.Max(0, timeoutMs - (Environment.TickCount64 - start));
        if (!_durableGate.Wait(remaining)) return false;
        try { return _disposed == 0 && !IsFaulted && AsyncOwnedPending == 0 && _journal.PendingCount == 0; }
        finally { _durableGate.Release(); }
    }

    /// <summary>Read persisted state only, bypassing queued and in-flight snapshots. This does not fence producers.</summary>
    public async Task<PlayerState?> LoadCommittedAsync(ulong charId, CancellationToken ct)
    {
        if (charId == 0) throw new ArgumentOutOfRangeException(nameof(charId));
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(WriteBehindPlayerStore));
        if (IsFaulted) throw new InvalidOperationException("Player store is faulted.");
        PlayerState? state = await _inner.LoadAsync(charId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(WriteBehindPlayerStore));
        if (IsFaulted) throw new InvalidOperationException("Player store is faulted.");
        if (state != null && state.CharId != charId) throw new InvalidOperationException("Unexpected character state.");
        return state;
    }

    /// <summary>Acquire only from an existing committed snapshot. Caller must fence producers and serialize admission and disposal.</summary>
    public async Task<PlayerState?> TryAcquireCommittedStateAsync(ulong charId, ulong expectedEpoch, ulong expectedRevision, int drainTimeoutMs, CancellationToken ct)
    {
        if (!SupportsOwnership) throw new NotSupportedException("Versioned ownership requires a result-aware store.");
        if (!FlushCharacter(charId, drainTimeoutMs)) return null;
        PlayerState? state = await LoadCommittedAsync(charId, ct).ConfigureAwait(false);
        if (state == null || state.OwnershipEpoch != expectedEpoch || state.SaveRevision != expectedRevision) return null;
        PlayerState restored = PlayerStateCopy.Clone(state);
        ulong? epoch = await TryAcquireOwnershipAsync(charId, expectedEpoch, expectedRevision, drainTimeoutMs, ct).ConfigureAwait(false);
        if (!epoch.HasValue) return null;
        restored.OwnershipEpoch = epoch.Value;
        restored.SaveRevision = 0;
        restored.Interim = false;
        return restored;
    }

    /// <summary>True when the backend supports durable ownership, even without a journal.</summary>
    public bool HasDurableOwnershipBackend => _inner is IDurablePlayerOwnershipStore;

    // Admission guard also works when the journal is disabled. Managed characters
    // must never fall through to the legacy save path.
    public async Task<PlayerOwnershipSnapshot?> LoadOwnershipForAdmissionAsync(ulong charId, CancellationToken ct)
    {
        if (charId == 0) throw new ArgumentOutOfRangeException(nameof(charId));
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(WriteBehindPlayerStore));
        if (IsFaulted) throw new InvalidOperationException("Player store is faulted.");
        if (_inner is not IDurablePlayerOwnershipStore owned) throw new NotSupportedException();
        PlayerOwnershipSnapshot? snapshot = await owned.LoadOwnershipAsync(charId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0 || IsFaulted) throw new InvalidOperationException("Player store unavailable.");
        if (snapshot != null && (snapshot.CharId != charId || snapshot.TransferId == Guid.Empty || !Enum.IsDefined(snapshot.Phase))) throw new InvalidOperationException("Invalid ownership metadata.");
        return snapshot;
    }

    public bool SupportsDurableOwnership => _journalQueue != null && _inner is IDurablePlayerOwnershipStore;

    /// <summary>Read ownership metadata only. This is not a reservation or a producer fence.</summary>
    public Task<PlayerOwnershipSnapshot?> LoadOwnershipAsync(ulong charId, CancellationToken ct)
    {
        if (!SupportsDurableOwnership) throw new NotSupportedException("Durable ownership requires a journal and ownership store.");
        return LoadOwnershipForAdmissionAsync(charId, ct);
    }

    // Caller must fence previous producers and serialize reservation with shutdown.
    // A null result is not permission to expose a character to a zone.
    public async Task<PlayerOwnershipSnapshot?> ReserveDurableOwnershipAsync(PlayerOwnershipSnapshot released, Guid transferId, int drainTimeoutMs, CancellationToken ct)
    {
        RejectObserverReentry();
        ArgumentNullException.ThrowIfNull(released);
        if (released.CharId == 0 || released.TransferId == Guid.Empty || transferId == Guid.Empty || transferId == released.TransferId || released.Phase != PlayerOwnershipPhase.Released || (released.OwnershipEpoch == 0 && released.SaveRevision != 0)) throw new ArgumentException("Invalid released ownership or transfer identity.");
        if (drainTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(drainTimeoutMs));
        ulong next = checked(released.OwnershipEpoch + 1);
        ct.ThrowIfCancellationRequested();
        if (!SupportsDurableOwnership || _inner is not IDurablePlayerOwnershipStore owned) throw new NotSupportedException("Durable ownership requires a journal and ownership store.");
        if (!FlushCharacter(released.CharId, drainTimeoutMs)) return null;
        ct.ThrowIfCancellationRequested();
        try
        {
            ulong? epoch = await owned.ReserveAsync(released.CharId, released.OwnershipEpoch, released.SaveRevision, transferId, ct).ConfigureAwait(false);
            if (!epoch.HasValue) return null;
            if (epoch.Value != next) throw new InvalidOperationException("Unexpected reserved epoch.");
            PlayerOwnershipSnapshot? actual = await LoadOwnershipAsync(released.CharId, ct).ConfigureAwait(false);
            if (actual == null || actual.OwnershipEpoch != next || actual.SaveRevision != 0 || actual.TransferId != transferId || actual.Phase != PlayerOwnershipPhase.Reserved) throw new InvalidOperationException("Reservation verification failed.");
            return actual;
        }
        catch
        {
            // Commit outcome may be unknown; require reconciliation before further writes.
            Volatile.Write(ref _durableFault, 1);
            throw;
        }
    }

    /// <summary>Load a committed restore payload for the exact unexposed reservation. Caller must serialize ownership transitions and fence producers.</summary>
    public async Task<PlayerState?> LoadReservedRestoreAsync(PlayerOwnershipSnapshot reserved, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reserved);
        if (reserved.CharId == 0 || reserved.OwnershipEpoch == 0 || reserved.SaveRevision != 0 || reserved.TransferId == Guid.Empty || reserved.Phase != PlayerOwnershipPhase.Reserved) throw new ArgumentException("Invalid restore reservation.");
        if (await LoadOwnershipAsync(reserved.CharId, ct).ConfigureAwait(false) != reserved) return null;
        PlayerState? state = await LoadCommittedAsync(reserved.CharId, ct).ConfigureAwait(false);
        if (state == null || state.OwnershipEpoch != reserved.OwnershipEpoch || state.SaveRevision != 0) return null;
        if (await LoadOwnershipAsync(reserved.CharId, ct).ConfigureAwait(false) != reserved) return null;
        PlayerState restored = PlayerStateCopy.Clone(state);
        restored.Interim = false;
        return restored;
    }

    // Prepare a wire payload before committing Restoring. No gameplay authorization is granted.
    // Caller must serialize admission, dispatch and shutdown; ambiguous delivery requires reconciliation.
    public async Task<ZoneOwnedRestore?> PrepareOwnedRestoreAsync(PlayerOwnershipSnapshot reserved, int drainTimeoutMs, CancellationToken ct)
    {
        RejectObserverReentry();
        if (drainTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(drainTimeoutMs));
        PlayerState? state = await LoadReservedRestoreAsync(reserved, ct).ConfigureAwait(false);
        if (state == null) return null;
        ZoneOwnedRestore packet = new ZoneOwnedRestore { State = state, TransferId = reserved.TransferId };
        // Validate serialization before changing durable metadata.
        byte[] buffer = new byte[ZoneOwnedRestore.PacketSize];
        if (packet.Write(buffer) != buffer.Length) throw new InvalidOperationException("Invalid restore packet size.");
        PlayerOwnershipSnapshot? restoring = await TransitionDurableOwnershipAsync(reserved, PlayerOwnershipPhase.Restoring, drainTimeoutMs, ct).ConfigureAwait(false);
        if (restoring == null) return null;
        return packet;
    }

    // Caller must fence producers and serialize transitions with admission and disposal.
    // A successful transition is DB metadata only, not proof of zone delivery.
    public async Task<PlayerOwnershipSnapshot?> TransitionDurableOwnershipAsync(PlayerOwnershipSnapshot expected, PlayerOwnershipPhase next, int drainTimeoutMs, CancellationToken ct)
    {
        RejectObserverReentry();
        ArgumentNullException.ThrowIfNull(expected);
        if (expected.CharId == 0 || expected.OwnershipEpoch == 0 || expected.TransferId == Guid.Empty) throw new ArgumentException("Invalid ownership identity.");
        bool allowed = (expected.Phase, next) is (PlayerOwnershipPhase.Reserved, PlayerOwnershipPhase.Restoring) or (PlayerOwnershipPhase.Restoring, PlayerOwnershipPhase.Active) or (PlayerOwnershipPhase.Active, PlayerOwnershipPhase.Releasing);
        if (!allowed) throw new ArgumentException("Invalid ownership transition.");
        if (expected.Phase != PlayerOwnershipPhase.Active && expected.SaveRevision != 0) throw new ArgumentException("Invalid pre-activation revision.");
        if (drainTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(drainTimeoutMs));
        ct.ThrowIfCancellationRequested();
        if (!SupportsDurableOwnership || _inner is not IDurablePlayerOwnershipStore owned) throw new NotSupportedException("Durable ownership requires a journal and ownership store.");
        if (!FlushCharacter(expected.CharId, drainTimeoutMs)) return null;
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!await owned.TransitionAsync(expected.CharId, expected.OwnershipEpoch, expected.SaveRevision, expected.TransferId, expected.Phase, next, ct).ConfigureAwait(false)) return null;
            PlayerOwnershipSnapshot? actual = await LoadOwnershipAsync(expected.CharId, ct).ConfigureAwait(false);
            if (actual != (expected with { Phase = next })) throw new InvalidOperationException("Ownership transition verification failed.");
            return actual;
        }
        catch
        {
            Volatile.Write(ref _durableFault, 1);
            throw;
        }
    }

    // Only for a reservation whose restore packet has never been attempted.
    public Task<bool> ReleaseUndispatchedOwnershipAsync(PlayerOwnershipSnapshot reserved, CancellationToken ct)
        => ReleaseUnadmittedOwnershipAsync(reserved, false, ct);

    // Caller must have received an exact cancellation ACK and never attempted entry.
    public Task<bool> ReleaseCancelledOwnershipAsync(PlayerOwnershipSnapshot reserved, CancellationToken ct)
        => ReleaseUnadmittedOwnershipAsync(reserved, true, ct);

    private async Task<bool> ReleaseUnadmittedOwnershipAsync(PlayerOwnershipSnapshot reserved, bool cancellationConfirmed, CancellationToken ct)
    {
        RejectObserverReentry();
        if (reserved.Phase != PlayerOwnershipPhase.Reserved || reserved.SaveRevision != 0 || reserved.OwnershipEpoch == 0 || reserved.CharId == 0 || reserved.TransferId == Guid.Empty)
            throw new ArgumentException("Invalid undispatched reservation.");
        if (!SupportsDurableOwnership || IsFaulted || _inner is not IDurablePlayerOwnershipStore owned) return false;
        if (!FlushCharacter(reserved.CharId, 2000)) return false;
        try
        {
            var current = await LoadOwnershipAsync(reserved.CharId, ct).ConfigureAwait(false);
            if (current == null || current != (reserved with { Phase = current.Phase })) return false;
            if (current.Phase == PlayerOwnershipPhase.Released) return true;
            if (current.Phase is not (PlayerOwnershipPhase.Reserved or PlayerOwnershipPhase.Restoring) && !(cancellationConfirmed && current.Phase == PlayerOwnershipPhase.Active)) return false;
            if (!await owned.TransitionAsync(current.CharId, current.OwnershipEpoch, 0, current.TransferId, current.Phase, PlayerOwnershipPhase.Released, ct).ConfigureAwait(false)) return false;
            return await LoadOwnershipAsync(current.CharId, ct).ConfigureAwait(false) == (current with { Phase = PlayerOwnershipPhase.Released });
        }
        catch
        {
            Volatile.Write(ref _durableFault, 1);
            throw;
        }
    }

    public bool SupportsFinalSaveReceipts => _inner is IFinalSaveReceiptStore;

    // Read-only evidence; never clears a fault or authorizes a new owner.
    public async Task<bool> HasCommittedFinalAsync(PlayerState state, Guid transferId, CancellationToken ct)
    {
        if (_inner is not IFinalSaveReceiptStore receipts || Volatile.Read(ref _disposed) != 0) return false;
        PlayerState snapshot = PlayerStateCopy.Clone(state);
        ct.ThrowIfCancellationRequested();
        bool committed = await receipts.HasCommittedFinalAsync(snapshot, transferId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return committed && Volatile.Read(ref _disposed) == 0;
    }

    // Caller must stop interim producers and serialize finalization for this transfer.
    // A failed or cancelled operation is not proof that ownership was released.
    public async Task<bool> FinalizeOwnedAsync(PlayerState state, Guid transferId, int drainTimeoutMs, CancellationToken ct)
    {
        RejectObserverReentry();
        ArgumentNullException.ThrowIfNull(state);
        if (state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision == 0 || state.Interim || transferId == Guid.Empty) throw new ArgumentException("Invalid final snapshot.");
        if (drainTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(drainTimeoutMs));
        if (!SupportsDurableOwnership) throw new NotSupportedException();
        state = PlayerStateCopy.Clone(state);
        ct.ThrowIfCancellationRequested();
        if (!FlushCharacter(state.CharId, drainTimeoutMs)) return false;
        var current = await LoadOwnershipAsync(state.CharId, ct).ConfigureAwait(false);
        if (current == null || current.OwnershipEpoch != state.OwnershipEpoch || current.TransferId != transferId) return false;
        if (current.Phase == PlayerOwnershipPhase.Released)
            return current.SaveRevision == state.SaveRevision && await HasCommittedFinalAsync(state, transferId, ct).ConfigureAwait(false);
        if (current.SaveRevision >= state.SaveRevision) return false;
        if (current.Phase == PlayerOwnershipPhase.Active)
        {
            current = await TransitionDurableOwnershipAsync(current, PlayerOwnershipPhase.Releasing, drainTimeoutMs, ct).ConfigureAwait(false);
            if (current == null) return false;
        }
        if (current.Phase != PlayerOwnershipPhase.Releasing) return false;
        if (!await EnqueueOwnedAsync(state, transferId, true, ct).ConfigureAwait(false)) return false;
        // Once admitted, confirm the committed result even if the caller cancelled.
        var released = await LoadOwnershipAsync(state.CharId, CancellationToken.None).ConfigureAwait(false);
        return released == (current with { Phase = PlayerOwnershipPhase.Released, SaveRevision = state.SaveRevision })
            && await HasCommittedFinalAsync(state, transferId, CancellationToken.None).ConfigureAwait(false);
    }

    public bool SupportsOwnership => _inner is IPlayerOwnershipStore && _inner is IPlayerSaveResultStore;

    // Caller must fence all producers and serialize admission/disposal for this character.
    // Drain is not proof of commit: the database CAS checks the exact expected version.
    public async Task<ulong?> TryAcquireOwnershipAsync(ulong charId, ulong expectedEpoch, ulong expectedRevision, int drainTimeoutMs, CancellationToken ct)
    {
        if (charId == 0) throw new ArgumentOutOfRangeException(nameof(charId));
        if (drainTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(drainTimeoutMs));
        if (expectedEpoch == 0 && expectedRevision != 0) throw new ArgumentException("Invalid legacy version.");
        ulong next = checked(expectedEpoch + 1);
        ct.ThrowIfCancellationRequested();
        if (!SupportsOwnership || _inner is not IPlayerOwnershipStore ownership) throw new NotSupportedException("Versioned ownership requires a result-aware store.");
        if (!FlushCharacter(charId, drainTimeoutMs)) return null;
        ct.ThrowIfCancellationRequested();
        try
        {
            ulong? acquired = await ownership.TryAcquireOwnershipAsync(charId, expectedEpoch, expectedRevision, ct).ConfigureAwait(false);
            if (acquired.HasValue && acquired.Value != next) throw new InvalidOperationException("Unexpected ownership epoch.");
            if (IsFaulted || Volatile.Read(ref _disposed) != 0) return null;
            return acquired;
        }
        catch
        {
            // A failed or canceled CAS may already have committed. Never retry blindly.
            Volatile.Write(ref _durableFault, 1);
            throw;
        }
    }

    public void Dispose()
    {
        RejectObserverReentry();
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        lock (_asyncGate) _journalQueue?.Writer.TryComplete();
        if (_journalPump != null && !_journalPump.Wait(_shutdownTimeoutMs))
        {
            LogManager.Error("[PlayerStore] journal queue still draining; deferring disposal.");
            _ = _journalPump.ContinueWith(_ => DisposeResources(), TaskScheduler.Default);
            return;
        }
        DisposeResources();
    }

    private void DisposeResources()
    {
        _durableGate.Wait();
        try { _journal?.Dispose(); }
        finally { _durableGate.Release(); }
        _worker?.Dispose();
        if (_worker == null || _worker.IsStopped)
        {
            (_inner as IDisposable)?.Dispose();
            return;
        }
        LogManager.Error("[PlayerStore] worker still running; deferring database disposal.");
        new Thread(() =>
        {
            while (!_worker!.IsStopped)
                Thread.Sleep(100);
            try { (_inner as IDisposable)?.Dispose(); }
            catch (Exception e) { LogManager.Error("[PlayerStore] deferred disposal failed: {0}", e); }
        }) { IsBackground = true, Name = "PlayerStoreDispose" }.Start();
    }
}
