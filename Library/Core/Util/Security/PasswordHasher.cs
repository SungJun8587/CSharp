// PasswordHasher.cs : 비밀번호 저장용 해시(PBKDF2-HMAC-SHA256 + 소금 + 반복 횟수를 문자열 하나에 담는다).
using System;
using System.Security.Cryptography;
using System.Text;

namespace Core.Util;

/// <summary>
/// 저장 형식: <c>pbkdf2-sha256$반복횟수$소금(base64)$해시(base64)</c>. 반복 횟수와 소금이 함께 들어 있어서 나중에 횟수를 올려도 옛 해시를 계속 검증할 수 있고
/// (<see cref="NeedsRehash"/>가 true 면 로그인에 성공했을 때 새 해시로 바꿔 저장한다), 같은 비밀번호도 소금 때문에 해시가 매번 다르다.
/// 비교는 시간이 일정한 <see cref="CryptographicOperations.FixedTimeEquals"/>를 쓴다. 한 번의 계산이 수십 ms 걸리도록 일부러 느리게 만든 것이므로
/// 패킷 처리 스레드에서 부르지 말고 작업 스레드에서 부른다. 이 클래스는 상태가 없어 스레드 안전하다.
/// </summary>
public static class PasswordHasher
{
    public const string Scheme = "pbkdf2-sha256";
    public const int DefaultIterations = 210_000;       // OWASP 2023 권고(PBKDF2-HMAC-SHA256)
    private const int SaltBytes = 16, HashBytes = 32;
    private const int MinIterations = 1_000, MaxIterations = 10_000_000;

    /// <summary>비밀번호의 저장용 해시를 만든다. 소금은 호출마다 새로 뽑는다.</summary>
    public static string Hash(string password, int iterations = DefaultIterations)
    {
        if (password == null)
            throw new ArgumentNullException(nameof(password));
        if (iterations < MinIterations || iterations > MaxIterations)
            throw new ArgumentOutOfRangeException(nameof(iterations));
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return Scheme + "$" + iterations + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
    }

    /// <summary>비밀번호가 저장된 해시와 맞는지 확인한다. 형식이 틀린 저장값은 false(예외 없음).</summary>
    public static bool Verify(string password, string stored)
    {
        if (password == null || !TryParse(stored, out int iterations, out byte[] salt, out byte[] expect))
            return false;
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expect.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expect);
    }

    /// <summary>저장된 해시가 지금 기본 반복 횟수(또는 minIterations)보다 약하거나 형식이 다르면 true. 로그인 성공 뒤 새 해시로 바꿔 저장하라는 뜻이다.</summary>
    public static bool NeedsRehash(string stored, int minIterations = DefaultIterations)
        => !TryParse(stored, out int iterations, out byte[] salt, out byte[] hash) || iterations < minIterations || salt.Length != SaltBytes || hash.Length != HashBytes;

    private static bool TryParse(string? stored, out int iterations, out byte[] salt, out byte[] hash)
    {
        iterations = 0; salt = Array.Empty<byte>(); hash = Array.Empty<byte>();
        if (string.IsNullOrEmpty(stored))
            return false;
        string[] p = stored.Split('$');
        if (p.Length != 4 || p[0] != Scheme)
            return false;
        if (!int.TryParse(p[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out iterations) || iterations < MinIterations || iterations > MaxIterations)
            return false;
        try
        {
            salt = Convert.FromBase64String(p[2]);
            hash = Convert.FromBase64String(p[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        return salt.Length >= 8 && hash.Length >= 16;
    }
}
