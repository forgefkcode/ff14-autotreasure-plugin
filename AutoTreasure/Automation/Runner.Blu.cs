using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoTreasure.Automation;

// G12 as a solo blue mage. BossMod plays and dodges (its 「青魔G12」 preset, part of the BossMod that BluInstaller installs), so RSR /
// Wrath stay off, and this file does what the preset leaves to the player:
//   MIMICRY   before leaving for a map: Aetheric Mimicry from a tank player nearby (20% less damage taken as a tank)
//   PREPARE   before digging, before touching the coffer and before every vault stage: stand still until the preset has put
//             up its buffs and healed, and the long cooldowns the next fight needs are back
// The preset's module keeps track of the coffer and the monsters around it while it is active, so it stays active between
// fights (it does nothing on a mount or without a coffer nearby); only the AI goes on and off.
public sealed partial class Runner
{
    private const uint BlueMageJobId = 36;
    internal const string BluPreset = "青魔G12", BluModule = "BossMod.Autorotation.xan.BLUG12";

    private static class Spell
    {
        public const uint WaterCannon = 11385, Bristle = 11393, BloodDrain = 11395, WhiteWind = 11406, ToadOil = 11410,
            MightyGuard = 11417, RamsVoice = 11419, MagicHammer = 18305, SonicBoom = 18308, Devour = 18320, Mimicry = 18322,
            BasicInstinct = 23276, Ultravibration = 23277, DragonForce = 23280, PhantomFlurry = 23288, Nightbloom = 23290,
            GoblinPunch = 34563, Rehydration = 34566, SeaShanty = 34580, BeingMortal = 34582;
    }

    private static class BluStatus
    {
        public const uint Boost = 1716, MightyGuard = 1719, ToadOil = 1737, TankMimicry = 2124, BasicInstinct = 2498;
    }

    // the fights are worked out with these; without the first two groups they are hardly possible
    private static readonly uint[] BluImportant = [Spell.WhiteWind, Spell.Rehydration, Spell.MightyGuard, Spell.BasicInstinct,
        Spell.RamsVoice, Spell.Ultravibration, Spell.Devour, Spell.BloodDrain, Spell.GoblinPunch];
    // cooldowns worth waiting for before the next vault stage (60 - 120 s)
    private static readonly uint[] BluCooldowns = [Spell.Ultravibration, Spell.Nightbloom, Spell.SeaShanty, Spell.BeingMortal,
        Spell.PhantomFlurry, Spell.DragonForce, Spell.MagicHammer, Spell.Devour];

    private readonly bool _blu;

    private static bool BluCasting() => Game.Condition(Cond.Casting);

    // ---------------------------------------------------------------- start

    private async Task<bool> InitBlu()
    {
        if (!Game.PluginLoaded("BossMod"))
        {
            LogError("青魔模式要用 BossMod（不是 BossMod Reborn），請先在 /xlplugins 啟用");
            return false;
        }
        if (!Game.BossModHasPreset(BluPreset, BluModule))
        {
            LogError($"BossMod 裡沒有「{BluPreset}」循環：到「設定」分頁的「青魔 G12 模組」按安裝（更新過 BossMod 的話要再裝一次）");
            return false;
        }
        if (Game.PartySize > 1)
        {
            LogError($"青魔模式是單刷用的（寶物庫裡要靠只有自己一個人時才有效的「{Game.ActionName(Spell.BasicInstinct)}」），現在隊伍有 {Game.PartySize} 人，請先離開隊伍");
            return false;
        }
        if (!await SwitchJob(BlueMageJobId, "青魔法師"))
            return false;
        (_rotation, _bossCmd) = ("BossMod", "/vbm");
        // one plugin at a time may use the skills and dodge
        if (Game.PluginLoaded(RsrName))
            Game.Command("/rotation Off");
        if (Game.PluginLoaded("WrathCombo"))
            Game.Command("/wrath auto off");
        if (Game.PluginLoaded("BossModReborn"))
        {
            Game.Command("/bmrai off");
            Game.Command("/bmr ar disable");
        }
        var missing = BluImportant.Where(s => !Game.BluSpellSet(s)).Select(Game.ActionName).ToList();
        if (missing.Count > 0)
            LogError($"青魔法技能欄缺少：{string.Join("、", missing)}，會難打很多");
        Log($"輸出和閃避：BossMod「{BluPreset}」（RotationSolver / Wrath Combo 全程關閉）");
        return true;
    }

    private void EnsureBluPreset()
    {
        // setting it again would start its module over, and it forgets what it has seen around the coffer. BossMod drops the
        // preset when the character dies
        if (Game.BossModActivePreset() != BluPreset)
            Game.Command("/vbm ar set " + BluPreset);
    }

    // ---------------------------------------------------------------- PREPARE

    private const double PrepBuffWait = 25;    // buffs, healing: the preset is not doing it (moving, spell not set), go on
    private const double PrepBoostWait = 6;    // Bristle goes last and only once per coffer
    private const float PrepToadOil = 55;      // the preset renews it below 60 s
    private Step _prepNext;
    private double? _prepReadyAt, _prepCooledAt;
    private string _prepLogged = "";

