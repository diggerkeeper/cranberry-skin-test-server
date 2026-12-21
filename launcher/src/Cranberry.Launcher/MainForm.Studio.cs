using System.Runtime.InteropServices;

namespace Cranberry.Launcher;

internal sealed partial class MainForm
{
    internal static bool StudioRequested => Environment.GetEnvironmentVariable("H1_STUDIO_MODE") is "play" or "install";
    private bool StudioMode => Program.Local is not null && StudioRequested && !_studioFallback;
    private bool StudioInstall => StudioMode && Environment.GetEnvironmentVariable("H1_STUDIO_MODE") == "install";
    private bool _studioVerified, _studioFallback, _f8;
    private readonly System.Windows.Forms.Timer _studioTimer = new() { Interval = 65 };
    private Form? _tools;
    private string? _lastProgress;
    private static string? StudioPath(string key) =>
        Guid.TryParseExact(Environment.GetEnvironmentVariable(key), "N", out var id)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "H1Z1StudioHub", "jobs", id.ToString("N")) : null;

    private void ReportStudio(string message)
    {
        if (!StudioInstall || message == _lastProgress || StudioPath("H1_STUDIO_JOB") is not string dir) return;
        try
        {
            File.WriteAllText(Path.Combine(dir, "progress.tmp"), message);
            File.Move(Path.Combine(dir, "progress.tmp"), Path.Combine(dir, "progress"), true);
            _lastProgress = message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void ShowStudioError()
    {
        if (!StudioMode || IsDisposed) return;
        if (StudioInstall) { ReportStudio("ERROR " + _status.Text); BeginInvoke(Close); return; }
        _studioFallback = true;
        ShowInTaskbar = true;
        Opacity = 1;
        WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    private void PreparePanel()
    {
        if (StudioInstall || StudioPath("H1_STUDIO_PANEL") is not string path) return;
        try { Directory.CreateDirectory(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        FormClosed += (_, _) =>
        {
            try
            {
                foreach (string file in new[] { "ready", "pending", "action" }) File.Delete(Path.Combine(path, file));
                Directory.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }

    private void StudioTick()
    {
        if (_closing || !StudioMode) return;
        if (StudioInstall)
        {
            if (StudioPath("H1_STUDIO_JOB") is string dir && File.Exists(Path.Combine(dir, "cancel")))
                _install?.Cancel();
            return;
        }
        if (_game is not { HasExited: false }) return;
        bool down = (GetAsyncKeyState((int)Keys.F8) & 0x8000) != 0;
        bool pressed = down && !_f8;
        _f8 = down;
        if (!pressed) return;
        if (_tools is { Visible: true }) { _tools.Hide(); return; }
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid != _game.Id || StudioPath("H1_STUDIO_PANEL") is not string folder) return;
        if (_tools is null || _tools.IsDisposed) _tools = MakeStudioPanel(folder);
        _tools.Show();
        _tools.Activate();
    }

    private static Form MakeStudioPanel(string directory)
    {
        var lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        string T(string zh,string en,string fr) => lang switch { "zh"=>zh,"fr"=>fr,_=>en };
        var form = new Form { Text="Cranberry Local    ·    F8", TopMost=true, ShowInTaskbar=false,
            StartPosition=FormStartPosition.CenterScreen, BackColor=Color.FromArgb(22,28,40),
            ForeColor=Color.White, ClientSize=new Size(604,604), MinimumSize=new Size(390,360), KeyPreview=true };
        var search = new TextBox { Dock=DockStyle.Top, PlaceholderText=T("搜索功能，例如 假人、天气、比赛…","Search tools, e.g. bots, weather…","Rechercher une action…") };
        var status = new Label { Dock=DockStyle.Bottom,Height=40,TextAlign=ContentAlignment.MiddleLeft,
            Text=T("大厅可开始比赛 · 进地图后使用补给 · Esc 隐藏","Start in lobby · Use kits in match · Esc hides panel","Démarrer au salon · Kits en partie · Échap pour masquer") };
        var grid = new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8) };
        form.Controls.AddRange([grid,search,status]);
        form.KeyDown += (_,e)=>{if(e.KeyCode==Keys.Escape)form.Hide();};
        void Send(string action,string label)
        {
            if ((action is "match end" or "match lobby") && MessageBox.Show(form,label+"?",form.Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            try
            {
                if (!File.Exists(Path.Combine(directory,"ready"))) { status.Text=T("请先进入大厅或地图","Enter a lobby or zone first","Rejoignez le salon"); return; }
                string tmp=Path.Combine(directory,"pending");
                File.WriteAllText(tmp,action);
                File.Move(tmp,Path.Combine(directory,"action"));
                status.Text=T("已发送 · ","Sent · ","Envoyé · ")+label;
            }
            catch(IOException) { status.Text=T("请稍后再试","Please retry shortly","Réessayez dans un instant"); }
            catch(UnauthorizedAccessException ex) { status.Text=ex.Message; }
        }
        var blocks=new List<(FlowLayoutPanel box,string title,List<(Control item,string words)> items)>();
        void Group(string title)
        {
            var box=new FlowLayoutPanel { AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink,BackColor=Color.FromArgb(32,41,57),Padding=new Padding(8),MaximumSize=new Size(550,0) };
            box.Controls.Add(new Label {Text=title,ForeColor=Color.LightSkyBlue,Height=24,Width=510});
            blocks.Add((box,title,new()));
            grid.Controls.Add(box);
        }
        void Add(Control control,string words)
        {
            blocks[^1].box.Controls.Add(control);
            blocks[^1].items.Add((control,words));
        }
        void Tool(string label,string action,Func<string>? parameter=null)
        {
            var b=new Button {Width=166,Height=35,Text=label,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(48,64,86)};
            b.FlatAppearance.BorderSize=0;
            b.FlatAppearance.MouseOverBackColor=Color.FromArgb(42,112,180);
            b.Click+=(_,_)=>Send(action+parameter?.Invoke(),label);
            Add(b,label+" "+action);
        }
        Group(T("比赛","Match","Partie"));
        Tool(T("开始比赛","Start match","Démarrer"),"match start");
        Tool(T("跳伞开局","Drop","Saut"),"match drop");
        Tool(T("比赛状态","Match status","État"),"match status");
        Tool(T("返回大厅","Return to lobby","Retour au salon"),"match lobby");
        Tool(T("结束比赛","End match","Terminer"),"match end");
        Tool(T("玩家列表","Players","Joueurs"),"players");
        Group(T("毒圈","Gas","Gaz"));
        Tool(T("暂停缩圈","Pause","Pause"),"gas pause");
        Tool(T("继续缩圈","Resume","Reprendre"),"gas resume");
        Tool(T("下一阶段","Next phase","Étape suivante"),"gas next");
        Tool(T("毒圈状态","Gas status","État du gaz"),"gas status");
        Tool(T("开启毒圈","Start gas","Activer"),"gas start");
        Tool(T("关闭毒圈","Stop gas","Désactiver"),"gas stop");
        Group(T("时间","Time","Heure"));
        Tool(T("清晨","Dawn","Aube"),"time dawn");
        Tool(T("正午","Noon","Midi"),"time noon");
        Tool(T("黄昏","Dusk","Crépuscule"),"time dusk");
        Tool(T("夜晚","Night","Nuit"),"time night");
        Tool(T("冻结时间","Freeze","Figer"),"time freeze");
        Tool(T("恢复时间","Reset time","Réinitialiser"),"time reset");
        Group(T("天气","Weather","Météo"));
        Tool(T("晴天","Clear","Soleil"),"sky clear");
        Tool(T("多云","Cloudy","Nuages"),"sky cloudy");
        Tool(T("下雨","Rain","Pluie"),"sky rain");
        Tool(T("雾天","Fog","Brouillard"),"sky fog");
        Tool(T("鲜艳","Vivid","Vif"),"sky vivid");
        Tool(T("恢复天气","Reset weather","Réinitialiser"),"sky reset");
        Group(T("假人与试衣","Dummies & outfits","Mannequins"));
        Tool(T("召唤 1 个假人","1 dummy","1 mannequin"),"dummies 1");
        Tool(T("召唤 10 个假人","10 dummies","10 mannequins"),"dummies 10");
        Tool(T("穿我的衣服","Copy outfit","Copier ma tenue"),"dummies dress me");
        Tool(T("假人穿套装","Equip dummies","Équiper"),"dummies dress kit");
        Tool(T("清除假人","Clear dummies","Retirer"),"dummies clear");
        Tool(T("展示我的模型","Show model","Mon modèle"),"model");
        Tool(T("刷新模型","Refresh model","Actualiser"),"model refresh");
        Tool(T("移除模型","Remove model","Retirer le modèle"),"model clear");
        Tool(T("列出皮肤","List skins","Voir les skins"),"skins");
        Group(T("机器人与靶场","Bots & targets","Bots et cibles"));
        Tool(T("召唤简单机器人","Easy bot","Bot facile"),"bots spawn 1 easy");
        Tool(T("召唤普通机器人","Normal bot","Bot normal"),"bots spawn 1 normal");
        Tool(T("召唤困难机器人","Hard bot","Bot difficile"),"bots spawn 1 hard");
        Tool(T("冻结机器人","Freeze bots","Figer les bots"),"bots freeze");
        Tool(T("继续行动","Resume bots","Relancer"),"bots resume");
        Tool(T("清除机器人","Clear bots","Retirer les bots"),"bots clear");
        Tool(T("放置靶子","Spawn target","Placer une cible"),"target spawn");
        Tool(T("移除靶子","Clear target","Retirer la cible"),"target clear");
        Tool(T("机器人状态","Bot status","État des bots"),"bots status");
        Group(T("补给与杂项","Supplies & gear","Ravitaillement"));
        Tool(T("回血","Heal","Soigner"),"heal");
        Tool(T("补弹","Refill ammo","Recharger"),"ammo");
        Tool(T("武器包","Weapons","Armes"),"kit guns");
        Tool(T("医疗包","Medical","Soins"),"kit meds");
        Tool(T("护甲包","Armour","Armure"),"kit armour");
        Tool(T("投掷物","Throwables","Grenades"),"kit throwables");
        Tool(T("全套装备","PvP kit","Kit JcJ"),"kit pvp");
        Tool(T("请求空投","Airdrop","Largage"),"loot airdrop");
        Tool(T("查看背包","Inventory","Inventaire"),"inv");
        Group(T("移动与角色","Movement & player","Déplacements"));
        Tool(T("开启无敌","God mode on","Invincible"),"godmode on");
        Tool(T("关闭无敌","God mode off","Mode normal"),"godmode off");
        Tool(T("跳伞","Parachute","Parachute"),"chute");
        Tool(T("双倍移速","Speed ×2","Vitesse ×2"),"speed 2");
        Tool(T("正常移速","Speed ×1","Vitesse ×1"),"speed 1");
        Tool(T("返回上个位置","Go back","Retour"),"tp back");
        Tool(T("当前位置","Position","Position"),"where");
        Tool(T("附近开门","Open doors","Ouvrir les portes"),"doors open");
        Tool(T("附近关门","Close doors","Fermer les portes"),"doors close");
        Group(T("载具","Vehicles","Véhicules"));
        Tool(T("越野车","Off-roader","Tout-terrain"),"car offroader");
        Tool(T("皮卡","Pickup","Pick-up"),"car pickup");
        Tool(T("警车","Police car","Police"),"car policecar");
        Tool(T("四轮摩托","ATV","Quad"),"car atv");
        Tool(T("上车","Enter","Monter"),"enter");
        Tool(T("下车","Exit","Descendre"),"exit");
        Tool(T("加满油","Refuel","Faire le plein"),"fuel 100");
        Tool(T("载具列表","Vehicles","Véhicules"),"cars");
        Group(T("皮肤 · 输入奖励 ID","Skin · Reward ID","Skin · ID de récompense"));
        var id=new NumericUpDown { Minimum=1,Maximum=uint.MaxValue,Value=25000,Width=166 };
        Add(id,"wear skin 穿戴 卸下 équiper retirer");
        Tool(T("穿戴","Wear","Équiper"),"wear ",()=>((uint)id.Value).ToString());
        Tool(T("卸下","Remove","Retirer"),"wear off ",()=>((uint)id.Value).ToString());
        search.TextChanged+=(_,_)=>{
            grid.SuspendLayout();
            grid.AutoScrollPosition=Point.Empty;
            string q=search.Text.Trim();
            bool found=false;
            foreach(var block in blocks){
                bool any=false;
                foreach(var (item,words) in block.items){
                    bool match=(block.title+" "+words).Contains(q,StringComparison.OrdinalIgnoreCase);
                    item.Visible=match;
                    any|=match;
                }
                block.box.Visible=any;
                found|=any;
            }
            grid.ResumeLayout(true);
            status.Text=found?T("点击执行 · Esc 隐藏","Click to run · Esc to hide","Cliquer pour exécuter · Échap"):T("没有找到，试试更短的词","Try a shorter search","Essayez un mot plus court");
        };
        return form;
    }
}
