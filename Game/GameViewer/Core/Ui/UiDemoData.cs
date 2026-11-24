//***************************************************************************
// UiDemoData.cs : 서버 연동 전에 화면을 보기 위한 데모 데이터(가방/지갑/상점/우편). 실제 연동 때는 서버가 주는 값으로 같은 모델을 채운다.
//***************************************************************************
using System.Collections.Generic;
using Core.Ui;

namespace GameViewer.Core.Ui
{
    /// <summary>서버에 연결되지 않은 데모에서 쓰는 관리 창구(아무것도 보내지 못한다).</summary>
    public sealed class NoAdminSource : IUiAdminSource
    {
        public bool Send(Protocol.AdminOp op, bool set, uint arg, long value) { return false; }
        public string Result(out bool ok) { ok = true; return ""; }
    }

    public sealed class UiDemoData
    {
        public readonly ItemCatalog Catalog = ItemCatalog.Demo();
        public readonly UiBag Bag;
        public readonly UiWallet Wallet = new UiWallet();
        public readonly UiMailbox Mailbox = new UiMailbox();
        public readonly List<UiShopEntry> Goods = new List<UiShopEntry>();
        public IInventoryBackend InventoryBackend;
        public IUiSkillBookSource SkillBookSource = new FixedSkillBookSource(new UiSkillBookInfo());
        public IUiPetSource PetSource = new FixedPetSource(new UiPetInfo());
        public IUiAdminSource AdminSource = new NoAdminSource();
        public IUiHeroSource HeroSource = new FixedHeroInfo(new UiHeroInfo { Name = "영웅" });
        public readonly IShopBackend ShopBackend;
        public readonly IMailBackend MailBackend;

        private System.Func<ViewerSession> _sessionFn;           // 서버 연동 뒤에 세션을 얻는 길(관리 창이 데이터 표를 읽는다)

        public UiDemoData()
        {
            Bag = new UiBag(Catalog, 30, 24);
            Bag.Add(1001, 12); Bag.Add(1002, 5); Bag.Add(1003, 3); Bag.Add(1005, 2); Bag.Add(1004, 2);
            Bag.Add(2001, 1); Bag.Add(2002, 1); Bag.Add(2003, 1);
            Bag.Add(3001, 130); Bag.Add(3002, 40); Bag.Add(3003, 4);
            Wallet.Set(1, 123456); Wallet.Set(2, 320);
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
            InventoryBackend = new LocalInventoryBackend(Bag);
            ShopBackend = new LocalShopBackend(Bag, Wallet, Goods);
            MailBackend = new LocalMailBackend(Mailbox, Bag, Wallet);
        }

        /// <summary>가방과 재화를 데모 값이 아니라 서버가 주는 값으로 채우도록 바꾼다. 가방 창의 동작도 서버 요청으로 연결되고, 영웅 정보 창은 세션이 아는 값을 읽는다. (상점/우편은 아직 데모다)</summary>
        public void UseServerData(System.Func<ViewerSession> session, System.Func<long> nowMs)
        {
            _sessionFn = session;
            InventoryBackend = new ServerInventoryBackend(Bag, session);
            HeroSource = new ServerHeroInfo(session);
            SkillBookSource = new ServerSkillBookSource(session, nowMs);
            PetSource = new ServerPetSource(session, nowMs);
            AdminSource = new ServerAdminSource(session);
            Bag.Clear();
            Wallet.Clear();
        }

        /// <summary>창 공장을 관리자에 등록한다(열 때마다 새 창을 만들고 모델은 공유한다).</summary>
        public void Register(UiManager m, Logic.ViewSettings settings, System.Action settingsChanged)
        {
            m.Register(HeroWindow.WindowId, () => new HeroWindow(HeroSource));
            m.Register(SkillBookWindow.WindowId, () => new SkillBookWindow(SkillBookSource));
            m.Register(PetWindow.WindowId, () => new PetWindow(PetSource));
            m.Register(InventoryWindow.WindowId, () => new InventoryWindow(Bag, Wallet, InventoryBackend));
            m.Register(ShopWindow.WindowId, () => new ShopWindow("잡화 상점", Goods, Bag, Wallet, ShopBackend));
            m.Register(MailWindow.WindowId, () => new MailWindow(Mailbox, Catalog, MailBackend));
            m.Register(AdminWindow.WindowId, () => new AdminWindow(AdminSource, AdminCatalog.From(_sessionFn != null && _sessionFn() != null ? _sessionFn().Data : null)));
            m.Register(SettingsWindow.WindowId, () => new SettingsWindow(settings, settingsChanged));
        }
    }
}
