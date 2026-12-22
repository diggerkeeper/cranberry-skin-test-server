using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Cranberry.Launcher.Core;

public static partial class GameProcess
{
    public static ProcessStartInfo StartInfo(string directory, GameLaunch launch)
    {
        if (!Regex.IsMatch(launch.Ticket, "^cb1\\.[A-Fa-f0-9]{64}$")
            || !Regex.IsMatch(launch.LoginAddress, @"^[a-zA-Z0-9.\-]+:[0-9]{1,5}$")
            || !int.TryParse(launch.LoginAddress.Split(':')[^1], out int port) || port is < 1 or > 65535)
            throw new InvalidDataException("Server returned invalid game launch details.");
        string configPath = GameInstaller.SafePath(directory, "CranberryClient.ini");
        string original = GameInstaller.SafePath(directory, "ClientConfig.ini");
        string config = File.Exists(original) ? File.ReadAllText(original) : DefaultConfig;
        if (Regex.IsMatch(config, @"(?m)^Server=.*$")) config = Regex.Replace(config, @"(?m)^Server=.*$", "Server=" + launch.LoginAddress);
        else config = "Server=" + launch.LoginAddress + "\r\n" + config;
        File.WriteAllText(configPath, config);
        var info = new ProcessStartInfo(GameInstaller.SafePath(directory, "H1Z1.exe"))
        { WorkingDirectory = Path.GetFullPath(directory), UseShellExecute = false };
        string locale = GameLocale(directory);
        foreach (string arg in new[] { "inifile=CranberryClient.ini", "sessionid=" + launch.Ticket,
            "Internationalization:Locale=" + locale, "LaunchPad:Ufp=0", "LaunchPad:SessionId=0", "LaunchPad:Locale=" + locale })
            info.ArgumentList.Add(arg);
        return info;
    }

    /// <summary>The language Asset Studio's settings chose (game-language.txt in the CranberryCommunity data
    /// folder, e.g. "zh_CN"), when this install has that language's text files; English otherwise.</summary>
    public static string GameLocale(string directory, string? settingFile = null)
    {
        const string English = "en_US";
        try
        {
            settingFile ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CranberryCommunity", "game-language.txt");
            if (!File.Exists(settingFile) || new FileInfo(settingFile).Length > 64) return English;
            string wanted = File.ReadAllText(settingFile).Trim();
            if (!Regex.IsMatch(wanted, "^[a-z]{2}_[A-Z]{2}$")) return English;
            string stem = Path.Combine(directory, "Locale", wanted.ToLowerInvariant() + "_data");
            return File.Exists(stem + ".dat") && File.Exists(stem + ".dir") ? wanted : English;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return English; }
    }

    public const string DefaultConfig = """
World=None
Server=127.0.0.1:20042
usenewui=1
SessionId=0

[Environment]
Sku=2
[GameSettings]
FirstPerson=1
[Paths]
PathScripts=.\Resources\Scripts\
PathUiModules=.\UI\UiModules\
[SoeData]
FilesystemRoot=.
[Libraries]
GraphicsDataPath=GraphicsData
[AssetDelivery]
DirectThreadCount=3
DirectEnabled=1
IndirectEnabled=1
AdditionalPaths=.\CommonData\;.\GraphicsData\
PackFileDir=.\Resources\Assets
[LoadingScreen]
LoadingScreenMusicId=16313
[CrashReporter]
Address=127.0.0.1:15081
NoUploadFromInit=1
[WallOfData]
Collecting=0
[Logging]
Address=
LocalLogLevel=1
[InfiniteLoopMonitor]
TimeoutSeconds=60
[LodBins]
Character=5,20,50
Vehicle=4,16,40
""";
}