    // the step itself, or PREPARE first (blue mage)
    private Step Prepared(Step next)
    {
        if (!_blu)
            return next;
        _prepNext = next;
        return Step.PREPARE;
    }

    // what is still missing: things that take their time (cooldowns, mana), and what the preset does within seconds
    private (List<string> Slow, List<string> Quick) PrepMissing()
    {
        List<string> slow = [], quick = [];
        var duty = InDuty();
        var coffer = _prepNext == Step.OPEN_COFFER;
        if (duty || _prepNext == Step.DIG)
        {
            foreach (var s in duty ? BluCooldowns : [Spell.Ultravibration])
            {
                if (duty && s == Spell.Ultravibration && Vault == VaultKind.Door)
                    continue; // everything behind the doors is immune to it
                if (Game.BluSpellSet(s) && Game.RecastLeft(s) is > 3 and var left)
                    slow.Add($"{Game.ActionName(s)} {left:0} 秒");
            }
            if (Game.Mp < 8000)
                slow.Add($"魔力 {Game.Mp}");
        }
        if (!duty && !coffer)
            return (slow, quick); // nothing to put up before there is a coffer
        if (Game.HpRatio < (duty ? 0.9f : 0.78f))
            quick.Add($"血量 {Game.HpRatio * 100:0}%");
        if (Game.BluSpellSet(Spell.MightyGuard) && Game.StatusLeft(BluStatus.MightyGuard) == null)
            quick.Add(Game.ActionName(Spell.MightyGuard));
        if (duty && Game.BluSpellSet(Spell.BasicInstinct) && Game.StatusLeft(BluStatus.BasicInstinct) == null)
            quick.Add(Game.ActionName(Spell.BasicInstinct));
        if (Game.BluSpellSet(Spell.ToadOil) && (Game.StatusLeft(BluStatus.ToadOil) ?? 0) < PrepToadOil)
            quick.Add(Game.ActionName(Spell.ToadOil));
        return (slow, quick);
    }

    private async Task<Step?> Prepare()
    {
        var duty = InDuty();
        if (Game.Condition(Cond.Dead))
            return duty ? Step.DUNGEON_EXIT : Step.DEAD;
        if (!duty && _prepNext is not (Step.DIG or Step.OPEN_COFFER))
            return Step.DUNGEON_EXIT;
        if (duty && Game.Condition(Cond.InCombat))
        {
            if (Vault == VaultKind.Roulette && _prepNext == Step.DUNGEON_SPHERE && _stage > 1)
                _stage--; // a leftover monster: the end of its fight counts the stage once more
            return Vault == VaultKind.Roulette ? Step.DUNGEON_R_COMBAT : Step.DUNGEON_COMBAT;
        }
        if (_prepNext == Step.DUNGEON_DOOR && GambleDetected())
            return Step.DUNGEON_GAMBLE; // the lure can show up late after the chest opened
        if (Game.NavRunning)
            Game.NavStop(); // the preset only prepares while standing still
        EnsureBluPreset();
        if (!_vbmAiOn)
            WrathOn();
        if (duty && ConfirmYes())
            return null;
        // a coffer that is gone (time limit) or not there yet
        if (_prepNext == Step.OPEN_COFFER && Elapsed > 5 && Game.NearestTargetable(_c.ChestName) == null)
            return Step.OPEN_COFFER; // its own timeout deals with it

        // the preset only prepares near the coffer: walk back when a fight has led away from it
        if (_prepNext == Step.OPEN_COFFER && _humanFails < 2 && Game.NearestTargetable(_c.ChestName) is { } coffer
            && Game.Distance2D(coffer.Position, Game.PlayerPos) > 10)
        {
            (_prepReadyAt, _prepCooledAt) = (null, null);
            await WalkNear(coffer.Position, Rand(3, 6), 15);
            return null;
        }

        var (slow, quick) = PrepMissing();
        if (slow.Count > 0 && Elapsed < _c.BluWaitMax)
        {
            (_prepReadyAt, _prepCooledAt) = (null, null);
            if (_prepLogged == "")
            {
                _prepLogged = "slow";
                Log($"等技能和魔力回來再{PrepGoal()}（最多 {_c.BluWaitMax} 秒）：{string.Join("、", slow)}");
            }
            return null;
        }
        _prepCooledAt ??= Elapsed;
        var since = Elapsed - _prepCooledAt.Value;
        if (quick.Count > 0 && since < PrepBuffWait || BluCasting())
        {
            _prepReadyAt = null;
            return null;
        }
        _prepReadyAt ??= Elapsed;
        // Bristle is the last thing before a coffer
        if (_prepNext == Step.OPEN_COFFER && quick.Count == 0 && Game.BluSpellSet(Spell.Bristle)
            && Game.StatusLeft(BluStatus.Boost) == null && Elapsed - _prepReadyAt < PrepBoostWait)
            return null;
        if (Elapsed - _prepReadyAt < 0.5)
            return null;
        var left = slow.Concat(quick).ToList();
        Log(left.Count > 0 ? $"等了 {Elapsed:0} 秒還缺 {string.Join("、", left)}，直接{PrepGoal()}" : $"準備好了，{PrepGoal()}");
        return _prepNext;
    }

