//***************************************************************************
// UiDemoData.cs : 서버 연동 전에 화면을 보기 위한 데모 데이터(가방/지갑/상점/우편). 실제 연동 때는 서버가 주는 값으로 같은 모델을 채운다.
//***************************************************************************
using System.Collections.Generic;
using Core.Ui;
using GameViewer.Core.Protocol;

namespace GameViewer.Core.Ui
{
    /// <summary>서버에 연결되지 않은 데모에서 쓰는 관리 창구(아무것도 보내지 못한다).</summary>
    public sealed class NoAdminSource : IUiAdminSource, IUiServerInfoSource, IUiServerListSource
    {
        public bool Send(Protocol.AdminOp op, bool set, uint arg, long value) { return false; }
        public string Result(out bool ok) { ok = true; return ""; }
        public bool SendCombatSim(Protocol.CombatSimInput q) { return false; }
        public Protocol.ZcCombatSimRes CombatSim(out int seq) { seq = 0; return null; }
        public bool SendServerList() { return false; }
        public Protocol.GwServerListRes ServerList(out int seq) { seq = 0; return null; }
        public string ConnectedAddress { get { return ""; } }
        public uint MyZoneId { get { return 0; } }
        public bool SendServerInfo() { return false; }
        public Protocol.ZcServerInfoRes ServerInfo(out int seq) { seq = 0; return null; }
        public bool SendMail(Protocol.MailKind kind, byte days, string title, string body, System.Collections.Generic.IList<System.Collections.Generic.KeyValuePair<uint, uint>> rewards) { return false; }
    }

    public sealed class UiDemoData
    {
        public readonly ItemCatalog Catalog = ItemCatalog.Demo();
        public readonly UiBag Bag;
        public readonly UiWallet Wallet = new UiWallet();
        public readonly UiMailbox Mailbox = new UiMailbox();
        public readonly UiQuestLog QuestLog = new UiQuestLog();         // 퀘스트 창이 보는 목록(서버 현황과 퀘스트 표에서 만든다)
        public readonly UiNpcTalk NpcTalk = new UiNpcTalk();            // 지금 말을 거는 NPC(대화창이 열릴 때 GameCanvas 가 채운다)
        public readonly List<UiShopEntry> Goods = new List<UiShopEntry>();
        public IInventoryBackend InventoryBackend;
        public IUiSkillBookSource SkillBookSource = new FixedSkillBookSource(new UiSkillBookInfo());
        public IUiPetSource PetSource = new FixedPetSource(new UiPetInfo());
        public IUiEquipSource EquipSource = new FixedEquipSource(new UiEquipInfo());
        public IUiAccessorySource AccessorySource = new FixedAccessorySource(new UiAccessoryInfo());

        /// <summary>가방 장비 칸의 [장착]. 서버에 연결돼 있으면 장착을 요청한다(결과는 장비 현황 통지로 화면에 반영). 데모는 아무것도 하지 않는다.</summary>
        public void WearEquip(int slot, int tier) { ViewerSession s = _sessionFn != null ? _sessionFn() : null; if (s != null) s.WearEquip((byte)slot, (byte)tier); }
        public IUiAdminSource AdminSource = new NoAdminSource();
        public IUiHeroSource HeroSource = new FixedHeroInfo(new UiHeroInfo { Name = "영웅" });
        public IUiPowerSource PowerSource = new FixedPowerSource(new UiPowerInfo());
        public IShopBackend ShopBackend;
        public IMailBackend MailBackend;
        public readonly UiAttendance Attendance = new UiAttendance();      // 출석 창이 보는 이벤트와 기록(서버 현황과 출석 표에서 만든다)
        public IAttendanceBackend AttendanceBackend;
        public readonly UiGrowth Growth = new UiGrowth();                  // 성장 이벤트 창이 보는 이벤트와 기록(서버 현황과 성장 표에서 만든다)
        public IGrowthBackend GrowthBackend;
        public readonly UiEnhance Enhance = new UiEnhance();               // 강화/승급 창이 보는 단계표와 현황(서버 현황과 표에서 만든다)
        public IEnhanceBackend EnhanceBackend = new LocalEnhanceBackend();
        public IQuestBackend QuestBackend = new NoQuestBackend();
        public IQuestGuide QuestGuide = new NoQuestGuide();           // 퀘스트 창의 [가기]: 안내 지점을 고르고 간다(서버에 접속하면 SessionQuestGuide)
        public System.Action QuestOpenTalk;                          // NPC 퀘스트 대화창의 [다른 이야기]: NPC 의 본래 대화창을 연다(없으면 null = 단추를 감춘다). GameCanvas 가 NPC 를 열 때마다 채운다

        private System.Func<ViewerSession> _sessionFn;           // 서버 연동 뒤에 세션을 얻는 길(관리 창이 데이터 표를 읽는다)

