using System.Numerics;
using AutoTreasure.Automation;
using Dalamud.Bindings.ImGui;

namespace AutoTreasure;

// The 自動挖寶 tab (start / stop, status, log) and the 設定 tab (the run's settings).
public sealed class AutoTab : IDisposable
{
    private readonly Configuration _config;
    private Runner? _runner;
    private int _lastLogCount;

    public AutoTab(Configuration config) => _config = config;

    private AutoConfig C => _config.Auto;

    public void Dispose()
    {
        _runner?.Dispose();
        BluInstaller.Unload();
    }
    public bool Running => _runner?.Running == true;

    public void Start()
    {
        if (_runner?.Running == true)
            return;
        if (BluInstaller.Busy)
        {
            Plugin.ChatGui.PrintError("[AutoTreasure] 正在換 Boss Mod 的檔案，等它好了再開始");
            return;
        }
        _runner?.Dispose();
        _runner = new Runner(C, MapProfile.ByGrade(C.Grade));
        _runner.Start();
    }

    public void Stop() => _runner?.Stop();
    public void Resume() => _runner?.RequestResume();

    public void Draw()
    {
        var running = _runner?.Running == true;
        var grades = MapProfile.All.Select(m => m.Grade).ToArray();
        var gi = Math.Max(0, Array.IndexOf(grades, C.Grade));
        ImGui.BeginDisabled(running);
        ImGui.SetNextItemWidth(90);
        if (ImGui.Combo("地圖", ref gi, grades))
        {
            C.Grade = grades[gi];
            _config.Save();
        }
        if (MapProfile.ByGrade(C.Grade).BlueMage)
        {
            string[] jobs = ["戰士", "青魔（單刷）"];
            var ji = C.Job == "BlueMage" ? 1 : 0;
            ImGui.SameLine();
            ImGui.SetNextItemWidth(130);
            if (ImGui.Combo("職業", ref ji, jobs))
            {
                C.Job = ji == 1 ? "BlueMage" : "Warrior";
                _config.Save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("青魔：自己一個人，由 BossMod 的「青魔G12」負責輸出、閃避和走位，RotationSolver / Wrath Combo 全程關閉。目前只有 G12");
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.TextDisabled(C.Grade switch
        {
            "G12" => "鱷蜥革：寶物庫是選門型（5 層）或轉盤型（最多 5 關），進去才知道",
            "G14" => "Kumbhiraskin：驚奇百寶城（選門型，5 層）",
            "G15" => "蛇牛革：厄爾庇斯，寶物庫轉盤型（最多 5 關）",
            _ => "Br'aaxskin：Cenote Ja Ja Gural（選門型，5 層）",
        });

        if (!running)
        {
            if (ImGui.Button("開始"))
                Start();
        }
        else
        {
            if (ImGui.Button("停止"))
                Stop();
        }
        if (_runner is { } r)
        {
            ImGui.SameLine();
            if (r.WaitingForPlayer)
            {
                if (ImGui.Button("繼續"))
                    r.RequestResume();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("強欲陷阱暫停時，自己處理完後按這裡繼續（同聊天框輸入 /echo #繼續）");
                ImGui.SameLine();
            }
            ImGui.TextColored(running ? new Vector4(0.5f, 1, 0.5f, 1) : new Vector4(0.7f, 0.7f, 0.7f, 1),
                running ? $"{r.Grade} 執行中：{r.Current}" : $"已停止（{r.Grade}，最後：{r.Current}）");
            ImGui.TextUnformatted($"完成 {r.MapsDone} 張　寶物庫 {r.DungeonRuns} 次　買圖 {r.MapsBought} 張共 {r.GilSpent:N0} gil　錯誤 {r.ErrorCount} 次　完成 {r.RoundsDone} 輪" + (r.Relogins > 0 ? $"　斷線重登 {r.Relogins} 次" : ""));
        }
        if (C.AutoBuy && C.MaxMapPrice <= 0)
            ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), "自動買圖要先在「設定」填每張圖最多付多少 gil（MaxMapPrice）");
        ImGui.TextDisabled("需要：vnavmesh、Lifestream、RotationSolver Reborn 或 Wrath Combo、BossMod 或 BossMod Reborn；建議 XivTreasureParty");
        if (C.GamblePlay && !Plugin.Cards.Works)
            ImGui.TextColored(new Vector4(1, 0.8f, 0.4f, 1), "這個遊戲版本讀不到強欲陷阱的牌面，要等 AutoTreasure 更新");

        ImGui.Separator();
        if (ImGui.BeginChild("log", new Vector2(0, 0), true))
        {
            var lines = _runner?.LogLines ?? [];
            foreach (var line in lines)
            {
                if (line.Contains("[錯誤]", StringComparison.Ordinal))
                    ImGui.TextColored(new Vector4(1, 0.5f, 0.5f, 1), line);
                else
                    ImGui.TextUnformatted(line);
            }
            if (lines.Count != _lastLogCount)
            {
                _lastLogCount = lines.Count;
                ImGui.SetScrollHereY(1);
            }
        }
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------- BossMod.Maps

    private static void DrawPack()
    {
        ImGui.TextWrapped("G12 / G14 / G15 / G17 寶物庫的閃避模組，也會在畫面上顯示強欲陷阱的牌面和建議（自動玩強欲陷阱不需要它）。裝在 Boss Mod（不是 Boss Mod Reborn）上。");
        var bm = PackInstaller.BossModVersion();
        if (bm == null)
            ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), "沒有安裝 Boss Mod：請先從插件庫裝 Boss Mod [TC api13]");
        else if (!PackInstaller.Loadable)
            ImGui.TextWrapped($"Boss Mod {bm} 不會載入這個模組包，裝了也沒有作用。");
        else if (bm != PackInstaller.BuiltFor)
            ImGui.TextColored(new Vector4(1, 0.8f, 0.4f, 1), $"Boss Mod 是 {bm}，模組包是給 {PackInstaller.BuiltFor} 編的，可能載入失敗");
        ImGui.TextUnformatted(PackInstaller.Installed ? $"狀態：已安裝（{File.GetLastWriteTime(PackInstaller.FilePath):yyyy/MM/dd HH:mm}）" : "狀態：未安裝");
        ImGui.BeginDisabled(PackInstaller.Busy);
        if (ImGui.Button(PackInstaller.Installed ? "更新" : "安裝"))
            _ = PackInstaller.Install();
        if (PackInstaller.Installed)
        {
            ImGui.SameLine();
            if (ImGui.Button("移除") && ImGui.GetIO().KeyCtrl)
                PackInstaller.Remove();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("按住 Ctrl 再點");
        }
        ImGui.EndDisabled();
        if (PackInstaller.Status != "")
            ImGui.TextWrapped(PackInstaller.Status);
        ImGui.Spacing();
    }

    // ---------------------------------------------------------------- the blue mage's rotation for G12

    private void DrawBlu()
    {
        ImGui.TextWrapped("青魔單刷 G12 用的自動輸出、閃避和走位（BossMod 的「青魔G12」）。它要改到 Boss Mod 本體，所以是下載改過的 BossMod.dll 把原本的換掉；Boss Mod 更新後會變回原版，再按一次安裝就好。");
        var state = BluInstaller.Look();
        var version = BluInstaller.PackageVersion;
        switch (state)
        {
            case BluInstaller.State.Checking: ImGui.TextUnformatted("狀態：檢查中…"); break;
            case BluInstaller.State.NoBossMod: ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), $"沒有安裝 Boss Mod（要的是 cycleapple 插件庫的 Boss Mod {BluInstaller.PackageBuiltFor}，不是 Boss Mod Reborn）"); break;
            case BluInstaller.State.NotDownloaded: ImGui.TextColored(new Vector4(1, 0.8f, 0.4f, 1), "狀態：未安裝（按安裝會先下載約 5 MB）"); break;
            case BluInstaller.State.BadPackage: ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), "安裝包讀不了，請再按一次安裝（自己放的要先刪掉）：" + BluInstaller.PackagePath); break;
            case BluInstaller.State.WrongVersion:
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, 0.6f, 0.4f, 1));
                ImGui.TextWrapped($"狀態：不能裝。Boss Mod 是 {PackInstaller.BossModVersion()}，青魔 G12 模組只能裝在 cycleapple 插件庫的 Boss Mod {BluInstaller.PackageBuiltFor} 上（換法看 GitHub 說明的「青魔單刷」）");
                ImGui.PopStyleColor();
                break;
            case BluInstaller.State.Installed: ImGui.TextColored(new Vector4(0.5f, 1, 0.5f, 1), $"狀態：已安裝 {version}"); break;
            case BluInstaller.State.NotInstalled: ImGui.TextColored(new Vector4(1, 0.8f, 0.4f, 1), $"狀態：未安裝，或裝的是別的版本（安裝包是 {version}）"); break;
        }
        ImGui.BeginDisabled(BluInstaller.Busy || Running);
        ImGui.BeginDisabled(!BluInstaller.CanInstall);
        if (ImGui.Button((state == BluInstaller.State.Installed ? "重新安裝" : "安裝") + "##blu"))
            _ = BluInstaller.Install();
        ImGui.EndDisabled();
        Tip("會先停用 Boss Mod、換檔案、再啟用，約幾秒，不用關遊戲。換之前的檔案會留著");
        if (BluInstaller.CanRestore)
        {
            ImGui.SameLine();
            if (ImGui.Button("還原##blu") && ImGui.GetIO().KeyCtrl)
                _ = BluInstaller.Restore();
            Tip("按住 Ctrl 再點：換回按安裝之前的 Boss Mod");
        }
        ImGui.EndDisabled();
        if (BluInstaller.Status != "")
            ImGui.TextWrapped(BluInstaller.Status);
        ImGui.Spacing();
    }

    // ---------------------------------------------------------------- settings

    private bool _changed;

    private void Tip(string tip)
    {
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tip);
    }

    private int Int(string label, int value, string tip, int min = 0, int max = 999999999)
    {
        ImGui.SetNextItemWidth(160);
        if (ImGui.InputInt(label, ref value))
        {
            value = Math.Clamp(value, min, max);
            _changed = true;
        }
        Tip(tip);
        return value;
    }

    private float Float(string label, float value, string tip)
    {
        ImGui.SetNextItemWidth(160);
        if (ImGui.InputFloat(label, ref value, 1, 10, "%.1f"))
            _changed = true;
        Tip(tip);
        return value;
    }

    private bool Bool(string label, bool value, string tip)
    {
        if (ImGui.Checkbox(label, ref value))
            _changed = true;
        Tip(tip);
        return value;
    }

    private string Text(string label, string value, string tip)
    {
        ImGui.SetNextItemWidth(160);
        if (ImGui.InputText(label, ref value, 64))
            _changed = true;
        Tip(tip);
        return value;
    }

    private string Choice(string label, string value, string[] options, string tip)
    {
        var i = Math.Max(0, Array.IndexOf(options, value));
        ImGui.SetNextItemWidth(160);
        if (ImGui.Combo(label, ref i, options))
            _changed = true;
        Tip(tip);
        return options[i];
    }

    public void DrawSettings()
    {
        _changed = false;
        ImGui.TextDisabled("滑鼠移到項目上看說明。執行中改設定會馬上生效。");

        if (ImGui.CollapsingHeader("BossMod.Maps 模組包", ImGuiTreeNodeFlags.DefaultOpen))
            DrawPack();

        if (ImGui.CollapsingHeader("青魔 G12 模組", ImGuiTreeNodeFlags.DefaultOpen))
            DrawBlu();

        if (ImGui.CollapsingHeader("基本", ImGuiTreeNodeFlags.DefaultOpen))
        {
            C.MaxRounds = Int("MaxRounds 輪數", C.MaxRounds, "要刷幾輪（一輪 = 買齊 1 張已解讀 + 1 張未解讀（開 SaddlebagMap 時再加鞍囊 1 張）並全部挖完），0 = 無限循環", 0, 9999);
            C.MaxMaps = Int("MaxMaps 張數", C.MaxMaps, "本次最多跑幾張，0 = 不限", 0, 9999);
            C.RotationPlugin = Choice("RotationPlugin 輸出", C.RotationPlugin, ["Auto", "RotationSolver", "WrathCombo"], "自動輸出插件：Auto（有 RotationSolver Reborn 用 RSR，否則用 Wrath Combo）");
            C.BossModPlugin = Choice("BossModPlugin 閃避", C.BossModPlugin, ["Auto", "BossMod", "BossModReborn"], "閃避插件：Auto（有 BossMod 用 BossMod，否則用 BossMod Reborn）。只開 AI 閃避，寶物庫內才開");
            C.EnterDungeon = Bool("EnterDungeon 進寶物庫", C.EnterDungeon, "出現傳送門時是否進入寶物庫");
            C.MaxErrors = Int("MaxErrors 連續錯誤上限", C.MaxErrors, "連續錯誤幾次後停止", 0, 100);
            C.EchoLogs = Choice("EchoLogs 聊天框訊息", C.EchoLogs, ["All", "Errors", "None"], "聊天框要顯示哪些訊息（視窗的紀錄一律全部顯示）");
            C.AutoRelogin = Bool("AutoRelogin 斷線自動重登", C.AutoRelogin, "斷線被踢回標題畫面時，自動關掉錯誤訊息、用 Lifestream 登入同一隻角色，登入後接著挖寶（在寶物庫裡斷線的話先離開寶物庫）");
            C.ReloginTries = Int("ReloginTries 重登次數", C.ReloginTries, "每次斷線最多嘗試登入幾次（伺服器忙碌、登入失敗會再試），都失敗就停止", 1, 50);
        }

        if (ImGui.CollapsingHeader("青魔（G12 單刷）"))
        {
            C.BluWaitMax = Int("BluWaitMax 等技能秒數", C.BluWaitMax, "開挖前等超振動，寶物庫每一層開打前等長冷卻技能（2 分鐘的那些）和魔力回來，最多等幾秒；等不到就直接繼續", 0, 600);
            C.BluMimicry = Bool("BluMimicry 自動乙太複製", C.BluMimicry, "身上沒有坦克的乙太複製時，出發挖寶前對附近的坦克玩家使用；附近沒有就到買圖城市的大水晶旁找");
            C.BluMimicryWait = Int("BluMimicryWait 等坦克秒數", C.BluMimicryWait, "在城裡最多等幾秒看有沒有坦克玩家經過；等不到這張圖就不用乙太複製直接去挖", 0, 1800);
        }

        if (ImGui.CollapsingHeader("買圖"))
        {
            C.AutoBuy = Bool("AutoBuy 自動買圖", C.AutoBuy, "圖不夠時自動到市場板買圖（維持身上 1 張已解讀 + 1 張未解讀）。事前記得在市場板把要買的地圖加入「我的最愛」");
            C.SaddlebagMap = Bool("SaddlebagMap 陸行鳥鞍囊放一張", C.SaddlebagMap, "（測試）一輪多買一張放進陸行鳥鞍囊：買齊 1 張已解讀 + 背包 1 張 + 鞍囊 1 張再出發，背包和已解讀的挖完後從鞍囊拿出來挖。鞍囊要有空格");
            C.MaxMapPrice = Int("MaxMapPrice 每張上限", C.MaxMapPrice, "每張圖最多付多少 gil（自動買圖時必填，0 = 未設定，開始時會停止）");
            C.GilFloor = Int("GilFloor 保留 gil", C.GilFloor, "買完後身上至少保留多少 gil");
            C.CrossWorld = Bool("CrossWorld 跨伺服器", C.CrossWorld, "每次買圖前查 Universalis，傳送到資料中心內地圖最便宜的伺服器買圖並挖寶（需要 Lifestream）");
            C.DataCenter = Text("DataCenter 資料中心", C.DataCenter, "要比價的資料中心（Universalis 上的名稱，繁中服是「陸行鳥」）");
            C.MarketTerritoryId = Int("MarketTerritoryId 城市", C.MarketTerritoryId, "買圖的城市地區 ID（129 = 利姆薩·羅敏薩下層甲板，傳送到該區大水晶）", 0, 9999);
            C.MarketAetheryte = Text("MarketAetheryte 以太之光", C.MarketAetheryte, "買圖城市的以太之光名稱（留空 = 依地區 ID 自動從遊戲資料取）");
            C.MarketX = Float("MarketX", C.MarketX, "傳送到大水晶後要走去的市場板位置 X");
            C.MarketY = Float("MarketY", C.MarketY, "市場板位置 Y（高度）");
            C.MarketZ = Float("MarketZ", C.MarketZ, "市場板位置 Z");
            C.FavoritesCallback = Text("FavoritesCallback", C.FavoritesCallback, "打開市場板「我的最愛」清單的 callback 參數（實測事件 12 會顯示我的最愛）");
            C.MarketBoardName = Text("MarketBoardName 市場板名稱", C.MarketBoardName, "市場板物件名稱（留空 = 自動從遊戲資料取）");
        }

        if (ImGui.CollapsingHeader("野外"))
        {
            C.HumanMove = Bool("HumanMove 走路像人", C.HumanMove, "在寶物庫外面：上坐騎時就把整段飛行算好（爬升、平飛、滑降，不會停在半空中），直接落在藏寶點旁；走路會順著轉彎、路長會衝刺，進到可以挖／可以開的距離就停；每個動作前停頓的時間不固定。關掉就是直接飛到定點再動作");
            C.FlagWait = Int("FlagWait 等旗標秒數", C.FlagWait, "解讀後等藏寶點旗標的秒數（XivTreasureParty 自動打，或你手動插）", 0, 3600);
            C.WalkRadius = Float("WalkRadius 下坐騎距離", C.WalkRadius, "飛到離旗標多近就下坐騎改走路");
            C.DigRadius = Float("DigRadius 開挖距離", C.DigRadius, "距離旗標多近開始挖寶");
            C.LeashRadius = Float("LeashRadius 離寶箱上限", C.LeashRadius, "野外戰鬥時離寶箱多遠就走回寶箱旁，太遠陷阱戰鬥會被重置");
            C.FieldDodge = Bool("FieldDodge 野外閃避（測試）", C.FieldDodge, "野外開寶箱跑出來的陷阱魔物也開 BossMod 閃避 AI（原本只在寶物庫內開）。離寶箱超過 LeashRadius 會先關掉 AI 走回寶箱旁，到了再打開");
            C.FieldLootDelay = Int("FieldLootDelay 開箱前等待", C.FieldLootDelay, "野外打完怪後等幾秒再開寶箱", 0, 120);
            C.PortalWait = Int("PortalWait 等傳送門", C.PortalWait, "開箱後等待傳送門出現的秒數", 0, 300);
            C.ChestName = Text("ChestName 野外寶箱", C.ChestName, "野外寶箱物件名稱");
            C.PortalName = Text("PortalName 傳送門", C.PortalName, "傳送門物件名稱");
        }

        if (ImGui.CollapsingHeader("寶物庫"))
        {
            C.EnemyWait = Int("EnemyWait 等怪秒數", C.EnemyWait, "選門型寶物庫戰鬥開始後最多等幾秒找敵人（怪物出現前可能有動畫）", 0, 600);
            C.RouletteWait = Int("RouletteWait 輪盤等怪", C.RouletteWait, "轉盤型寶物庫（G12 轉盤、G15）戰鬥開始後最多等幾秒找敵人（會先播 30 秒以上的輪盤動畫）", 0, 600);
            C.SphereName = Text("SphereName 召喚魔法陣", C.SphereName, "轉盤型寶物庫的魔法球物件名稱");
            C.EnemySearchRange = Float("EnemySearchRange 掃描範圍", C.EnemySearchRange, "寶物庫內掃描敵人的範圍（判斷怪物出現、是否打完；不會選取目標）");
            C.DungeonChestName = Text("DungeonChestName 寶箱", C.DungeonChestName, "寶物庫寶箱物件名稱（空白 = 同野外寶箱）");
            C.DoorName = Text("DoorName 門", C.DoorName, "寶物庫兩扇門的物件名稱");
            C.DoorChoice = Choice("DoorChoice 選門", C.DoorChoice, ["Random", "First"], "沒有發光提示時怎麼選門：Random（隨機）/ First（第一個找到的）");
            C.DoorHintWait = Int("DoorHintWait 等提示", C.DoorHintWait, "選門前等幾秒看有沒有「右側／左側的門發光了！」提示", 0, 120);
            C.DoorAnimWait = Int("DoorAnimWait 開門動畫", C.DoorAnimWait, "互動門之後等開門（或關門）動畫幾秒，動畫結束才走進去", 0, 120);
            C.PassageDistance = Float("PassageDistance 穿門距離", C.PassageDistance, "穿過門後再往前走多遠去踩傳送法陣");
            C.ExitPortalName = Text("ExitPortalName 退出點", C.ExitPortalName, "寶物庫第 5 層後離開用的傳送門物件名稱");
        }

        if (ImGui.CollapsingHeader("強欲陷阱（選門型）"))
        {
            C.GamblePlay = Bool("GamblePlay 自動玩", C.GamblePlay, "讀牌面自動挑戰、選大小、收手，不用另外裝東西；關閉或讀不到牌時一律放棄，中途出狀況會暫停等你處理");
            C.GambleBigName = Text("GambleBigName 大", C.GambleBigName, "「大」魔法球的物件名稱");
            C.GambleSmallName = Text("GambleSmallName 小", C.GambleSmallName, "「小」魔法球的物件名稱");
        }

        if (_changed)
            _config.Save();
    }
}
