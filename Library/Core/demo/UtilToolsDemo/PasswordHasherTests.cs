// PasswordHasherTests.cs : PasswordHasher 단위 테스트(반복 횟수를 낮춰 빠르게 돈다).
using System;
using Core.Util;

namespace Core.Demo;

internal static class PasswordHasherTests
{
    public static void Run(Action<string, bool> check)
    {
        string h = PasswordHasher.Hash("correct horse", 2000);
        string h2 = PasswordHasher.Hash("correct horse", 2000);
        check("PasswordHasher: 형식 pbkdf2-sha256$횟수$소금$해시", h.StartsWith("pbkdf2-sha256$2000$", StringComparison.Ordinal) && h.Split('$').Length == 4);
        check("PasswordHasher: 맞는 비밀번호는 통과, 틀린 비밀번호는 거절", PasswordHasher.Verify("correct horse", h) && !PasswordHasher.Verify("Correct horse", h) && !PasswordHasher.Verify("", h));
        check("PasswordHasher: 소금 때문에 같은 비밀번호도 해시가 다르지만 둘 다 통과", h != h2 && PasswordHasher.Verify("correct horse", h2));
        check("PasswordHasher: 한글/긴 비밀번호", PasswordHasher.Verify("비밀번호🙂" + new string('x', 200), PasswordHasher.Hash("비밀번호🙂" + new string('x', 200), 2000)));
        check("PasswordHasher: 깨진 저장값은 예외 없이 false",
            !PasswordHasher.Verify("a", "") && !PasswordHasher.Verify("a", "plain") && !PasswordHasher.Verify("a", "pbkdf2-sha256$x$y$z")
            && !PasswordHasher.Verify("a", "pbkdf2-sha256$2000$!!$!!") && !PasswordHasher.Verify("a", "md5$2000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"));
        check("PasswordHasher: 반복 횟수가 낮으면 재해시 필요, 기본이면 불필요", PasswordHasher.NeedsRehash(h) && !PasswordHasher.NeedsRehash(h, 2000) && PasswordHasher.NeedsRehash("garbage"));
        bool threw = false;
        try { PasswordHasher.Hash("x", 10); } catch (ArgumentOutOfRangeException) { threw = true; }
        check("PasswordHasher: 너무 낮은 반복 횟수는 거부", threw);
    }
}
