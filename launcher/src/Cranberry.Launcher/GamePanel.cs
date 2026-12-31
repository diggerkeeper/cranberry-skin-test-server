using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using Cranberry.Launcher.Core;

namespace Cranberry.Launcher;

/// <summary>
/// The F8 menu: drawn over the game window, steered with the arrow keys, and never given the focus,
/// so the game keeps running and keeps its own keys while it is open. It needs the game windowed or
/// borderless; an exclusive full-screen game covers every other window.
/// </summary>
internal sealed class GamePanel : Form
{
    private enum Kind { Menu, Action, Toggle, Slider, Number }

    private sealed class Row
    {
        public Kind Kind;
        public string Label = "", Detail = "";
        public string Command = "";
        public Func<IReadOnlyList<Row>>? Children;
        public bool Confirm;
        public string StateKey = "";
        public string Off = "";
        public float Min, Max, Step, Value;
        public Func<float, string>? Show;
        public Func<float, string>? Send;
        public string Typed = "";
        public bool Accent;
    }

    private sealed class Page(string title, IReadOnlyList<Row> rows)
    {
        public string Title = title;
        public IReadOnlyList<Row> Rows = rows;
        public int Index, Top;
    }

    private const int PanelWidth = 372, HeaderHeight = 74, RowHeight = 38, FooterHeight = 82, VisibleRows = 11;
    private static readonly Color Back = Color.FromArgb(18, 18, 19), Line = Color.FromArgb(48, 48, 50),
        Picked = Color.FromArgb(52, 38, 36), Ink = Color.FromArgb(240, 238, 233), Soft = Color.FromArgb(158, 156, 151),
        Red = Color.FromArgb(214, 62, 46), Green = Color.FromArgb(150, 186, 108);

    private readonly string _folder, _lang;
    private readonly string? _root;
    private readonly int _game;
    private readonly KeyboardHook _hook;
    private readonly Stack<Page> _pages = new();
    private readonly Queue<string> _outbox = new();
    private readonly Dictionary<string, string> _state = [];
    private readonly Font _title, _label, _small;
    private string _reply = "", _replyStamp = "", _stateStamp = "";
    private Row? _armed, _hover;
    private (Row Row, long At)? _slid;
    private bool _open;
    private long _toggled;
    private (bool Still, bool AllRound) _altWanted, _altSet;     // off at every start, and not kept
    private bool _altBusy;
    private long _raised;

