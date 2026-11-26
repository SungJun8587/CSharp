// 존 입력 큐: 상한이 찬 뒤에도 제어 작업(PostControl)은 받아 처리하고, 일반 작업(Post)만 거부하는지 시험한다.
using System;
using System.Threading;
using Game.ZoneCore;

namespace Game.AccountTests;

internal static class ZoneInboxTests
{
    public static void Run()
    {
        using Zone zone = new Zone(new ZoneConfig { ZoneId = 1, TickIntervalMs = 10, MaxInboxSize = 3 });
        Program.Check("입력 큐 시험: 존 시작", zone.Start());

        using ManualResetEventSlim entered = new ManualResetEventSlim(false), release = new ManualResetEventSlim(false);
        zone.Post(z => { entered.Set(); release.Wait(5000); });      // 존 스레드를 붙들어 둔다
        Program.Check("입력 큐 시험: 존 스레드가 작업을 잡았다", entered.Wait(3000));

        int ran = 0, controlRan = 0;
        int accepted = 0;
        for (int i = 0; i < 10; ++i)
            if (zone.Post(z => Interlocked.Increment(ref ran))) ++accepted;
        Program.Check("일반 작업은 상한(3)까지만 받는다", accepted == 3);

        bool c1 = zone.PostControl(z => Interlocked.Increment(ref controlRan));
        bool c2 = zone.PostControl(z => Interlocked.Increment(ref controlRan));
        Program.Check("제어 작업은 상한이 차도 받는다", c1 && c2);

        release.Set();
        long end = Environment.TickCount64 + 3000;
        while ((Volatile.Read(ref ran) != 3 || Volatile.Read(ref controlRan) != 2) && Environment.TickCount64 < end)
            Thread.Sleep(5);
        Program.Check("받은 작업은 모두 실행된다", Volatile.Read(ref ran) == 3 && Volatile.Read(ref controlRan) == 2);

        // 처리가 끝나 대기 수가 0으로 돌아와야 다시 일반 작업을 받는다(제어 작업이 카운터를 어긋나게 하지 않는다)
        int after = 0;
        for (int i = 0; i < 3; ++i)
            if (zone.Post(z => { })) ++after;
        Program.Check("제어 작업 뒤에도 대기 카운터가 맞아 일반 작업을 다시 받는다", after == 3);

        zone.Stop();
        Program.Check("정지한 존은 제어 작업도 거부한다", !zone.PostControl(z => { }));
    }
}
