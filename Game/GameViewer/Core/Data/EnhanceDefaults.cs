//***************************************************************************
// EnhanceDefaults.cs : 강화 단계표/승급표 기본값. 뷰어 데이터 폴더에 Enhance.json / EquipUpgrade.json 이 없을 때 쓴다.
// 서버가 쓰는 GameData 의 Enhance.json / EquipUpgrade.json 과 같은 값이다(실제 성공/실패와 소모는 항상 서버가 정한다. 이 표는 화면에 보여 주는 용도).
//***************************************************************************
using System.Collections.Generic;

namespace GameViewer.Core.Data
{
    public static class EnhanceDefaults
    {
        public static List<EnhanceLevelRow> Levels()
        {
            List<EnhanceLevelRow> l = new List<EnhanceLevelRow>();
            l.Add(new EnhanceLevelRow { Level = 1, Rate = 1000, StoneItemId = 1301, Stones = 1, Gold = 700, Bonus = 50 });
            l.Add(new EnhanceLevelRow { Level = 2, Rate = 950, StoneItemId = 1301, Stones = 2, Gold = 1300, PityStep = 50, Bonus = 100 });
            l.Add(new EnhanceLevelRow { Level = 3, Rate = 900, StoneItemId = 1301, Stones = 3, Gold = 2700, PityStep = 50, Bonus = 150 });
            l.Add(new EnhanceLevelRow { Level = 4, Rate = 800, StoneItemId = 1301, Stones = 4, Gold = 4700, PityStep = 50, Bonus = 200 });
            l.Add(new EnhanceLevelRow { Level = 5, Rate = 700, StoneItemId = 1301, Stones = 6, Gold = 6700, PityStep = 50, Bonus = 250 });
            l.Add(new EnhanceLevelRow { Level = 6, Rate = 600, StoneItemId = 1302, Stones = 2, Gold = 10700, Floor = 5, ProtectItemId = 1303, PityStep = 50, PityGuarantee = 6, Bonus = 320, FailDown = true });
            l.Add(new EnhanceLevelRow { Level = 7, Rate = 500, StoneItemId = 1302, Stones = 3, Gold = 16000, Floor = 5, ProtectItemId = 1303, PityStep = 50, PityGuarantee = 7, Bonus = 400, FailDown = true });
            l.Add(new EnhanceLevelRow { Level = 8, Rate = 400, StoneItemId = 1302, Stones = 4, Gold = 24000, Floor = 5, ProtectItemId = 1303, PityStep = 50, PityGuarantee = 8, Bonus = 490, FailDown = true });
            l.Add(new EnhanceLevelRow { Level = 9, Rate = 300, StoneItemId = 1302, Stones = 6, Gold = 34700, Floor = 5, ProtectItemId = 1303, PityStep = 50, PityGuarantee = 9, Bonus = 590, FailDown = true });
            l.Add(new EnhanceLevelRow { Level = 10, Rate = 200, StoneItemId = 1302, Stones = 8, Gold = 53300, Floor = 5, ProtectItemId = 1303, PityStep = 50, PityGuarantee = 10, Bonus = 700, FailDown = true });
            return l;
        }

        public static List<EquipUpgradeRow> Upgrades()
        {
            List<EquipUpgradeRow> l = new List<EquipUpgradeRow>();
            l.Add(new EquipUpgradeRow { Category = 1, Tier = 5, PieceItemId = 1311, Pieces = 30, Gold = 100000 });
            l.Add(new EquipUpgradeRow { Category = 1, Tier = 6, PieceItemId = 1312, Pieces = 60, Gold = 500000 });
            l.Add(new EquipUpgradeRow { Category = 2, Tier = 5, PieceItemId = 1311, Pieces = 30, Gold = 100000 });
            l.Add(new EquipUpgradeRow { Category = 2, Tier = 6, PieceItemId = 1312, Pieces = 60, Gold = 500000 });
            return l;
        }
    }
}