    private string PrepGoal() => _prepNext switch
    {
        Step.DIG => "開挖",
        Step.OPEN_COFFER => "開寶箱",
        Step.DUNGEON_DOOR => "選門",
        Step.DUNGEON_SPHERE => "碰召喚魔法陣",
        _ => "去找寶箱",
    };

    // ---------------------------------------------------------------- MIMICRY

    private const float MimicryRange = 23;     // the spell reaches 25
    private const float MimicrySearch = 60;
    private const int MimicryTriesEach = 2;
    private int _mimicrySkippedAt = -1;        // MapsDone when no tank was found: go without it for that map
    private int _mimicryTeleports;
    private double _mimicryTeleportAt;
    private double? _mimicryArrivedAt;
    private readonly Dictionary<ulong, int> _mimicryTries = [];

    private static bool HasTankMimicry => Game.StatusLeft(BluStatus.TankMimicry) != null;

    private bool NeedsMimicry() => _blu && _c.BluMimicry && !HasTankMimicry && _mimicrySkippedAt != MapsDone && Game.BluSpellSet(Spell.Mimicry);

    private IPlayerCharacter? NearestTank()
    {
        var me = Game.PlayerPos;
        return Plugin.Objects.OfType<IPlayerCharacter>()
            .Where(p => p.GameObjectId != Game.Player?.GameObjectId && !p.IsDead && p.IsTargetable
                && p.ClassJob.ValueNullable is { Role: 1 } && _mimicryTries.GetValueOrDefault(p.GameObjectId) < MimicryTriesEach
                && Vector3.Distance(p.Position, me) <= MimicrySearch)
            .MinBy(p => Vector3.DistanceSquared(p.Position, me));
    }

    // copy a tank who happens to be around; none here: the market city's aetheryte, where there is nearly always one
    private async Task<Step?> Mimicry()
    {
        if (HasTankMimicry)
        {
            Log("有坦克的乙太複製了");
            return Step.CHECK_MAP;
        }
        if (Game.Condition(Cond.Dead))
            return Step.DEAD;
        // no entry in Timeouts: running out of time is not an error here
        if (Elapsed > _c.BluMimicryWait + 180)
            return MimicrySkip("花太久了");
        if (Busy() || !Game.PlayerReady && !Game.NavRunning)
            return null;
        if (Game.Condition(Cond.Mounted) && !await Dismount(3))
            return null;
        if (NearestTank() is { } tank)
        {
            if (Vector3.Distance(tank.Position, Game.PlayerPos) > MimicryRange)
            {
                // too far away even after walking: someone who runs around, or out of reach
                if (!await WalkNear(tank.Position, Rand(14, MimicryRange - 2), 20))
                    _mimicryTries[tank.GameObjectId] = _mimicryTries.GetValueOrDefault(tank.GameObjectId) + 1;
                return null;
            }
            Game.NavStop();
            await Pause(0.3, 1.2);
            if (!tank.IsValid())
                return null;
            _mimicryTries[tank.GameObjectId] = _mimicryTries.GetValueOrDefault(tank.GameObjectId) + 1;
            Game.Target = tank;
            Game.UseActionOn(Spell.Mimicry, tank);
            Log("對附近的坦克玩家使用乙太複製");
            for (var i = 0; i < 8 && !HasTankMimicry; i++)
                await Wait(0.5);
            Game.Target = null;
            return null;
        }
        if (Game.Territory != _c.MarketTerritoryId)
        {
            if (_mimicryTeleports > 0 && Now - _mimicryTeleportAt < 15)
                return null;
            if (_mimicryTeleports == 0)
                Log("附近沒有坦克玩家，到買圖城市的大水晶旁找一位用乙太複製");
            if (_mimicryTeleports++ >= 3)
                return MimicrySkip("傳送沒有完成");
            if (!TeleportToTerritory((uint)_c.MarketTerritoryId, _c.MarketAetheryte))
                return MimicrySkip("傳送不到買圖城市");
            _mimicryTeleportAt = Now;
            return null;
        }
        _mimicryArrivedAt ??= Elapsed;
        return Elapsed - _mimicryArrivedAt > _c.BluMimicryWait ? MimicrySkip($"等了 {_c.BluMimicryWait} 秒") : null;
    }

    private Step MimicrySkip(string why)
    {
        Game.NavStop();
        LogError($"找不到坦克玩家可以用乙太複製（{why}），這張圖先不用，受到的傷害會多兩成");
        _mimicrySkippedAt = MapsDone;
        return Step.CHECK_MAP;
    }
}
