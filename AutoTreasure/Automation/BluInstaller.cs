using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace AutoTreasure.Automation;

// Installs the blue mage rotation for G12 (Runner.Blu.cs needs it) from a package. BossMod only looks for
// rotations inside its own DLL, so unlike BossMod.Maps this cannot be a separate module: the package holds a whole
// BossMod.dll, built for one version of BossMod, and replaces the installed one. An update of BossMod brings the original
// back; installing again fixes that.
// Dalamud reads plugin DLLs into memory, so the file can be replaced while the game runs: BossMod is disabled, the files are
// swapped, BossMod is enabled again. What was there before is kept for Restore.
//
// Package: BossMod.dll, preset.json, info.json with Version (shown), BuiltFor (BossMod's version) and DllMd5, and maybe
// BossMod.pdb. It is downloaded from this repository's release bossmod-blu-g12; only the exact file named here is accepted.
// A package put into this plugin's config folder by hand (OwnPackage) goes before that.
public static class BluInstaller
{
    private const string OwnPackage = "BossMod-BLU-G12.zip";
    private const string PackageName = "BossMod-BLU-G12-1.0.zip", PackageSha256 = "303e12093196f190efeacf63ee0ffc4ad04a144393989656c9e4bd6a7c0b86fc";
    private const string Url = "https://github.com/forgefkcode/ff14-autotreasure-plugin/releases/download/bossmod-blu-g12/" + PackageName;
    public const string BuiltFor = "0.1.4.3"; // of the package at Url
    private const string BossMod = "BossMod", Backup = ".bak-autotreasure", Mark = ".autotreasure-md5"; // Mark: the DLL last installed here
    private const double SwitchWait = 30; // seconds for disabling / enabling BossMod
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    private sealed record Info(string Version, string BuiltFor, string DllMd5);

    public enum State { Checking, NoBossMod, NotDownloaded, BadPackage, WrongVersion, Installed, NotInstalled }

