// IAccountStore.cs : 계정/캐릭터 소유 저장소 인터페이스. 캐릭터의 "상태"(체력, 가방 등)는 IPlayerStore 가 맡고, 여기는 누가 어떤 캐릭터를 가졌는지만 안다.
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Game.ZoneCommon;

namespace Game.Persistence;

public sealed class AccountInfo
{
    public ulong AccountId;
    public string Name = "";            // 소문자로 정규화된 이름
    public string PasswordHash = "";    // PasswordHasher 형식
}

public sealed class CharacterInfo
{
    public ulong CharId;
    public ulong AccountId;
    public string Name = "";
    public uint HeroId;
    public uint Level = 1;              // 저장된 상태가 없으면 1
}

/// <summary>캐릭터 만들기 결과. Result 가 Ok 일 때만 Character 가 있다.</summary>
public readonly struct CreateCharacterOutcome
{
    public readonly AccountResult Result;
    public readonly CharacterInfo? Character;
    public CreateCharacterOutcome(AccountResult result, CharacterInfo? character = null) { Result = result; Character = character; }
}

/// <summary>모든 메서드는 실패하면 예외를 던진다("없음"과 "읽기 실패"를 구별해야 한다). 이름 중복 같은 정상적인 거절은 예외가 아니라 반환값으로 알린다.</summary>
public interface IAccountStore
{
    /// <summary>계정을 만든다. 같은 이름(대소문자 무시)이 이미 있으면 0. name 은 호출자가 소문자로 정규화해서 준다.</summary>
    Task<ulong> CreateAccountAsync(string name, string passwordHash, CancellationToken ct);

    Task<AccountInfo?> FindByNameAsync(string name, CancellationToken ct);

    Task<AccountInfo?> GetAsync(ulong accountId, CancellationToken ct);

    /// <summary>로그인 성공 때 해시 반복 횟수를 올려 저장하는 데 쓴다.</summary>
    Task UpdatePasswordHashAsync(ulong accountId, string passwordHash, CancellationToken ct);

    /// <summary>계정의 캐릭터 목록(만든 순서).</summary>
    Task<IReadOnlyList<CharacterInfo>> ListCharactersAsync(ulong accountId, CancellationToken ct);

    /// <summary>캐릭터를 만든다. 계정이 maxChars 명을 이미 가졌으면 CharLimit, 이름(대소문자 무시)이 겹치면 CharNameTaken. 한도 검사와 만들기는 같은 계정에 대해 동시에 일어나도 한도를 넘지 않아야 한다.</summary>
    Task<CreateCharacterOutcome> CreateCharacterAsync(ulong accountId, string name, uint heroId, int maxChars, CancellationToken ct);

    /// <summary>이 계정의 캐릭터를 읽는다. 없거나 다른 계정 것이면 null(둘을 구별해 알려 주지 않는다).</summary>
    Task<CharacterInfo?> GetCharacterAsync(ulong accountId, ulong charId, CancellationToken ct);
}
