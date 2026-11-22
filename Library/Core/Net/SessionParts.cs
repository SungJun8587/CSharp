using System;
using System.Threading;
using Core.Util;

namespace Core.Net;

/// <summary>
/// 세션의 직렬 잡 큐 상태(지연 생성 / 외부 큐 연결 / 종료 시 소유한 큐만 닫기). Session 과 TlsSession 이 함께 쓴다.
/// 세션 객체의 필드로 두는 가변 struct 라서 readonly 로 선언하면 안 된다.
/// </summary>
internal struct SessionJobs
{
    private JobQueue? _jobs;
    private bool _owned;

    /// <summary>
    /// 처음 접근할 때 큐를 만든다. finalized 는 세션의 종료 정리 플래그(만든 직후에 읽어야 하므로 ref 로 받는다):
    /// 이미 정리가 끝난 뒤에 처음 접근했다면 만든 큐를 바로 닫는다.
    /// </summary>
    public JobQueue Get(ref int finalized)
    {
        JobQueue? queue = Volatile.Read(ref _jobs);
        if (queue != null)
            return queue;

        var created = new JobQueue();
        queue = Interlocked.CompareExchange(ref _jobs, created, null);
        if (queue != null)
            return queue;

        _owned = true;

        if (Volatile.Read(ref finalized) != 0)
            created.Close();

        return created;
    }

    /// <summary>외부(공유) 큐를 지정한다. 외부 큐는 세션이 끝나도 닫지 않는다. 이미 지정/사용했다면 InvalidOperationException.</summary>
    public void Attach(JobQueue queue)
    {
        if (queue == null)
            throw new ArgumentNullException(nameof(queue));

        if (Interlocked.CompareExchange(ref _jobs, queue, null) != null)
            throw new InvalidOperationException("이미 잡 큐가 지정되었거나 Jobs 가 사용되었습니다.");
    }

    /// <summary>세션이 직접 만든 큐만 닫는다(새 잡은 거부, 이미 들어 있는 잡은 끝까지 실행).</summary>
    public void CloseIfOwned()
    {
        if (_owned)
            Volatile.Read(ref _jobs)?.Close();
    }
}

/// <summary>
/// 유휴 감시 상태: 마지막 활동 시각과 불완전 패킷의 진행 시각(NetClock.NowMs 기준). Session 과 TlsSession 이 함께 쓴다.
/// 세션 객체의 필드로 두는 가변 struct 라서 readonly 로 선언하면 안 된다.
/// </summary>
internal struct SessionIdle
{
    private long _lastActivity;
    private long _lastProgress;
    private volatile bool _hasPartial;

    public void Start(long now)
    {
        Volatile.Write(ref _lastActivity, now);
        Volatile.Write(ref _lastProgress, now);
    }

    /// <summary>수신/송신이 있었음을 기록한다.</summary>
    public void Touch(long now) => Volatile.Write(ref _lastActivity, now);

    /// <summary>
    /// 수신 처리 뒤 호출. 불완전한 패킷이 남아 있으면 '진행 시각'은 패킷이 새로 시작되거나 하나라도 완성될 때(progressed)만 갱신한다.
    /// 한 바이트씩 흘려 보내는 연결은 활동 시각만 갱신되고 진행 시각은 멈추므로 stalled 로 걸러진다.
    /// </summary>
    public void OnRecvProcessed(long now, bool partialLeft, bool progressed)
    {
        if (!partialLeft)
        {
            _hasPartial = false;
            return;
        }

        if (progressed)
            Volatile.Write(ref _lastProgress, now);

        _hasPartial = true;
    }

    /// <summary>활동이 timeoutMs 보다 오래 없었거나, 불완전 패킷이 timeoutMs 보다 오래 진행되지 않았으면 true.</summary>
    public bool IsExpired(long now, int timeoutMs)
    {
        bool idle = now - Volatile.Read(ref _lastActivity) > timeoutMs;
        bool stalled = _hasPartial && now - Volatile.Read(ref _lastProgress) > timeoutMs;
        return idle || stalled;
    }
}