    public static bool Busy { get; private set; }
    public static string Status { get; private set; } = "";
    public static string PackageVersion => _info?.Version ?? "";
    public static string PackageBuiltFor => _info?.BuiltFor ?? BuiltFor;
    private static string InConfig(string name) => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), name);
    public static string PackagePath => File.Exists(InConfig(OwnPackage)) ? InConfig(OwnPackage) : InConfig(PackageName);

    private static Info? _info;
    private static (string Path, DateTime At, long Length)? _packageRead, _dllRead;
    private static string _dllMd5 = "";
    private static Task? _reading;
    private static DateTime _lookedAt;
    private static State _state = State.Checking;
    private static bool _disabled; // BossMod, by this
    private static readonly CancellationTokenSource Unloaded = new();
    public static bool CanInstall => _state is State.NotDownloaded or State.NotInstalled or State.Installed
        || _state == State.BadPackage && Path.GetFileName(PackagePath) == PackageName; // that one is downloaded again

    // .../installedPlugins/AutoTreasure/<version>/AutoTreasure.dll -> .../installedPlugins/BossMod/<version>/BossMod.dll
    public static string? DllPath()
    {
        if (PackInstaller.BossModVersion() is not { } version
            || Plugin.PluginInterface.AssemblyLocation.Directory?.Parent?.Parent?.FullName is not { } plugins)
            return null;
        var path = Path.Combine(plugins, BossMod, version, "BossMod.dll");
        return File.Exists(path) ? path : null;
    }

    public static bool CanRestore => DllPath() is { } dll && File.Exists(dll + Backup);

    // for the settings tab, every frame: looks at the files at most every 2 s, and hashes the DLL (50 MB) in the background
    // when it has changed
    public static State Look()
    {
        if (Busy || _reading is { IsCompleted: false } || DateTime.Now - _lookedAt < TimeSpan.FromSeconds(2))
            return _state;
        _lookedAt = DateTime.Now;
        try
        {
            if (DllPath() is not { } dll)
                return _state = State.NoBossMod;
            if (!File.Exists(PackagePath))
            {
                (_info, _packageRead) = (null, null);
                return _state = PackInstaller.BossModVersion() == BuiltFor ? State.NotDownloaded : State.WrongVersion;
            }
            (string, DateTime, long) Stamp(string p) => (p, File.GetLastWriteTimeUtc(p), new FileInfo(p).Length);
            var (package, installed) = (Stamp(PackagePath), Stamp(dll));
            if (_packageRead != package || _dllRead != installed)
            {
                _reading = Task.Run(() =>
                {
                    try
                    {
                        (_info, _dllMd5) = (ReadInfo(), Md5(dll));
                    }
                    catch (Exception e)
                    {
                        (_info, _dllMd5) = (null, "");
                        Status = "讀不了安裝包：" + e.Message;
                    }
                    (_packageRead, _dllRead) = (package, installed);
                });
                return _state = State.Checking;
            }
            if (_info == null)
                return _state = State.BadPackage;
            return _state = _dllMd5 == _info.DllMd5 ? State.Installed
                : PackInstaller.BossModVersion() != _info.BuiltFor ? State.WrongVersion : State.NotInstalled;
        }
        catch (Exception e)
        {
            Status = "檢查失敗：" + e.Message;
            return _state;
        }
    }

    private static Info ReadInfo()
    {
        using var zip = ZipFile.OpenRead(PackagePath);
        using var s = Entry(zip, "info.json").Open();
        var info = JsonSerializer.Deserialize<Info>(s) ?? throw new InvalidDataException("info.json 是空的");
        return info with { DllMd5 = info.DllMd5.ToLowerInvariant() };
    }

    private static ZipArchiveEntry Entry(ZipArchive zip, string name) =>
        zip.GetEntry(name) ?? throw new InvalidDataException($"安裝包裡沒有 {name}");

    private static string Md5(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(MD5.HashData(f)).ToLowerInvariant();
    }

    // the package from the release, unless there is one already. It is looked at before it gets its name
    private static async Task Download()
    {
        var path = PackagePath;
        if (Path.GetFileName(path) == OwnPackage)
            return;
        if (File.Exists(path) && Sha256(await File.ReadAllBytesAsync(path)) == PackageSha256)
            return;
        Status = "安裝中：下載安裝包（約 5 MB）…";
        var bytes = await Http.GetByteArrayAsync(Url, Unloaded.Token);
        if (Sha256(bytes) != PackageSha256)
            throw new InvalidDataException("下載的安裝包不完整，請再按一次");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path + ".tmp", bytes);
        File.Move(path + ".tmp", path, true);
        Status = "安裝中…";
    }

    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static Task Install() => Swap("安裝", Download, dll =>
    {
        // unpacked next to the installed one first, so that a bad package changes nothing
        var info = ReadInfo();
        if (PackInstaller.BossModVersion() != info.BuiltFor)
            throw new InvalidOperationException($"安裝包是給 Boss Mod {info.BuiltFor} 的，現在裝的是 {PackInstaller.BossModVersion()}");
        var pdb = Path.ChangeExtension(dll, ".pdb");
        List<(string, string)> files = [(dll + ".new", dll)];
        string preset;
        using (var zip = ZipFile.OpenRead(PackagePath))
        {
            Entry(zip, "BossMod.dll").ExtractToFile(dll + ".new", true);
            if (zip.GetEntry("BossMod.pdb") is { } symbols)
            {
                symbols.ExtractToFile(pdb + ".new", true);
                files.Add((pdb + ".new", pdb));
            }
            using var r = new StreamReader(Entry(zip, "preset.json").Open());
            preset = r.ReadToEnd();
        }
        if (Md5(dll + ".new") != info.DllMd5)
            throw new InvalidDataException("安裝包裡的 BossMod.dll 不完整");
        // The first one is what Restore brings back: a newer package must not replace it by an older package's DLL. A DLL that
        // came from neither (put there by hand) is kept under its own name
        var installed = Md5(dll);
        if (installed != info.DllMd5)
        {
            if (!File.Exists(dll + Backup))
                Keep(dll, pdb, Backup);
            else if (installed != Md5(dll + Backup) && (!File.Exists(dll + Mark) || File.ReadAllText(dll + Mark) != installed))
                Keep(dll, pdb, $"{Backup}-{DateTime.Now:yyyyMMdd-HHmmss}");
        }
        if (files.Count == 1 && File.Exists(pdb + Backup))
            files.Add((pdb, "")); // the original's, it does not belong to this DLL
        File.WriteAllText(dll + Mark, info.DllMd5);
        return (files, preset, $"已安裝青魔 G12 模組 {info.Version}");
    });

    private static void Keep(string dll, string pdb, string suffix)
    {
        if (File.Exists(pdb))
            File.Copy(pdb, pdb + suffix, true);
        File.Copy(dll, dll + suffix + ".tmp", true);
        File.Move(dll + suffix + ".tmp", dll + suffix);
    }

    public static Task Restore() => Swap("還原", null, dll =>
    {
        var pdb = Path.ChangeExtension(dll, ".pdb");
        File.Copy(dll + Backup, dll + ".new", true);
        List<(string, string)> files = [(dll + ".new", dll)];
        if (File.Exists(pdb + Backup))
        {
            File.Copy(pdb + Backup, pdb + ".new", true);
            files.Add((pdb + ".new", pdb));
        }
        return (files, null, "已還原成安裝前的 Boss Mod");
    });

    private delegate (List<(string From, string To)> Files, string? Preset, string Done) Prepare(string dll);

    private static async Task Swap(string what, Func<Task>? first, Prepare prepare)
    {
        if (Busy)
            return;
        Busy = true;
        Status = what + "中…";
        string? dll = null;
        var disabled = false;
        try
        {
            dll = DllPath() ?? throw new InvalidOperationException("找不到 Boss Mod 的檔案");
            var path = dll;
            if (first != null)
                await Task.Run(first);
            var (files, preset, done) = await Task.Run(() => prepare(path));
            Unloaded.Token.ThrowIfCancellationRequested();
            if (Game.PluginState(BossMod) == true)
            {
                Status = $"{what}中：停用 Boss Mod…";
                (_disabled, disabled) = (true, true);
                await Command("/xldisableplugin " + BossMod);
                if (!await Until(() => Game.PluginState(BossMod) == false))
                    throw new TimeoutException("Boss Mod 沒有停用");
            }
            await Task.Run(() =>
            {
                foreach (var (from, to) in files)
                {
                    if (to == "")
                        File.Delete(from);
                    else
                        File.Move(from, to, true);
                }
            });
            if (disabled)
            {
                Status = $"{what}中：啟用 Boss Mod…";
                await Command("/xlenableplugin " + BossMod);
                (_disabled, disabled) = (false, false);
                if (!await Until(() => Game.PluginState(BossMod) == true))
                    throw new TimeoutException("檔案換好了，但 Boss Mod 沒有重新啟用，請到 /xlplugins 啟用");
                if (preset != null)
                {
                    await Task.Delay(2000); // it registers its calls a moment after loading
                    var ok = await Plugin.Framework.RunOnFrameworkThread(() => Game.BossModHasPreset(Runner.BluPreset, Runner.BluModule) || Game.BossModAddPreset(preset));
                    if (!ok)
                        throw new InvalidOperationException($"檔案換好了，但加不進「{Runner.BluPreset}」預設，請在 Boss Mod 的自動循環設定裡看看");
                }
            }
            else if (preset != null)
            {
                done += "。Boss Mod 目前是停用的，啟用後再按一次安裝來加入預設";
            }
            Status = done;
        }
        catch (Exception e)
        {
            Status = $"{what}失敗：{e.Message}";
            Plugin.Log.Error(e, "Blue mage module: " + what);
            if (disabled)
                await Command("/xlenableplugin " + BossMod);
            _disabled = false;
            if (dll != null)
                await Task.Run(() => DeleteUnpacked(dll));
        }
        finally
        {
            Busy = false;
            _lookedAt = default;
        }
    }

    private static void DeleteUnpacked(string dll)
    {
        try
        {
            File.Delete(dll + ".new");
            File.Delete(Path.ChangeExtension(dll, ".pdb") + ".new");
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Deleting unpacked files");
        }
    }

    // this plugin is unloaded in the middle of it: do not leave BossMod disabled
    public static void Unload()
    {
        Unloaded.Cancel();
        if (_disabled)
            Game.Command("/xlenableplugin " + BossMod);
        _disabled = false;
    }

    private static Task Command(string c) => Plugin.Framework.RunOnFrameworkThread(() => Game.Command(c));

    private static async Task<bool> Until(Func<bool> done)
    {
        var until = DateTime.Now.AddSeconds(SwitchWait);
        while (DateTime.Now < until)
        {
            if (await Plugin.Framework.RunOnFrameworkThread(done))
                return true;
            await Task.Delay(300);
        }
        return false;
    }
}
