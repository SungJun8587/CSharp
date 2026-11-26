// DefaultMap.cs : 새 맵의 기본 내용(에디터와 샘플 맵이 같이 쓴다)(타일 종류와 오브젝트 템플릿). 값은 시작점이고, 맵 파일 안에서 자유롭게 고친다.
using System.Collections.Generic;

namespace Game.MapCore;

public static class DefaultMap
{
    public static MapFile Create(uint zoneId, int width = 400, int height = 500, float tileSize = 2f)
    {
        MapFile m = MapFile.Create(zoneId, width, height, tileSize, 1);
        m.TileDefs.Add(new TileDef { Id = 1, Name = "grass", Color = 0x4f8f3d, Priority = 4 });
        m.TileDefs.Add(new TileDef { Id = 2, Name = "meadow", Color = 0x6aa84f, Priority = 5 });
        m.TileDefs.Add(new TileDef { Id = 3, Name = "dirt", Color = 0x9a7650, Priority = 2 });
        m.TileDefs.Add(new TileDef { Id = 4, Name = "stone", Color = 0x7d8088, Priority = 3 });
        m.TileDefs.Add(new TileDef { Id = 5, Name = "sand", Color = 0xc8b27a, Priority = 1 });
        m.TileDefs.Add(new TileDef { Id = 6, Name = "water", Color = 0x3d6fb8, Blocked = true, Priority = 0 });

        // 오브젝트 위치는 발밑 기준이므로 충돌 모양은 발밑 근처에만 둔다(수관 아래로 걸어 다닐 수 있게).
        m.Templates["tree"] = new ObjectTemplate { Name = "tree", Sprite = "tree", Width = 7, Height = 9, FadeWhenBehind = true, ScatterWeight = 6, ScatterRadius = 2.2f, Colliders = { new Collider { Type = Collider.Circle, X = 0, Y = -0.6f, R = 0.9f } } };
        m.Templates["pine"] = new ObjectTemplate { Name = "pine", Sprite = "pine", Width = 5, Height = 9, FadeWhenBehind = true, ScatterWeight = 4, ScatterRadius = 1.8f, Colliders = { new Collider { Type = Collider.Circle, X = 0, Y = -0.5f, R = 0.7f } } };
        m.Templates["bush"] = new ObjectTemplate { Name = "bush", Sprite = "bush", Width = 3.5f, Height = 2.5f, ScatterWeight = 3, ScatterRadius = 1.3f, Colliders = { new Collider { Type = Collider.Circle, X = 0, Y = -0.6f, R = 1.1f } } };
        m.Templates["rock"] = new ObjectTemplate { Name = "rock", Sprite = "rock", Width = 3.5f, Height = 3f, ScatterWeight = 1, ScatterRadius = 1.5f, Colliders = { new Collider { Type = Collider.Circle, X = 0, Y = -0.8f, R = 1.3f } } };
        m.Templates["house"] = new ObjectTemplate { Name = "house", Sprite = "house", Width = 16, Height = 14, Colliders = { new Collider { Type = Collider.Rect, X = -7, Y = -9, W = 14, H = 9 } } };
        m.Templates["crate"] = new ObjectTemplate { Name = "crate", Sprite = "crate", Width = 2, Height = 2, Colliders = { new Collider { Type = Collider.Rect, X = -0.9f, Y = -1.6f, W = 1.8f, H = 1.6f } } };
        return m;
    }
}