        public UiDemoData()
        {
            Bag = new UiBag(Catalog, BagRules.Max, BagRules.Base);
            Bag.Add(1001, 12); Bag.Add(1002, 5); Bag.Add(1003, 3); Bag.Add(1005, 2); Bag.Add(1004, 2);
            Bag.Add(2001, 1); Bag.Add(2002, 1); Bag.Add(2003, 1);
            Bag.Add(3001, 130); Bag.Add(3002, 40); Bag.Add(3003, 4);
            Wallet.Set(1, 123456); Wallet.Set(2, 320); Wallet.Set(BagRules.CurrencyId, 200);
            Goods.AddRange(new UiShopEntry[]
            {
                new UiShopEntry { ItemId = 1001, Price = 50 }, new UiShopEntry { ItemId = 1002, Price = 60 }, new UiShopEntry { ItemId = 1003, Price = 260 }, new UiShopEntry { ItemId = 1005, Price = 280 },
                new UiShopEntry { ItemId = 1004, Price = 300 }, new UiShopEntry { ItemId = 2001, Price = 800 }, new UiShopEntry { ItemId = 2002, Price = 6400 },
                new UiShopEntry { ItemId = 2003, Price = 24000 }, new UiShopEntry { ItemId = 3002, Price = 30 },
                new UiShopEntry { ItemId = 1003, Price = 30, CurrencyId = 2 },
            });
            UiMail a = new UiMail { Id = 1, Sender = "운영팀", Title = "오픈 기념 선물", Body = "서버 오픈을 축하드립니다.\n작은 선물을 보내 드리니 즐거운 시간 보내세요!", SentText = "2026-11-20", DaysLeft = 29 };
            a.Items.Add(new UiMailItem { Id = 1003, Count = 5 }); a.Items.Add(new UiMailItem { IsCurrency = true, Id = 1, Count = 5000 }); a.Items.Add(new UiMailItem { IsCurrency = true, Id = 2, Count = 30 });
            UiMail b = new UiMail { Id = 2, Sender = "경매장", Title = "판매 대금 정산", Body = "아이템이 판매되었습니다.", SentText = "2026-11-19", DaysLeft = 2 };
            b.Items.Add(new UiMailItem { IsCurrency = true, Id = 1, Count = 5120 });
            UiMail c = new UiMail { Id = 3, Sender = "길드장 아르벤", Title = "내일 레이드 공지", Body = "내일 저녁 9시에 보스 레이드가 있습니다.", SentText = "2026-11-18", DaysLeft = 12, Read = true };
            Mailbox.Mails.AddRange(new UiMail[] { a, b, c });
            InventoryBackend = new LocalInventoryBackend(Bag, Wallet);
            ShopBackend = new LocalShopBackend(Bag, Wallet, Goods, DemoPackages());
            MailBackend = new LocalMailBackend(Mailbox, Bag, Wallet);
            Attendance.Today = 1;
            UiAttendanceEvent demo = new UiAttendanceEvent { Id = 1, Name = "7일 출석 이벤트", Desc = "7일 동안 매일 출석하면 보상을 받습니다.", Days = 7 };
            for (uint d = 1; d <= 7; ++d) demo.Rewards.Add(new UiAttendanceReward { Day = d, IsCurrency = d % 2 == 1, Id = d % 2 == 1 ? 1u : 1001u, Count = d % 2 == 1 ? 1000u * d : 10u });
            Attendance.Events.Add(demo);
            AttendanceBackend = new LocalAttendanceBackend(Attendance);
            Growth.Today = 1; Growth.Level = 12;
            UiGrowthEvent ge = new UiGrowthEvent { Id = 1, Name = "신규 모험가 성장 이벤트", Title = "7일의 성장 · 신규 모험가 지원", Desc = "처음 접속한 날부터 7일 동안 접속하고 레벨을 올리며 보상을 받으세요.", Days = 7, StartDay = 1, DaysDone = 3 };
            ge.Rewards.Add(new UiGrowthReward { No = 1, Cond = 1, Target = 1, IsCurrency = true, Id = 1, Count = 1000 });
            ge.Rewards.Add(new UiGrowthReward { No = 2, Cond = 1, Target = 2, Id = 1001, Count = 10 });
            ge.Rewards.Add(new UiGrowthReward { No = 3, Cond = 2, Target = 5, Id = 1003, Count = 5 });
            ge.Rewards.Add(new UiGrowthReward { No = 4, Cond = 1, Target = 3, IsCurrency = true, Id = 3, Count = 10 });
            ge.Rewards.Add(new UiGrowthReward { No = 5, Cond = 2, Target = 15, Id = 1101, Count = 3 });
            ge.Mask = 1;
            Growth.Events.Add(ge);
            GrowthBackend = new LocalGrowthBackend(Growth);
            uint[] er = { 1000, 950, 900, 800, 700, 600, 500, 400, 300, 200 };
            for (uint lv = 1; lv <= 10; ++lv)
                Enhance.Levels.Add(new GameViewer.Core.Data.EnhanceLevelRow { Level = lv, Rate = er[lv - 1], StoneItemId = lv <= 5 ? 1301u : 1302u, Stones = lv, Gold = lv * 1000, FailDown = lv >= 6, Floor = lv >= 6 ? 5u : 0u, ProtectItemId = lv >= 6 ? 1303u : 0u, PityStep = lv >= 2 ? 50u : 0u, PityGuarantee = lv >= 6 ? lv : 0u, Bonus = lv * 70 });
            Enhance.Upgrades.Add(new GameViewer.Core.Data.EquipUpgradeRow { Category = 1, Tier = 5, PieceItemId = 1311, Pieces = 30, Gold = 100000 });
            Enhance.Upgrades.Add(new GameViewer.Core.Data.EquipUpgradeRow { Category = 1, Tier = 6, PieceItemId = 1312, Pieces = 60, Gold = 500000 });
            Enhance.EquipOwned[0] = (1 << 4) | (1 << 2); Enhance.EquipOwned[1] = 1 << 3; Enhance.AccOwned[2] = 1 << 5;
            Enhance.Level[0] = 6; Enhance.Level[1] = 3; Enhance.Streak[0] = 2;
        }

