using System;

namespace Core.Util;

/// <summary>작업 접수 계약. true는 접수만 의미하며 실행 완료를 보장하지 않는다.</summary>
/// <remarks>구현별 실행 순서, 동시성, 백프레셔 및 종료 정책은 다르다. 접수 호출은 블로킹할 수 있다.</remarks>
public interface IWorkExecutor
{
    bool Submit(Action work);
}
