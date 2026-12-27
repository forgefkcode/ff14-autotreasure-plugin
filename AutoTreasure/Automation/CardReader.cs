using Dalamud.Hooking;

namespace AutoTreasure.Automation;

// Gambler's Lure (強欲陷阱, high or low): what the cards show and what to do, from the game's own events. The card faces above
// the coffer are EObj 2007457; the server reveals a face with an EObjAnimation where p1 == p2 == a single bit and card = bit
// index - 3 (0x10 = 1 ... 0x1000 = 9). Decoding from McVaxius/ADS (HigherLowerCardVfxSolverService). The same BaseId is also used for other vault effects, so faces only count while a lure is running.
// Strategy (same as McVaxius/LootGoblin TreasureHighLowSolver): card <= 5 -> higher, else lower; before challenge N, cash out
// when the card is in the stop set for N.
// This part knows nothing of the game, only of its events. Line() gives the state as
// "VaultHL phase=<decide|pick|result|done> n=<challenge> x=<multiplier> card=<0-9> pick=<none|high|low>
// act=<challenge|cashout|high|low|wait|done> | <readable summary>", the same line as BossMod.Maps prints to chat.
public sealed class LureCards
{
    public const uint CardId = 2007457;
    public const uint LogFirst = LogTie, LogLast = LogFailed;

    private const uint LogTie = 6965; // 強欲陷阱沒有被完全解除……
    private const uint LogChallenge = 6966; // 挑戰第N次的陷阱解除！ (arg: N)
    private const uint LogStart = 6967; // 強欲陷阱發動了！
    private const uint LogDeclined = 6968; // 沒有挑戰強欲陷阱的解除……
    private const uint LogSuccess = 6969; // 強欲陷阱解除成功了，財寶的數量增加到了開始時的N倍！ (arg: N)
    private const uint LogCashOut = 6970; // 強欲陷阱解除中斷了，獲得了開始時N倍的財寶！
    private const uint LogAllSuccess = 6971; // 所有強欲陷阱都成功解除了，獲得了開始時N倍的財寶！
    private const uint LogFailed = 6972; // 強欲陷阱解除失敗，失去了所有的財寶……

    private const uint ChoiceP1 = 0x0010, ChoiceP2 = 0x0020; // EObjAnimation on the 大 / 小 orb the player picked
    private const double Idle = 330; // the challenge window counts down from 300 s

    private enum Phase { None, Decide, Pick, Result, Done }

    private Phase _phase;
    private double _lastEvent;
    private string _told = "", _ending = "";
    private int _challenge, _multiplier = 1, _picked; // _picked: +1 大, -1 小, 0 none yet
    private int? _card; // the face the next guess is compared with

    public void Clear() => (_phase, _told) = (Phase.None, "");

    private bool Active(double now) => _phase != Phase.None && now - _lastEvent < Idle;

    private void Begin()
    {
        (_phase, _challenge, _multiplier, _card, _picked, _ending) = (Phase.Decide, 1, 1, null, 0, "");
        _told = "";
    }

    public void OnLog(uint id, int arg, double now)
    {
        switch (id)
        {
            case LogStart:
                Begin();
                break;
            case LogChallenge:
                if (!Active(now) || _phase == Phase.Done)
                    Begin();
                (_challenge, _picked, _phase) = (arg, 0, Phase.Pick);
                break;
            case LogTie:
                if (Active(now))
                    _phase = Phase.Pick; // same challenge goes on with a newly dealt card
                break;
            case LogSuccess:
                if (!Active(now))
                    return;
                (_multiplier, _challenge, _phase) = (arg, arg, Phase.Decide); // the next challenge number equals the new multiplier
                break;
            case LogDeclined or LogCashOut or LogAllSuccess or LogFailed:
                if (!Active(now))
                    return;
                _phase = Phase.Done;
                _ending = id switch
                {
                    LogDeclined => "沒有挑戰",
                    LogCashOut => $"收手，拿到 {arg} 倍",
                    LogAllSuccess => $"全部成功，拿到 {arg} 倍",
                    _ => "失敗，寶物全沒了",
                };
                break;
            default:
                return;
        }
        _lastEvent = now;
    }

    // orb: +1 the 大 orb, -1 the 小 orb, 0 something else
    public void OnAnimation(uint baseId, int orb, uint p1, uint p2, double now)
    {
        if (!Active(now) || _phase == Phase.Done)
            return;
        if (p1 == ChoiceP1 && p2 == ChoiceP2 && orb != 0)
        {
            (_picked, _lastEvent) = (orb, now);
            return;
        }
        if (baseId != CardId || p1 != p2 || !BitOperations.IsPow2(p1))
            return;
        var face = BitOperations.TrailingZeroCount(p1) - 3;
        if (face is < 1 or > 9)
            return;
        if (_picked != 0 && _card != null)
        {
            // the face revealed after a pick; it is also the base card of the next challenge
            _picked = 0;
            if (_phase == Phase.Pick)
                _phase = Phase.Result; // the success / tie message can arrive in the same frame, before or after this
        }
        else if (_phase == Phase.Result)
        {
            _phase = Phase.Pick; // after a tie the same challenge goes on with a newly dealt card
        }
        (_card, _lastEvent) = (face, now);
    }

    private static bool ShouldCashOut(int challenge, int card) => challenge switch
    {
        <= 1 => false,
        2 => card == 5,
        3 => card is >= 4 and <= 6,
        _ => card is >= 3 and <= 7,
    };

    private static string Direction(int card) => card <= 5 ? "選大" : "選小";