        /// <summary>서버 없이 상점 창을 볼 때 쓰는 데모 패키지(즉시 보상 + 레벨 보상, 레벨 보상은 영웅 레벨 12 기준으로 일부만 받을 수 있다).</summary>
        private static List<UiPackage> DemoPackages()
        {
            UiPackage a = new UiPackage { Id = 1, Name = "모험가 시작 패키지", Desc = "모험을 시작하는 영웅을 위한 물약 꾸러미입니다.", CurrencyId = 1, Price = 1500 };
            a.Rewards.Add(new UiPackageReward { No = 1, Id = 1001, Count = 30 }); a.Rewards.Add(new UiPackageReward { No = 2, Id = 1002, Count = 30 });
            UiPackage b = new UiPackage { Id = 2, Name = "영웅 성장 패키지", Desc = "영웅이 성장하는 레벨마다 보상을 받습니다.", CurrencyId = 1, Price = 30000 };
            b.Rewards.Add(new UiPackageReward { No = 1, Level = 5, Id = 1101, Count = 3 });
            b.Rewards.Add(new UiPackageReward { No = 2, Level = 10, IsCurrency = true, Id = 3, Count = 30 });
            b.Rewards.Add(new UiPackageReward { No = 3, Level = 20, IsCurrency = true, Id = 3, Count = 50 });
            List<UiPackage> l = new List<UiPackage>(); l.Add(a); l.Add(b); return l;
        }

        /// <summary>서버 접속(존 입장)마다 불러, 상점 상품과 패키지를 데이터 표로 채우고 소모품 설명을 카탈로그에 넣는다.</summary>
        public void SyncData(Data.GameData data)
        {
            Catalog.AddConsumables(data);
            GameViewer.Core.World.WorldModel.UseCatalog(Catalog);        // 드랍 알림/지면 아이템 이름도 같은 이름표를 쓴다
            ServerShopBackend ss = ShopBackend as ServerShopBackend;
            if (ss != null) ss.SyncData(data);
            ServerAttendanceBackend sa = AttendanceBackend as ServerAttendanceBackend;
            if (sa != null) sa.SyncData(data);
            ServerGrowthBackend sg = GrowthBackend as ServerGrowthBackend;
            if (sg != null) sg.SyncData(data);
            ServerEnhanceBackend se = EnhanceBackend as ServerEnhanceBackend;
            if (se != null) se.SyncData(data);
        }

