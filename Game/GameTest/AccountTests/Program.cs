// 계정/로그인 시험 러너. 실패가 하나라도 있으면 종료 코드 1.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.AccountTests;

public static class Program
{
    private static int _pass, _fail;

    public static void Check(string name, bool ok)
    {
        if (ok) { ++_pass; Console.WriteLine("[PASS] " + name); }
        else { ++_fail; Console.WriteLine("[FAIL] " + name); }
    }

    public static int Main(string[] args)
    {
        string? only = args.Length > 0 ? args[0] : null;
        if (only == null || "security".Contains(only, StringComparison.OrdinalIgnoreCase)) SecurityTests.Run();
        if (only == null || "service".Contains(only, StringComparison.OrdinalIgnoreCase)) ServiceTests.Run().GetAwaiter().GetResult();
        if (only == null || "singleaccount".Contains(only, StringComparison.OrdinalIgnoreCase)) SingleAccountTests.Run();
        if (only == null || "gateway".Contains(only, StringComparison.OrdinalIgnoreCase)) GatewayTests.Run().GetAwaiter().GetResult();
        if (only == null || "zoneauth".Contains(only, StringComparison.OrdinalIgnoreCase)) ZoneAuthTests.Run();
        if (only == null || "inbox".Contains(only, StringComparison.OrdinalIgnoreCase)) ZoneInboxTests.Run();
        if (only == null || "combatpower".Contains(only, StringComparison.OrdinalIgnoreCase)) CombatPowerTests.Run();
        if (only == null || "drop".Contains(only, StringComparison.OrdinalIgnoreCase)) DropTests.Run();
        if (only == null || "pet".Contains(only, StringComparison.OrdinalIgnoreCase)) PetTests.Run();
        if (only == null || "npc".Contains(only, StringComparison.OrdinalIgnoreCase)) NpcTests.Run();
        if (only == null || "rank".Contains(only, StringComparison.OrdinalIgnoreCase)) RankTests.Run();
        if (only == null || "shop".Contains(only, StringComparison.OrdinalIgnoreCase)) ShopTests.Run();
        if (only == null || "bag".Contains(only, StringComparison.OrdinalIgnoreCase)) BagTests.Run();
        if (only == null || "noslot".Contains(only, StringComparison.OrdinalIgnoreCase)) NoSlotTests.Run();
        if (only == null || "attendance".Contains(only, StringComparison.OrdinalIgnoreCase)) AttendanceTests.Run();
        if (only == null || "growth".Contains(only, StringComparison.OrdinalIgnoreCase)) GrowthTests.Run();
        if (only == null || "enhance".Contains(only, StringComparison.OrdinalIgnoreCase)) EnhanceTests.Run();
        if (only == null || "teleport".Contains(only, StringComparison.OrdinalIgnoreCase)) TeleportTests.Run();
        if (only == null || "admin".Contains(only, StringComparison.OrdinalIgnoreCase)) AdminTests.Run();
        if (only == null || "combatsim".Contains(only, StringComparison.OrdinalIgnoreCase)) CombatSimTests.Run();
        if (only == null || "serverinfo".Contains(only, StringComparison.OrdinalIgnoreCase)) ServerInfoTests.Run();
        if (only == null || "serverlist".Contains(only, StringComparison.OrdinalIgnoreCase)) ServerListTests.Run();
        if (only == null || "equip".Contains(only, StringComparison.OrdinalIgnoreCase)) EquipTests.Run();
        if (only == null || "equipdrop".Contains(only, StringComparison.OrdinalIgnoreCase)) EquipDropTests.Run();
        if (only == null || "accessory".Contains(only, StringComparison.OrdinalIgnoreCase)) AccessoryTests.Run();
        if (only == null || "autosave".Contains(only, StringComparison.OrdinalIgnoreCase)) AutoSaveTests.Run();
        if (only == null || "autosave".Contains(only, StringComparison.OrdinalIgnoreCase)) { AutoSaveTests.RunLinkDown(); AutoSaveTests.RunStaleState(); }
        if (only == null || "powerpreview".Contains(only, StringComparison.OrdinalIgnoreCase)) PowerPreviewTests.Run();
        if (only == null || "mail".Contains(only, StringComparison.OrdinalIgnoreCase)) MailTests.Run();
        if (only == null || "questzone".Contains(only, StringComparison.OrdinalIgnoreCase)) QuestZoneTests.Run();
        if (only == null || "entry".Contains(only, StringComparison.OrdinalIgnoreCase)) EntryTests.Run();
        if (only == null || "wire".Contains(only, StringComparison.OrdinalIgnoreCase)) WireTests.Run();
        if (only == null || "viewer".Contains(only, StringComparison.OrdinalIgnoreCase)) ViewerTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("passed " + _pass + ", failed " + _fail);
        return _fail == 0 ? 0 : 1;
    }
}