    private string Advice() => _phase switch
    {
        Phase.Done => _ending,
        Phase.Pick => _card is { } c ? $"牌面 {c} → {Direction(c)}" : "等牌翻開",
        Phase.Result => "等結果",
        Phase.Decide when _card is not { } || _challenge <= 1 => "挑戰（第 1 次一律挑戰）",
        Phase.Decide => ShouldCashOut(_challenge, _card!.Value)
            ? $"牌面 {_card} → 收手（按「不挑戰解除陷阱」）"
            : $"牌面 {_card} → 挑戰，接著{Direction(_card.Value)}",
        _ => "",
    };

    private string Action() => _phase switch
    {
        Phase.Decide => _card is { } c && ShouldCashOut(_challenge, c) ? "cashout" : "challenge",
        Phase.Pick => _picked == 0 && _card is { } c ? (c <= 5 ? "high" : "low") : "wait",
        Phase.Done => "done",
        _ => "wait",
    };

    // the state when it is new, once per frame after all of the frame's events: the success / tie message and the revealed
    // face arrive in the same frame in either order
    public string? Line(double now)
    {
        if (!Active(now))
            return null;
        var pick = _picked > 0 ? "high" : _picked < 0 ? "low" : "none";
        var line = $"VaultHL phase={_phase.ToString().ToLowerInvariant()} n={_challenge} x={_multiplier} card={_card ?? 0} pick={pick} act={Action()} | 強欲陷阱 第 {_challenge} 次，目前 {_multiplier} 倍：{Advice()}";
        return line == _told ? null : _told = line;
    }
}

// Feeds LureCards from the game while a run is going on. Any Boss Mod will do (or none): it is not needed for this.
public sealed unsafe class CardReader : IDisposable
{
    private delegate void ActorControlDelegate(uint actorId, uint category, uint p1, uint p2, uint p3, uint p4, uint p5, uint p6, ulong targetId, byte replaying);
    private delegate void* SystemLogDelegate(uint entityId, uint logMessageId, int* args, byte argCount);

    private const uint EObjAnimation = 413;

    private readonly Hook<ActorControlDelegate>? _control;
    private readonly Hook<SystemLogDelegate>? _log;
    private readonly LureCards _cards = new();
    private readonly List<(uint Id, int Arg)> _logs = [];
    private readonly List<(uint Actor, uint P1, uint P2)> _animations = [];
    private Action<string>? _output;
    private AutoConfig? _config;
    private uint _territory;

    // false: the game's functions were not found (after a game update), the cards cannot be read
    public bool Works { get; private set; }

    public CardReader()
    {
        try
        {
            // signatures as in Boss Mod (WorldStateGameSync)
            _control = Plugin.Interop.HookFromSignature<ActorControlDelegate>("E8 ?? ?? ?? ?? 0F B7 0B 83 E9 64", OnActorControl);
            _log = Plugin.Interop.HookFromSignature<SystemLogDelegate>("E8 ?? ?? ?? ?? E9 ?? ?? ?? ?? 0F B6 47 28", OnSystemLog);
            Works = true;
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Gambler's Lure card reading");
        }
    }

    public void Start(AutoConfig config, Action<string> output)
    {
        if (!Works)
            return;
        Stop();
        _cards.Clear();
        try
        {
            _control!.Enable();
            _log!.Enable();
        }
        catch (Exception e)
        {
            // the run goes on without the cards
            Plugin.Log.Error(e, "Gambler's Lure card reading");
            Works = false;
            Disable();
            return;
        }
        (_config, _output, _territory) = (config, output, Plugin.ClientState.TerritoryType);
        Plugin.Framework.Update += OnUpdate;
    }

    public void Stop()
    {
        if (_output == null)
            return;
        Plugin.Framework.Update -= OnUpdate;
        _output = null;
        Disable();
    }

    private void Disable()
    {
        try
        {
            _control!.Disable();
            _log!.Disable();
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Gambler's Lure card reading");
        }
        _logs.Clear();
        _animations.Clear();
    }

    public void Dispose()
    {
        Stop();
        _control?.Dispose();
        _log?.Dispose();
    }

    private void OnActorControl(uint actorId, uint category, uint p1, uint p2, uint p3, uint p4, uint p5, uint p6, ulong targetId, byte replaying)
    {
        _control!.Original(actorId, category, p1, p2, p3, p4, p5, p6, targetId, replaying);
        if (category == EObjAnimation)
            _animations.Add((actorId, (ushort)p1, (ushort)p2)); // 16 bits, as in Boss Mod
    }

    private void* OnSystemLog(uint entityId, uint logMessageId, int* args, byte argCount)
    {
        var arg = args != null && argCount > 0 ? args[0] : 0;
        var res = _log!.Original(entityId, logMessageId, args, argCount);
        if (logMessageId is >= LureCards.LogFirst and <= LureCards.LogLast)
            _logs.Add((logMessageId, arg));
        return res;
    }

    // messages first, then the animations: the same order as in Boss Mod
    private void OnUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        var now = Environment.TickCount64 / 1000.0;
        if (_territory != Plugin.ClientState.TerritoryType)
        {
            _territory = Plugin.ClientState.TerritoryType;
            _cards.Clear();
        }
        foreach (var (id, arg) in _logs)
            _cards.OnLog(id, arg, now);
        _logs.Clear();
        foreach (var (actor, p1, p2) in _animations)
        {
            if (Plugin.Objects.SearchByEntityId(actor) is not { } obj)
                continue;
            var name = obj.Name.TextValue;
            var orb = name == _config!.GambleBigName ? 1 : name == _config.GambleSmallName ? -1 : 0;
            _cards.OnAnimation(obj.BaseId, orb, p1, p2, now);
        }
        _animations.Clear();
        if (_cards.Line(now) is { } line)
            _output!(line);
    }
}