    public GamePanel(string folder, int gameProcess, string? root)
    {
        _root = root;
        _folder = folder; _game = gameProcess;
        _lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        string face = _lang == "zh" ? "Microsoft YaHei UI" : "Segoe UI";
        _title = _lang == "zh" ? new Font(face, 15f, FontStyle.Bold, GraphicsUnit.Point) : LauncherTheme.Heading(16f);
        _label = new Font(face, 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        _small = new Font(face, 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
        BackColor = Back; Opacity = 0.95; DoubleBuffered = true;
        ShowAlt();
        _pages.Push(new Page(T("测试面板", "Test panel", "Panneau de test"), Main()));
        _ = Handle; // the hook posts to this window before it is ever shown
        _hook = new KeyboardHook(OnKey);
    }

    private string T(string zh, string en, string fr) => _lang switch { "zh" => zh, "fr" => fr, _ => en };

    // Shown without activation, and clicks do not activate it either: the game never loses the focus.
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008; return p; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
        base.WndProc(ref m);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { _hook.Dispose(); _title.Dispose(); _label.Dispose(); _small.Dispose(); }
        base.Dispose(disposing);
    }

    // ------------------------------------------------------------------ menu

    private static Row Act(string label, string command, string detail = "", bool confirm = false, bool accent = false) =>
        new() { Kind = Kind.Action, Label = label, Command = command, Detail = detail, Confirm = confirm, Accent = accent };
    private static Row Sub(string label, Func<IReadOnlyList<Row>> children) => new() { Kind = Kind.Menu, Label = label, Children = children };
    private static Row Flip(string label, string key, string on, string off, string detail = "") =>
        new() { Kind = Kind.Toggle, Label = label, StateKey = key, Command = on, Off = off, Detail = detail };
    private static Row Slide(string label, string key, float min, float max, float step, float value,
        Func<float, string> show, Func<float, string> send) =>
        new() { Kind = Kind.Slider, Label = label, StateKey = key, Min = min, Max = max, Step = step, Value = value, Show = show, Send = send };
    private Row AltRow() => Flip(T("按 Alt 时人物不动", "Alt look: stay still", "Alt : personnage immobile"), "altlook", AltOn, AltOff, AltRisk);
    private Row AltLimitRow() => Flip(T("Alt 视角不限角度", "Alt look: no angle limit", "Alt : sans limite d'angle"), "altfree", FreeOn, FreeOff, AltRisk);
    private string AltRisk => T("可能闪退", "may crash", "peut planter");
    private static Row Id(string label, string command) => new() { Kind = Kind.Number, Label = label, Command = command };
    private static Row Give(uint id, string label, int count = 1) =>
        Act(label, count == 1 ? $"give {id}" : $"give {id} {count}", count == 1 ? $"{id}" : $"{id} ×{count}");

    private IReadOnlyList<Row> Main() =>
    [
        Act(T("快速开局", "Quick start", "Partie rapide"), "play quick", T("直达城镇", "straight to a town", "direct en ville"), accent: true),
        Sub(T("人机大逃杀", "Bot battle royale", "Battle royale de bots"), Royale),
        Sub(T("比赛", "Match", "Partie"), Match),
        Sub(T("武器与物品", "Weapons and items", "Armes et objets"), Items),
        Sub(T("皮肤测试", "Skin testing", "Test de skins"), Skins),
        Sub(T("玩家", "Player", "Joueur"), Player),
        Sub(T("载具", "Vehicles", "Véhicules"), Cars),
        Sub(T("假人与机器人", "Dummies and bots", "Mannequins et bots"), Bots),
        Sub(T("时间与天气", "Time and weather", "Heure et météo"), Sky),
    ];

    private IReadOnlyList<Row> Royale() =>
    [
        Act(T("开始：普通", "Start: normal", "Lancer : normal"), "play royale normal", T("2017 年段位分布", "the ranks of 2017", "rangs de 2017"), accent: true),
        Act(T("开始：新手", "Start: novice", "Lancer : débutant"), "play royale novice", T("2016 年，多为铜银", "2016, mostly bronze and silver", "2016, surtout bronze et argent"), accent: true),
        Flip(T("之后每局都带机器人", "Bots in every match", "Bots à chaque partie"), "botson", "play bots normal", "play bots off", T("关闭 = 普通单人测试", "off = the plain solo match", "non = partie seul")),
        Act(T("不等倒计时，立刻跳伞", "Do not wait, drop now", "Sauter tout de suite"), "match start"),
        Sub(T("观战", "Spectate", "Regarder"), Watch),
        Sub(T("降落地点", "Landing place", "Lieu d'arrivée"), () => Places("play place ", T("随机城镇", "Random town", "Ville au hasard"))),
        Act(T("放机器人语音的文件夹", "Folder for bot voices", "Dossier des voix"), OpenVoices, T("自己的 WAV 录音", "your own WAV clips", "vos propres WAV")),
        Act(T("比赛状态", "Match status", "État de la partie"), "match status"),
    ];

    private IReadOnlyList<Row> Match() =>
    [
        Act(T("快速开局", "Quick start", "Partie rapide"), "play quick", accent: true),
        Flip(T("开局带毒圈", "Gas at the start", "Gaz dès le début"), "gas", "play gas on", "play gas off"),
        Slide(T("跳伞高度", "Drop height", "Hauteur du saut"), "height", 40, 850, 10, 60,
            v => v >= 850 ? T("原版 850 m", "retail 850 m", "d'origine 850 m") : $"{v:0} m · {v / 9.8f:0} s", v => $"play height {v:0}"),
        Sub(T("降落地点", "Landing place", "Lieu d'arrivée"), () => Places("play place ", T("随机城镇", "Random town", "Ville au hasard"))),
        Sub(T("毒圈控制", "Gas control", "Contrôle du gaz"), () =>
        [
            Act(T("开启毒圈", "Start gas", "Activer"), "gas start"),
            Act(T("关闭毒圈", "Stop gas", "Désactiver"), "gas stop"),
            Act(T("暂停", "Pause", "Pause"), "gas pause"),
            Act(T("继续", "Resume", "Reprendre"), "gas resume"),
            Act(T("下一阶段", "Next phase", "Étape suivante"), "gas next"),
            Act(T("查看状态", "Status", "État"), "gas status"),
        ]),
        Act(T("从大厅开始", "Start from the lobby", "Démarrer depuis le salon"), "match start"),
        Act(T("返回大厅", "Return to lobby", "Retour au salon"), "match lobby", confirm: true),
        Act(T("结束比赛", "End match", "Terminer la partie"), "match end", confirm: true),
        Act(T("比赛状态", "Match status", "État de la partie"), "match status"),
        Act(T("玩家列表", "Players", "Joueurs"), "players"),
    ];

    private IReadOnlyList<Row> Items() =>
    [
        Sub(T("枪械", "Firearms", "Armes à feu"), () =>
        [
            Give(10, "AR-15"), Give(2229, "AK-47"), Give(1374, T("12GA 霰弹枪", "12GA shotgun", "Fusil à pompe")),
            Give(1373, T(".308 狙击步枪", ".308 rifle", "Fusil .308")), Give(1718, ".44 Magnum"), Give(1997, "M9"),
            Give(2, "M1911A1"), Give(1991, "R380"), Give(1986, T("反曲弓", "Recurve bow", "Arc classique")),
            Give(2246, T("十字弩", "Crossbow", "Arbalète")), Give(113, T("简易长弓", "Makeshift bow", "Arc de fortune")),
            Give(1716, T("木长弓", "Wooden bow", "Arc en bois")),
        ]),
        Sub(T("近战", "Melee", "Mêlée"), () =>
        [
            Give(84, T("战斗匕首", "Combat knife", "Couteau de combat")), Give(83, T("砍刀", "Machete", "Machette")),
            Give(3, T("短斧", "Hatchet", "Hachette")), Give(58, T("木斧", "Wood axe", "Hache de bûcheron")), Give(1745, T("消防斧", "Fire axe", "Hache de pompier")),
            Give(2961, T("武士刀", "Katana", "Katana")), Give(1382, T("木矛", "Wood spear", "Lance en bois")),
            Give(1724, T("木棒球棒", "Baseball bat", "Batte de baseball")), Give(1721, T("铝棒球棒", "Aluminium bat", "Batte en aluminium")),
            Give(1442, T("钉子棒球棒", "Nail bat", "Batte cloutée")), Give(82, T("撬棍", "Crowbar", "Pied-de-biche")),
            Give(1727, T("铅管", "Lead pipe", "Tuyau de plomb")), Give(1536, T("羊角锤", "Claw hammer", "Marteau")),
            Give(1538, T("扳手", "Wrench", "Clé")), Give(1733, T("吉他", "Guitar", "Guitare")),
        ]),
        Sub(T("投掷物", "Throwables", "Projectiles"), () =>
        [
            Give(65, T("手雷", "Frag grenade", "Grenade")), Give(14, T("燃烧瓶", "Molotov", "Molotov")),
            Give(2236, T("烟雾弹", "Smoke grenade", "Fumigène")), Give(2237, T("毒气弹", "Gas grenade", "Grenade à gaz")),
            Give(2235, T("闪光弹", "Stun grenade", "Grenade aveuglante")),
            Give(1710, T("砖头", "Brick", "Brique")), Give(4, T("照明棒", "Road flare", "Fusée de détresse")),
        ]),
        Sub(T("弹药", "Ammunition", "Munitions"), () =>
        [
            Act(T("给手上的枪补弹药", "Ammunition for the held gun", "Munitions pour l'arme en main"), "ammo"),
            Give(1429, ".223 (AR-15)", 60), Give(2325, "7.62 (AK-47)", 60), Give(1511, T("霰弹", "12GA shells", "Cartouches"), 24),
            Give(1719, ".44", 24), Give(1998, "9mm", 40), Give(1428, ".45", 40), Give(1992, T(".380（R380 手枪）", ".380 (R380 pistol)", ".380 (pistolet R380)"), 40),
            Give(1469, T(".308（狙击步枪）", ".308 (hunting rifle)", ".308 (fusil de chasse)"), 30),
            Give(112, T("箭", "Arrows", "Flèches"), 20),
        ]),
        Sub(T("护甲与背包", "Armour and backpacks", "Protection et sacs"), () =>
        [
            Give(2271, T("防弹衣", "Body armour", "Gilet pare-balles")), Give(2172, T("战术头盔", "Tactical helmet", "Casque tactique")),
            Give(2168, T("摩托头盔", "Motorcycle helmet", "Casque de moto")), Give(2124, T("军用背包", "Military backpack", "Sac militaire")),
            Give(2112, T("普通背包", "Backpack", "Sac à dos")), Give(1803, T("腰包", "Waist pack", "Sac banane")),
            Give(2177, T("牛仔裤", "Jeans", "Jean")), Give(2215, T("帆布鞋", "Sneakers", "Baskets")), Give(2206, T("工装靴", "Work boots", "Bottes")),
        ]),
        Give(2424, T("战术急救包", "First aid kit", "Trousse de soins"), 5),
        Sub(T("整套装备", "Kits", "Kits"), () =>
        [
            Act(T("对战全套", "PvP kit", "Kit JcJ"), "kit pvp"), Act(T("武器包", "Weapons", "Armes"), "kit guns"),
            Act(T("医疗包", "Medical", "Soins"), "kit meds"), Act(T("护甲包", "Armour", "Protection"), "kit armour"),
            Act(T("投掷物包", "Throwables", "Projectiles"), "kit throwables"),
        ]),
        Id(T("按 ID 给物品", "Give by item ID", "Donner par ID"), "give "),
        Act(T("拉上 / 放下帽兜", "Hood up / down", "Capuche haut / bas"), "hood", T("帽衫、雨衣；不能同时戴帽子", "hoodies and parkas; not with a hat on", "sweats et parkas ; sans chapeau")),
        Act(T("领取衣柜里选的装备", "Hand over wardrobe gear", "Prendre l’équipement choisi"), "gear", T("斧头、工具、投掷物；落地后不再自动发", "axes, tools, throwables; no longer given on landing", "haches, outils, projectiles ; plus donnés à l’atterrissage")),
        Act(T("丢掉手上的武器", "Drop held weapon", "Lâcher l'arme"), "drop hand"),
        Act(T("请求空投", "Call an airdrop", "Demander un largage"), "loot airdrop"),
        Act(T("查看背包", "List inventory", "Voir l'inventaire"), "inv"),
    ];

    private IReadOnlyList<Row> Skins() =>
    [
        Sub(T("我的皮肤", "My skins", "Mes skins"), MySkins),
        Id(T("按 ID 穿戴", "Wear by ID", "Équiper par ID"), "wear "),
        Id(T("按 ID 卸下", "Remove by ID", "Retirer par ID"), "wear off "),
        AltRow(), AltLimitRow(),
        Act(T("四面展示模型", "Show from four sides", "Voir sous quatre angles"), "model"),
        Act(T("移除展示模型", "Remove display models", "Retirer les modèles"), "model clear"),
        Act(T("给附近的车换漆", "Repaint nearest car", "Repeindre la voiture"), "play carskin", T("按一次换一款", "next paint", "suivante")),
        Act(T("恢复车辆原漆", "Stock car paint", "Peinture d'origine"), "play carskin off"),
        Act(T("人物隐身时按这个", "Fix invisible character", "Personnage invisible"), "play camera"),
    ];

    private IReadOnlyList<Row> MySkins()
    {
        var rows = new List<Row>();
        foreach (string line in Read("skins"))
        {
            string[] part = line.Split('|', 2);
            if (part.Length == 2 && uint.TryParse(part[0], out uint id)) rows.Add(Act(part[1], $"wear {id}", $"{id}"));
        }
        if (rows.Count == 0) rows.Add(Act(T("还没有用 Studio 装皮肤", "No Studio skins installed", "Aucun skin Studio"), ""));
        return rows;
    }

    private IReadOnlyList<Row> Player() =>
    [
        Flip(T("无敌", "God mode", "Invincible"), "god", "godmode on", "godmode off"),
        AltRow(), AltLimitRow(),
        Slide(T("移动速度", "Movement speed", "Vitesse"), "speed", 0.5f, 5, 0.25f, 1, v => $"×{v:0.##}",
            v => "speed " + v.ToString("0.##", CultureInfo.InvariantCulture)),
        Act(T("回满血", "Heal", "Soigner"), "heal"),
        Sub(T("传送", "Teleport", "Téléporter"), () => Places("tp ", null)),
        Act(T("回到上个位置", "Back to last position", "Position précédente"), "tp back"),
        Act(T("空中跳伞", "Parachute from here", "Parachute ici"), "chute 300", "300 m"),
        Act(T("打开附近的门", "Open nearby doors", "Ouvrir les portes"), "doors open"),
        Act(T("关上附近的门", "Close nearby doors", "Fermer les portes"), "doors close"),
        Act(T("人物隐身时按这个", "Fix invisible character", "Personnage invisible"), "play camera"),
        Act(T("当前位置", "Where am I", "Ma position"), "where"),
    ];

    private IReadOnlyList<Row> Cars() =>
    [
        Act(T("越野车", "Off-roader", "Tout-terrain"), "car offroader"), Act(T("皮卡", "Pickup", "Pick-up"), "car pickup"),
        Act(T("警车", "Police car", "Voiture de police"), "car policecar"), Act(T("四轮摩托", "ATV", "Quad"), "car atv"),
        .. Read("vehicles").Select(line => line.Split('|', 2)).Where(part => part.Length == 2 && uint.TryParse(part[0], out _))
            .Select(part => Act(part[1], $"car {part[0]}", part[0])),
        Act(T("换车漆", "Next paint", "Peinture suivante"), "play carskin"),
        Act(T("恢复原漆", "Stock paint", "Peinture d'origine"), "play carskin off"),
        Act(T("上车", "Enter", "Monter"), "enter"), Act(T("下车", "Exit", "Descendre"), "exit"),
        Act(T("加满油", "Refuel", "Faire le plein"), "fuel 100"), Act(T("附近的载具", "Nearby vehicles", "Véhicules proches"), "cars"),
    ];

    private IReadOnlyList<Row> Watch() =>
    [
        Act(T("下一个", "Next", "Suivant"), "spectate next"),
        Act(T("上一个", "Previous", "Précédent"), "spectate prev"),
        Act(T("自由视角", "Free camera", "Caméra libre"), "spectate free"),
        Act(T("退出旁观", "Stop watching", "Quitter"), "spectate stop"),
    ];

    private IReadOnlyList<Row> Bots() =>
    [
        Sub(T("阵亡后旁观", "Spectate after death", "Observer après élimination"), Watch),
        Sub(T("动作演示", "Action demo", "Démo des gestes"), () =>
        [
            Act(T("循环全部", "Loop all", "Tout en boucle"), "bots demo"),
            Act(T("站立、走、跑、冲刺", "Movement", "Déplacements"), "bots demo move"),
            Act(T("蹲下", "Crouch", "S'accroupir"), "bots demo crouch"),
            Act(T("跳跃", "Jump", "Sauter"), "bots demo jump"),
            Act(T("瞄准", "Aim", "Viser"), "bots demo aim"),
            Act(T("空手和持枪", "Holster and draw", "Ranger et sortir"), "bots demo swap"),
            Act(T("换弹", "Reload", "Recharger"), "bots demo reload"),
            Act(T("绷带效果", "Bandage effect", "Effet de bandage"), "bots demo heal"),
            Act(T("表情", "Emote", "Émote"), "bots demo emote"),
            Act(T("移除演示", "Remove demo", "Retirer la démo"), "bots demo stop"),
        ]),
        Slide(T("放置假人", "Place dummies", "Placer des mannequins"), "", 1, 50, 1, 1, v => T($"{v:0} 个", $"{v:0}", $"{v:0}"), v => $"dummies {v:0}"),
        Act(T("假人穿我的衣服", "Dress them like me", "Copier ma tenue"), "dummies dress me"),
        Act(T("假人穿全套", "Dress them in a kit", "Équiper d'un kit"), "dummies dress kit"),
        Act(T("清除假人", "Clear dummies", "Retirer les mannequins"), "dummies clear"),
        Sub(T("召唤机器人", "Spawn bots", "Appeler des bots"), () =>
        [
            Act(T("简单", "Easy", "Facile"), "bots spawn 1 easy"), Act(T("普通", "Normal", "Normal"), "bots spawn 1 normal"),
            Act(T("困难", "Hard", "Difficile"), "bots spawn 1 hard"), Act(T("5 个普通", "5 normal", "5 normaux"), "bots spawn 5 normal"),
            Act(T("10 个困难", "10 hard", "10 difficiles"), "bots spawn 10 hard"),
        ]),
        Act(T("冻结机器人", "Freeze bots", "Figer les bots"), "bots freeze"), Act(T("恢复机器人", "Resume bots", "Relancer les bots"), "bots resume"),
        Act(T("清除机器人", "Clear bots", "Retirer les bots"), "bots clear"),
        Act(T("放置靶子", "Place a target", "Placer une cible"), "target spawn"), Act(T("移除靶子", "Remove target", "Retirer la cible"), "target clear"),
    ];

    private IReadOnlyList<Row> Sky() =>
    [
        Slide(T("时间", "Time of day", "Heure"), "", 0, 23.5f, 0.5f, 12, Clock, v => "time " + Clock(v)),
        Act(T("让时间流动", "Let time pass", "Laisser passer le temps"), "time flow 60", T("1 秒 = 1 分钟", "1 s = 1 min", "1 s = 1 min")),
        Act(T("停住时间", "Freeze time", "Figer l'heure"), "time freeze"),
        Act(T("晴天", "Clear", "Dégagé"), "sky clear"), Act(T("多云", "Cloudy", "Nuageux"), "sky cloudy"),
        Act(T("下雨", "Rain", "Pluie"), "sky rain"), Act(T("雾", "Fog", "Brouillard"), "sky fog"),
        Act(T("鲜艳", "Vivid", "Vif"), "sky vivid"), Act(T("恢复默认", "Reset", "Réinitialiser"), "sky reset"),
    ];

    private static string Clock(float hours) => $"{(int)hours}:{(int)MathF.Round((hours - (int)hours) * 60):00}";

    private IReadOnlyList<Row> Places(string command, string? random)
    {
        var rows = new List<Row>();
        if (random is not null) rows.Add(Act(random, command + "random"));
        foreach (string place in Read("places")) rows.Add(Act(Spaced(place), command + place));
        return rows;
    }

    private static string Spaced(string name)
    {
        var text = new System.Text.StringBuilder();
        if (name.StartsWith("PV", StringComparison.Ordinal)) { text.Append("Pleasant Valley"); name = name[2..]; }
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && (i == 0 ? text.Length > 0 : !char.IsUpper(name[i - 1]))) text.Append(' ');
            text.Append(name[i]);
        }
        return text.ToString();
    }

    // ------------------------------------------------------------------ talking to the server

    private string[] Read(string file)
    {
        try { return File.ReadAllLines(Path.Combine(_folder, file)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    // ------------------------------------------------------------------ Alt look (AltLook.cs): set in the game itself, not by the server

    private const string AltOn = "client altlook on", AltOff = "client altlook off", FreeOn = "client altfree on", FreeOff = "client altfree off";

    private void ShowAlt()
    {
        _state["altlook"] = _altWanted.Still ? "on" : "off";
        _state["altfree"] = _altWanted.AllRound ? "on" : "off";
    }

    private void WantAlt(string command)
    {
        _altWanted = command switch
        {
            AltOn => _altWanted with { Still = true }, AltOff => _altWanted with { Still = false },
            FreeOn => _altWanted with { AllRound = true }, _ => _altWanted with { AllRound = false },
        };
        ShowAlt();
        Say(command switch
        {
            AltOn or FreeOn => T("已打开。游戏会检查自己的代码，几分钟后可能闪退；重开游戏后是关闭的。",
                "On. The game checks its own code and may crash within minutes; off again after a restart.",
                "Activé. Le jeu vérifie son code et peut planter en quelques minutes ; désactivé au redémarrage."),
            _ => T("已关闭，恢复原版", "Off, as in the original", "Désactivé, comme l'original"),
        });
    }

    /// <summary>Bring the running game in line with the two switches, once it is in a world.</summary>
    private void ApplyAlt()
    {
        if (_altBusy || _altWanted == _altSet || !File.Exists(Path.Combine(_folder, "ready"))) return;
        var wanted = _altWanted;
        _altBusy = true;
        Task.Run(() =>
        {
            string? problem = null;
            try { using var game = Process.GetProcessById(_game); AltLook.Set(game, wanted.Still, wanted.AllRound); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException
                or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { problem = ex.Message; }
            try { BeginInvoke(() => AltDone(wanted, problem)); }
            catch (InvalidOperationException) { } // the panel closed with the game
        });
    }

    private void AltDone((bool Still, bool AllRound) made, string? problem)
    {
        _altBusy = false;
        if (problem is null) { _altSet = made; return; }
        _altWanted = _altSet; // not tried again until it is switched again
        ShowAlt();
        Say(T("没能切换：", "Could not switch: ", "Échec : ") + problem);
    }

    private void Run(string command)
    {
        if (command.Length == 0) return;
        if (command == OpenVoices) { ShowVoices(); return; }
        if (!File.Exists(Path.Combine(_folder, "ready"))) { Say(T("请先进入大厅或地图", "Enter a lobby or match first", "Rejoignez d'abord le salon")); return; }
        if (command is AltOn or AltOff or FreeOn or FreeOff) { WantAlt(command); return; }
        if (_outbox.Count < 8) _outbox.Enqueue(command);
        Say("…");
    }

    private const string OpenVoices = "client voices";

    /// <summary>Opens the folder the server reads the bots' clips from; the server writes the instructions into it.</summary>
    private void ShowVoices()
    {
        if (_root is null) { Say(T("只在本地版可用", "Local edition only", "Édition locale seulement")); return; }
        try
        {
            string folder = Path.Combine(_root, "bot-voices");
            Directory.CreateDirectory(folder);
            using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
            Say(T("已打开。说明在 README.txt 里，放好后重启。", "Opened. README.txt explains it; restart afterwards.", "Ouvert. Voir README.txt ; redémarrez ensuite."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Say(ex.Message);
        }
    }

    private void Say(string text) { _reply = text; Invalidate(); }

    /// <summary>Called by the launcher's timer: send what is queued, read what came back, stay on the game.</summary>
    public void Tick()
    {
        _hook.Keep();
        ApplyAlt();
        if (_slid is { } slid && Environment.TickCount64 - slid.At > 300)
        {
            _slid = null;
            Run(slid.Row.Send!(slid.Row.Value));
        }
        try
        {
            string action = Path.Combine(_folder, "action");
            if (_outbox.Count > 0 && !File.Exists(action))
            {
                string pending = Path.Combine(_folder, "pending");
                File.WriteAllText(pending, _outbox.Peek());
                File.Move(pending, action);
                _outbox.Dequeue();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (_back != 0)
        {
            if (Environment.TickCount64 - _back > 3000) _back = 0;
            else if (!OwnsScreen() && GameInFront()) { _back = 0; AltEnter(); }
        }
        if (!_open) return;
        if (Changed("reply", ref _replyStamp) is { Length: > 1 } reply)
        {
            string said = string.Join(Environment.NewLine, reply.Skip(1).Select(l => l.TrimStart('*', '-', '+', '?', '!', ' ')));
            Say(said.StartsWith("press PLAY", StringComparison.Ordinal)
                ? T("现在点游戏里的 PLAY，进大厅后会自动开局", "Now press PLAY in the game; the match then starts by itself", "Cliquez sur PLAY dans le jeu ; la partie démarre ensuite toute seule")
                : said);
        }
        if (Changed("state", ref _stateStamp) is { } state)
        {
            foreach (string line in state)
                if (line.IndexOf('=') is > 0 and var at) _state[line[..at].Trim()] = line[(at + 1)..].Trim();
            Invalidate();
        }
        bool front = GameInFront();
        if (_left && _leaving != 0)
        {
            if (OwnsScreen())
            {
                if (Environment.TickCount64 - _leaving < 3000) return;
                _left = false;          // the game did not leave the full screen; then it need not be sent back either
            }
            _leaving = 0;
        }
        if (front) { Place(); if (!Visible || Environment.TickCount64 - _raised > 1000) { _raised = Environment.TickCount64; Raise(); } }
        else if (Visible) Hide();
    }

    private string[]? Changed(string file, ref string stamp)
    {
        try
        {
            var info = new FileInfo(Path.Combine(_folder, file));
            if (!info.Exists) return null;
            string now = info.LastWriteTimeUtc.Ticks + ":" + info.Length;
            if (now == stamp) return null;
            string[] lines = File.ReadAllLines(info.FullName);
            stamp = now;
            return lines;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------------ keys

    private bool GameInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == _game;
    }

    public void Toggle()
    {
        // One press can arrive twice: from the keyboard hook and from the launcher's own poll.
        if (Environment.TickCount64 - _toggled < 250) return;
        _toggled = Environment.TickCount64;
        _open = !_open;
        _armed = null;
        if (_open && GameInFront())
        {
            // Nothing can be drawn over a game that owns the whole screen. The game's own Alt+Enter puts it into
            // its window while the menu is open; Tick shows the menu once that has happened.
            if (OwnsScreen())
            {
                _left = true; _leaving = Environment.TickCount64;
                if (_back == 0) AltEnter();     // else it is on its way out already
                _back = 0;
                return;
            }
            Place(); Raise(); Invalidate();
            return;
        }
        Hide();
        if (!_left || !GameInFront()) return;
        _left = false;
        if (!OwnsScreen()) AltEnter();     // unless the player went back by hand
        else if (_leaving != 0) _back = Environment.TickCount64;     // closed before the game had left the full screen: back once it has
        _leaving = 0;
    }

    private bool _left;
    private long _leaving, _back;

    /// <summary>Shown and on top: a full-screen game is a topmost window too, and the last one raised wins.</summary>
    private void Raise()
    {
        if (!Visible) Show();
        SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040);
    }

    private static bool OwnsScreen() => SHQueryUserNotificationState(out int now) == 0 && now == 3;     // QUNS_RUNNING_D3D_FULL_SCREEN

    private static void AltEnter()
    {
        const uint scan = 0x0008, up = 0x0002;
        Key[] keys = [new() { Type = 1, Scan = 0x38, Flags = scan }, new() { Type = 1, Scan = 0x1C, Flags = scan },
            new() { Type = 1, Scan = 0x1C, Flags = scan | up }, new() { Type = 1, Scan = 0x38, Flags = scan | up }];
        SendInput((uint)keys.Length, keys, Marshal.SizeOf<Key>());
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Key
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Virtual;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public nint Extra;
    }

    /// <summary>True when the key was for the menu and the game must not see it.</summary>
    private bool OnKey(int key, bool down)
    {
        if (!GameInFront()) return false;
        if (key == (int)Keys.F8) { if (down) BeginInvoke(Toggle); return true; } // F8 is also an emote key
        if (!_open || !Visible) return false;
        Page page = _pages.Peek();
        Row? row = page.Rows.Count > 0 ? page.Rows[page.Index] : null;
        bool digit = row?.Kind == Kind.Number && key is >= '0' and <= '9' or >= (int)Keys.NumPad0 and <= (int)Keys.NumPad9;
        if (!digit && (Keys)key is not (Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Enter or Keys.Back or Keys.PageUp or Keys.PageDown))
            return false;
        if (down) BeginInvoke(() => Steer(page, row, (Keys)key, digit));
        return true;
    }

    private void Steer(Page page, Row? row, Keys key, bool digit)
    {
        if (row is null) { if (key is Keys.Back or Keys.Left) GoBack(); return; }
        if (digit)
        {
            if (row.Typed.Length < 9) row.Typed += (char)('0' + ((int)key >= (int)Keys.NumPad0 ? key - Keys.NumPad0 : (int)key - '0'));
            Invalidate();
            return;
        }
        if (key != Keys.Enter) _armed = null;
        switch (key)
        {
            case Keys.Up: MoveTo(page, page.Index == 0 ? page.Rows.Count - 1 : page.Index - 1); break;
            case Keys.Down: MoveTo(page, page.Index == page.Rows.Count - 1 ? 0 : page.Index + 1); break;
            case Keys.PageUp: MoveTo(page, Math.Max(0, page.Index - VisibleRows)); break;
            case Keys.PageDown: MoveTo(page, Math.Min(page.Rows.Count - 1, page.Index + VisibleRows)); break;
            case Keys.Left when row.Kind == Kind.Slider: Nudge(row, -1); break;
            case Keys.Right when row.Kind == Kind.Slider: Nudge(row, 1); break;
            case Keys.Back when row.Kind == Kind.Number && row.Typed.Length > 0: row.Typed = row.Typed[..^1]; break;
            case Keys.Left or Keys.Back: GoBack(); break;
            case Keys.Right when row.Kind != Kind.Menu: break;
            case Keys.Right or Keys.Enter: Choose(row); break;
        }
        Invalidate();
    }

    private static void MoveTo(Page page, int index)
    {
        page.Index = index;
        page.Top = Math.Clamp(page.Top, Math.Max(0, index - VisibleRows + 1), index);
    }

    private void GoBack() { if (_pages.Count > 1) _pages.Pop(); else Toggle(); Invalidate(); }

    private void Nudge(Row row, int by)
    {
        Sync(row);
        // Whole-hand steps on a long slider once it is past the short, precise range.
        float step = row.Max >= 500 && (by > 0 ? row.Value >= 200 : row.Value > 200) ? row.Step * 5 : row.Step;
        Slip(row, MathF.Round((row.Value + by * step) / row.Step) * row.Step);
    }

    private void Slip(Row row, float value)
    {
        row.Value = Math.Clamp(value, row.Min, row.Max);
        // A stateless slider (dummies, time) with something to place waits for Enter; a setting applies itself.
        if (row.StateKey.Length > 0 || row.Max < 24) _slid = (row, Environment.TickCount64);
        Invalidate();
    }

    private void Sync(Row row)
    {
        if (_slid?.Row != row && row.Kind == Kind.Slider && row.StateKey.Length > 0 && _state.TryGetValue(row.StateKey, out string? text)
            && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) row.Value = Math.Clamp(value, row.Min, row.Max);
    }

    private bool IsOn(Row row) => _state.GetValueOrDefault(row.StateKey) == "on";

    private void Choose(Row row)
    {
        switch (row.Kind)
        {
            case Kind.Menu:
                _pages.Push(new Page(row.Label, row.Children!()));
                break;
            case Kind.Toggle:
                Run(IsOn(row) ? row.Off : row.Command);
                break;
            case Kind.Slider:
                _slid = null;
                Run(row.Send!(row.Value));
                break;
            case Kind.Number:
                if (row.Typed.TrimStart('0').Length == 0) Say(T("先用数字键输入 ID", "Type an ID with the number keys", "Tapez un ID au clavier"));
                else Run(row.Command + row.Typed.TrimStart('0'));
                break;
            default:
                if (row.Confirm && _armed != row) { _armed = row; Say(T("再按一次确认", "Press again to confirm", "Appuyez encore pour confirmer")); return; }
                _armed = null;
                Run(row.Command);
                break;
        }
        Invalidate();
    }

    // ------------------------------------------------------------------ mouse (the game shows its cursor in menus)

    private float Dpi => DeviceDpi / 96f;

    private int RowAt(Point point)
    {
        Page page = _pages.Peek();
        int y = (int)(point.Y / Dpi) - HeaderHeight;
        int index = page.Top + y / RowHeight;
        return y >= 0 && y < VisibleRows * RowHeight && index < page.Rows.Count ? index : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int at = RowAt(e.Location);
        Row? row = at < 0 ? null : _pages.Peek().Rows[at];
        if (e.Button == MouseButtons.Left && row?.Kind == Kind.Slider) Drag(row, e.X);
        if (row != _hover) { _hover = row; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = null; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right || e.Y / Dpi < HeaderHeight) { GoBack(); return; }
        int at = RowAt(e.Location);
        if (at < 0) return;
        Page page = _pages.Peek();
        page.Index = at;
        if (page.Rows[at].Kind == Kind.Slider) Drag(page.Rows[at], e.X); else Choose(page.Rows[at]);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Page page = _pages.Peek();
        page.Top = Math.Clamp(page.Top - Math.Sign(e.Delta) * 3, 0, Math.Max(0, page.Rows.Count - VisibleRows));
        page.Index = Math.Clamp(page.Index, page.Top, Math.Min(page.Rows.Count, page.Top + VisibleRows) - 1);
        Invalidate();
    }
    private void Drag(Row row, int x)
    {
        float part = Math.Clamp((x / Dpi - 18) / (PanelWidth - 36), 0, 1);
        Slip(row, MathF.Round((row.Min + part * (row.Max - row.Min)) / row.Step) * row.Step);
    }

    // ------------------------------------------------------------------ drawing

    private void Place()
    {
        if (!GetClientRect(GetForegroundWindow(), out var area)) return;
        var corner = new Point();
        ClientToScreen(GetForegroundWindow(), ref corner);
        float s = Dpi;
        int rows = Math.Clamp(_pages.Peek().Rows.Count, 1, VisibleRows);
        var size = new Size((int)(PanelWidth * s), (int)((HeaderHeight + rows * RowHeight + FooterHeight) * s));
        var at = new Point(corner.X + (int)(28 * s), corner.Y + Math.Max(0, (area.Bottom - size.Height) / 3));
        if (Bounds != new Rectangle(at, size)) { Bounds = new Rectangle(at, size); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.ScaleTransform(Dpi, Dpi);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        // Points already follow the monitor's DPI; the transform would apply it twice.
        using Font title = Unscaled(_title), label = Unscaled(_label), small = Unscaled(_small);
        using var ink = new SolidBrush(Ink); using var soft = new SolidBrush(Soft); using var red = new SolidBrush(Red);
        using var picked = new SolidBrush(Picked); using var rule = new Pen(Line);
        using var near = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        using var far = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Far };
        Page page = _pages.Peek();

        string trail = _pages.Count == 1 ? "Cranberry Local" : string.Join("  /  ", _pages.Reverse().SkipLast(1).Select(p => p.Title));
        g.DrawString(trail, small, soft, new RectangleF(18, 12, PanelWidth - 36, 18), near);
        g.DrawString(page.Title, title, ink, new RectangleF(17, 30, PanelWidth - 90, 34), near);
        if (page.Rows.Count > VisibleRows)
            g.DrawString($"{page.Index + 1} / {page.Rows.Count}", small, soft, new RectangleF(PanelWidth - 90, 32, 72, 30), far);
        g.FillRectangle(red, 0, HeaderHeight - 2, PanelWidth, 2);

        int shown = Math.Min(VisibleRows, page.Rows.Count);
        for (int i = 0; i < shown; i++)
        {
            Row row = page.Rows[page.Top + i];
            float y = HeaderHeight + i * RowHeight;
            bool current = page.Top + i == page.Index;
            if (current) { g.FillRectangle(picked, 0, y, PanelWidth, RowHeight); g.FillRectangle(red, 0, y, 3, RowHeight); }
            else if (row == _hover) { using var over = new SolidBrush(Color.FromArgb(32, 32, 33)); g.FillRectangle(over, 0, y, PanelWidth, RowHeight); }
            Sync(row);
            float text = row.Kind == Kind.Slider ? RowHeight - 11 : RowHeight;
            bool armed = row == _armed;
            string right = armed ? T("确认？", "Sure?", "Sûr ?") : row.Kind switch
            {
                Kind.Slider => row.Show!(row.Value),
                Kind.Number => row.Typed.Length > 0 ? row.Typed : T("输入 ID", "type ID", "saisir l'ID"),
                _ => row.Detail,
            };
            float pillRoom = row.Kind == Kind.Toggle ? 40 : 0; // the note stands left of the switch
            float taken = right.Length == 0 ? 24 : Math.Min(170, g.MeasureString(right, small).Width + 26 + pillRoom);
            g.DrawString(row.Label, label, row.Accent ? red : ink, new RectangleF(17, y, PanelWidth - 30 - taken, text), near);
            if (right.Length > 0)
                g.DrawString(right, small, armed ? red : row.Kind == Kind.Slider || row.Typed.Length > 0 ? ink : soft, new RectangleF(PanelWidth - 190 - pillRoom, y, 172, text), far);
            if (row.Kind == Kind.Menu)
            {
                using var pen = new Pen(Soft, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                float cy = y + RowHeight / 2f;
                g.DrawLines(pen, [new PointF(PanelWidth - 24, cy - 4), new PointF(PanelWidth - 20, cy), new PointF(PanelWidth - 24, cy + 4)]);
            }
            else if (row.Kind == Kind.Toggle)
            {
                bool on = IsOn(row);
                using var body = new SolidBrush(on ? Green : Color.FromArgb(70, 70, 72));
                using var pill = Round(new RectangleF(PanelWidth - 52, y + 10, 34, 18), 9);
                g.FillPath(body, pill);
                g.FillEllipse(ink, PanelWidth - (on ? 34 : 50), y + 12, 14, 14);
            }
            else if (row.Kind == Kind.Slider)
            {
                float part = (row.Value - row.Min) / (row.Max - row.Min), wide = PanelWidth - 36, by = y + RowHeight - 9;
                using var track = new SolidBrush(Color.FromArgb(70, 70, 72));
                g.FillRectangle(track, 18, by, wide, 3);
                g.FillRectangle(red, 18, by, wide * part, 3);
                g.FillEllipse(ink, 18 + wide * part - 5, by - 3.5f, 10, 10);
            }
        }

        float foot = HeaderHeight + Math.Max(1, shown) * RowHeight;
        g.DrawLine(rule, 0, foot, PanelWidth, foot);
        using var wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord };
        g.DrawString(_reply, small, ink, new RectangleF(17, foot + 8, PanelWidth - 34, 46), wrap);
        g.DrawString(T("↑↓ 选择   ←→ 调节   Enter 执行   Backspace 返回   F8 关闭",
            "↑↓ select   ←→ adjust   Enter run   Backspace back   F8 close",
            "↑↓ choisir   ←→ régler   Entrée valider   Retour arrière   F8 fermer"),
            small, soft, new RectangleF(17, foot + 56, PanelWidth - 30, 20), near);
    }

    private static Font Unscaled(Font font) => new(font.FontFamily, font.SizeInPoints * 96f / 72f, font.Style, GraphicsUnit.Pixel);

    private static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 90, 180); path.AddArc(r.Right - d, r.Y, d, d, 270, 180); path.CloseFigure();
        return path;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Key[] keys, int size);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect area);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
}

/// <summary>A desktop keyboard hook, as the Shift+Tab overlay uses. No game process injection.</summary>
internal sealed class KeyboardHook : IDisposable
{
    private delegate nint Hook(int code, nint message, nint data);
    private readonly Hook _callback;
    private readonly Func<int, bool, bool> _key;
    private readonly HashSet<int> _held = [];
    private nint _handle;
    private long _checked;

    public KeyboardHook(Func<int, bool, bool> key)
    {
        _key = key;
        _callback = (code, message, data) =>
        {
            if (code >= 0)
            {
                int pressed = Marshal.ReadInt32(data);
                bool down = message is 0x100 or 0x104;
                // The release of a key the menu took belongs to the menu too, wherever the focus is now.
                if (!down && _held.Remove(pressed)) return 1;
                if (down && _key(pressed, true))
                {
                    _held.Add(pressed);
                    return 1;
                }
            }
            return CallNextHookEx(_handle, code, message, data);
        };
        Install();
    }

    private void Install()
    {
        _handle = SetWindowsHookEx(13, _callback, GetModuleHandle(null), 0);
        _checked = Environment.TickCount64;
    }

    /// <summary>Windows drops a low-level hook silently after one slow callback, so renew it now and then.</summary>
    public void Keep()
    {
        if (Environment.TickCount64 - _checked < 15_000 || _held.Count > 0) return;
        nint old = _handle;
        Install();
        if (old != 0) UnhookWindowsHookEx(old);
    }

    public void Dispose() { if (_handle != 0) UnhookWindowsHookEx(_handle); _handle = 0; }

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookEx(int id, Hook callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