        /// <summary>가방과 재화를 데모 값이 아니라 서버가 주는 값으로 채우도록 바꾼다. 가방 창의 동작도 서버 요청으로 연결되고, 영웅 정보 창은 세션이 아는 값을 읽는다. 상점은 서버 상품/패키지를 쓴다(우편은 아직 데모다)</summary>
        public void UseServerData(System.Func<ViewerSession> session, System.Func<long> nowMs)
        {
            _sessionFn = session;
            InventoryBackend = new ServerInventoryBackend(Bag, session);
            HeroSource = new ServerHeroInfo(session);
            PowerSource = new ServerPowerSource(session, nowMs);
            SkillBookSource = new ServerSkillBookSource(session, nowMs);
            PetSource = new ServerPetSource(session, nowMs);
            EquipSource = new ServerEquipSource(session);
            AccessorySource = new ServerAccessorySource(session);
            AdminSource = new ServerAdminSource(session);
            ShopBackend = new ServerShopBackend(Goods, session);
            Mailbox.Mails.Clear();                                  // 데모 우편은 지우고 서버가 주는 우편함으로 채운다
            MailBackend = new ServerMailBackend(Mailbox, session) { Catalog = Catalog };
            Attendance.Events.Clear();                              // 데모 이벤트는 지우고 서버 데이터 표로 채운다
            AttendanceBackend = new ServerAttendanceBackend(Attendance, session);
            Growth.Events.Clear();                                  // 데모 이벤트는 지우고 서버 데이터 표로 채운다
            GrowthBackend = new ServerGrowthBackend(Growth, session);
            Enhance.Levels.Clear(); Enhance.Upgrades.Clear();       // 데모 표와 현황은 지우고 서버 데이터 표와 현황으로 채운다
            System.Array.Clear(Enhance.Level, 0, Enhance.Level.Length); System.Array.Clear(Enhance.Streak, 0, Enhance.Streak.Length);
            System.Array.Clear(Enhance.EquipOwned, 0, Enhance.EquipOwned.Length); System.Array.Clear(Enhance.AccOwned, 0, Enhance.AccOwned.Length);
            EnhanceBackend = new ServerEnhanceBackend(Enhance, session);
            QuestGuide = new SessionQuestGuide(session);
            QuestBackend = new ServerQuestBackend(QuestLog, Catalog, session, delegate { ViewerSession q = session(); return q != null ? (uint)q.World.MyLevel : 1u; });
            Bag.Clear();
            Goods.Clear();
            Wallet.Clear();
        }

        /// <summary>프레임마다: 서버가 알려 준 우편함을 우편함 모델에 맞추고 우편 요청의 결과를 끝낸다(창이 닫혀 있어도 도크의 안 읽음 표시가 맞도록).</summary>
        public void SyncMail()
        {
            ServerMailBackend sm = MailBackend as ServerMailBackend;
            if (sm != null) sm.Sync();
        }

        /// <summary>프레임마다: 서버가 알려 준 출석 현황을 출석 모델에 맞춘다(창이 닫혀 있어도 도크의 표시가 맞도록).</summary>
        public void SyncAttendance() { AttendanceBackend.Pump(); }

        /// <summary>프레임마다: 서버가 알려 준 성장 이벤트 현황을 모델에 맞춘다(창이 닫혀 있어도 도크의 표시가 맞도록).</summary>
        public void SyncGrowth() { GrowthBackend.Pump(); }

        /// <summary>프레임마다: 서버 퀘스트 알림을 처리하고 퀘스트 목록을 서버 현황에 맞춘다(창이 닫혀 있어도 NPC 가 내줄 퀘스트를 알 수 있도록).</summary>
        public bool SyncQuest() { return QuestBackend.Pump(); }

        /// <summary>창 공장을 관리자에 등록한다(열 때마다 새 창을 만들고 모델은 공유한다).</summary>
        public void Register(UiManager m, Logic.ViewSettings settings, System.Action settingsChanged)
        {
            m.Register(HeroWindow.WindowId, () => new HeroWindow(HeroSource, EquipSource, PowerSource));
            m.Register(SkillBookWindow.WindowId, () => new SkillBookWindow(SkillBookSource));
            m.Register(PetWindow.WindowId, () => new PetWindow(PetSource));
            m.Register(InventoryWindow.WindowId, () => new InventoryWindow(Bag, Wallet, InventoryBackend, delegate { return EquipSource.Get(); }, WearEquip, AccessorySource));
            m.Register(ShopWindow.WindowId, () => new ShopWindow("잡화 상점", Goods, Bag, Wallet, ShopBackend));
            m.Register(NpcDialogWindow.WindowId, () => new NpcDialogWindow(NpcTalk));
            m.Register(AttendanceWindow.WindowId, () => new AttendanceWindow(Attendance, AttendanceBackend));
            m.Register(GrowthWindow.WindowId, () => new GrowthWindow(Growth, Catalog, GrowthBackend));
            m.Register(EnhanceWindow.WindowId, () => new EnhanceWindow(Enhance, Catalog, EnhanceBackend));
            m.Register(MailWindow.WindowId, () => new MailWindow(Mailbox, Catalog, MailBackend));
            m.Register(QuestWindow.WindowId, () => new QuestWindow(QuestLog, QuestBackend, QuestGuide));
            m.Register(QuestNpcWindow.WindowId, () => new QuestNpcWindow(QuestLog, QuestBackend, NpcTalk, QuestOpenTalk));
            m.Register(AdminWindow.WindowId, () => new AdminWindow(AdminSource, AdminCatalog.From(_sessionFn != null && _sessionFn() != null ? _sessionFn().Data : null)) { EquipSource = EquipSource, HeroSource = HeroSource });
            m.Register(SettingsWindow.WindowId, () => new SettingsWindow(settings, settingsChanged));
        }
    }
}
