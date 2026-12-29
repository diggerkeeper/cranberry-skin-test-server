using System.Runtime.InteropServices;

namespace Cranberry.Launcher;

internal sealed partial class MainForm
{
    internal static bool StudioRequested => Environment.GetEnvironmentVariable("H1_STUDIO_MODE") is "play" or "install";
    private bool StudioMode => Program.Local is not null && StudioRequested && !_studioFallback;
    private bool StudioInstall => StudioMode && Environment.GetEnvironmentVariable("H1_STUDIO_MODE") == "install";
    private bool _studioVerified, _studioFallback, _f8;
    private readonly System.Windows.Forms.Timer _studioTimer = new() { Interval = 65 };
    private GamePanel? _tools;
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
                foreach (string file in new[] { "ready", "pending", "action", "reply", "state", "places", "skins" }) File.Delete(Path.Combine(path, file));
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
        if (_game is not { HasExited: false } game || StudioPath("H1_STUDIO_PANEL") is not string folder)
        {
            _tools?.Dispose();
            _tools = null;
            return;
        }
        _tools ??= new GamePanel(folder, game.Id, _localRoot);
        _tools.Tick();
        // The panel's keyboard hook takes F8 before the game sees it. If Windows has dropped the
        // hook, the key still reaches this poll.
        bool down = (GetAsyncKeyState((int)Keys.F8) & 0x8000) != 0;
        bool pressed = down && !_f8;
        _f8 = down;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pressed && pid == game.Id) _tools.Toggle();
    }
}
