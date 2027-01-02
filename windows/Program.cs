using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;

static class Program
{
    public static readonly string Exe = Process.GetCurrentProcess().MainModule.FileName;
    const string Id = @"Local\CatCursor.App";
    static Tray tray;

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        string After(string flag) { int i = Array.IndexOf(args, flag); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (After("--guard") is string pid) return Guard(int.Parse(pid));
        bool testing = args.Any(a => a.EndsWith("test") || a == "--sheet" || a == "--icon");
        try
        {
            if (After("--sheet") is string sheet) { Still.Sheet(sheet); Toys.Sheet(Path.ChangeExtension(sheet, null) + "-toys.png"); return 0; }
            if (After("--icon") is string icon) { Still.Ico(Style.Builtins[0], icon); return 0; }
            if (After("--logictest") is string log) return SelfTest.Logic(log) ? 0 : 1;
            if (After("--screentest") is string shots) return SelfTest.Screen(shots) ? 0 : 1;
            if (After("--studiotest") is string win) return SelfTest.StudioTest(win) ? 0 : 1;
            return Run(args);
        }
        catch (Exception e)
        {
            SystemPointer.Restore();
            if (testing) { File.AppendAllText(Path.Combine(Path.GetTempPath(), "catcursor-error.txt"), e + "\n"); return 3; }
            Oops(e); return 2;
        }
    }

    static int Run(string[] args)
    {
        using (var one = new Mutex(true, Id, out bool first)) using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".Show"))
        {
            if (!first) { show.Set(); return 0; }       // already running: just open its window
            AppDomain.CurrentDomain.UnhandledException += (o, e) => SystemPointer.Restore(true);
            AppDomain.CurrentDomain.ProcessExit += (o, e) => SystemPointer.Restore();
            Process.Start(new ProcessStartInfo(Exe, "--guard " + Process.GetCurrentProcess().Id) { UseShellExecute = false });
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            var model = new Model(); var overlay = new Overlay(model); tray = new Tray(model, overlay, app);
            model.Toggled += () => { if (model.set.enabled) overlay.Start(); else overlay.Stop(); };
            if (model.set.enabled) overlay.Start();
            if (!model.set.silentStartup && !args.Contains("--background")) tray.OpenStudio();
            app.SessionEnding += (o, e) => { overlay.Stop(); model.Save(); };
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (o, t) => app.Dispatcher.BeginInvoke(new Action(tray.OpenStudio)), null, -1, false);
            app.Run();
            wait.Unregister(null); overlay.Stop(); model.Save(); tray.Dispose(); return 0;
        }
    }

    /// A second, sleeping copy of the app that gives the arrow back if the first one is killed.
    static int Guard(int pid)
    {
        try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(); } catch (ArgumentException) { }
        Thread.Sleep(150);
        if (!Mutex.TryOpenExisting(Id, out var again)) SystemPointer.Restore(true); else again.Dispose();     // unless it was started anew
        return 0;
    }

    static int told;
    public static void Oops(Exception e)
    {
        try { File.AppendAllText(Path.Combine(Store.Folder, "errors.txt"), DateTime.Now + " " + e + "\n\n"); } catch (IOException) { }
        if (Interlocked.Exchange(ref told, 1) == 0 && Environment.GetEnvironmentVariable("CATCURSOR_DIR") == null)
            MessageBox.Show(Lang.L("error.stopped", "reason", e.Message) + "\n\n" + Lang.L("error.details", "file", Path.Combine(Store.Folder, "errors.txt")), "Cat Cursor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

/// The icon in the corner of the taskbar, its menu, and the shortcut.
sealed class Tray : NativeWindow, IDisposable
{
    readonly Model model; readonly Overlay overlay; readonly System.Windows.Application app; readonly NotifyIcon icon; Studio studio; string drawn; IntPtr handle;

    public Tray(Model m, Overlay o, System.Windows.Application a)
    {
        model = m; overlay = o; app = a; CreateHandle(new CreateParams());
        Native.RegisterHotKey(Handle, 1, 0x4000 | 1 | 2 | 4, 'C');       // Ctrl + Alt + Shift + C
        icon = new NotifyIcon { Text = "Cat Cursor", ContextMenuStrip = new ContextMenuStrip { ImageScalingSize = new Size(28, 28) } };
        bool sticky = false;
        icon.ContextMenuStrip.ItemClicked += (sender, args) => sticky = args.ClickedItem is StickyItem;
        icon.ContextMenuStrip.Closing += (sender, args) => {
            if (args.CloseReason == ToolStripDropDownCloseReason.ItemClicked && sticky) args.Cancel = true;
            sticky = false;
        };
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenStudio(); };
        icon.ContextMenuStrip.Opening += (s, e) => { Fill(icon.ContextMenuStrip.Items); e.Cancel = false; };
        Fill(icon.ContextMenuStrip.Items); Draw(); icon.Visible = true; model.Changed += Draw;
    }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x312) model.Toggle(!model.set.enabled); base.WndProc(ref m); }

    /// The icon follows the chosen style.
    void Draw()
    {
        var s = model.Current; if (drawn == s.Key) return; drawn = s.Key;
        using (var b = Still.Head(s, Math.Max(16, SystemInformation.SmallIconSize.Width))) { var h = b.GetHicon(); icon.Icon = Icon.FromHandle(h); if (handle != IntPtr.Zero) Native.DestroyIcon(handle); handle = h; }
    }
    sealed class StickyItem : ToolStripMenuItem
    {
        public StickyItem(string text) : base(text) { }
        protected override bool DismissWhenClicked => false;
    }

    void Fill(ToolStripItemCollection l)
    {
        void Add(string t, Action a, bool on = false, string keys = null, bool ok = true) => l.Add(new ToolStripMenuItem(t, null, (s, e) => a()) { Checked = on, ShortcutKeyDisplayString = keys, Enabled = ok });
        foreach (var item in l.Cast<ToolStripItem>().ToArray()) item.Dispose();
        Add(Lang.L(model.set.enabled ? "menu.off" : "menu.on"), () => model.Toggle(!model.set.enabled), false, "Ctrl+Alt+Shift+C"); l.Add(new ToolStripSeparator());
        var styles = new ToolStripMenuItem(Lang.L("menu.style")); ((ToolStripDropDownMenu)styles.DropDown).ImageScalingSize = new Size(28, 28);
        foreach (var s in model.All) { string id = s.id; styles.DropDownItems.Add(new ToolStripMenuItem(s.Title.Replace("&", "&&"), Studio.ThumbPicture(s, 56), (o, e) => model.Select(id)) { Checked = id == model.Current.id }); }
        l.Add(styles);
        Add(Lang.L(overlay.HasYarn ? "menu.yarnAway" : "menu.yarnThrow"), overlay.ToggleYarn, ok: model.set.enabled);
        var c = model.set;
        void Toggle(ToolStripItemCollection items, string text, Func<bool> read, Action<bool> write)
        {
            var item = new StickyItem(text) { Checked = read() };
            item.Click += (sender, args) => {
                write(!read());
                item.Checked = read();
                model.Save();
            };
            items.Add(item);
        }
        void KeepOpen(ToolStripMenuItem parent)
        {
            parent.DropDown.Closing += (sender, args) => {
                if (args.CloseReason == ToolStripDropDownCloseReason.ItemClicked) args.Cancel = true;
            };
        }
        Toggle(l, Lang.L("menu.sounds"), () => c.sounds, v => c.sounds = v);
        var effects = new ToolStripMenuItem("动作音效");
        KeepOpen(effects);
        l.Add(effects);
        var list = effects.DropDownItems;
        const string volumeLabel = "音量（0–100%）";
        list.Add(new ToolStripLabel(volumeLabel));
        var volume = new ToolStripTextBox { AccessibleName = volumeLabel, Text = c.soundVolumePercent.ToString(CultureInfo.InvariantCulture) };
        void SaveVolume()
        {
            if (int.TryParse(volume.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int percent) &&
                percent <= 100 && percent != c.soundVolumePercent)
            {
                c.soundVolumePercent = percent;
                model.Save();
            }
            volume.Text = c.soundVolumePercent.ToString(CultureInfo.InvariantCulture);
        }
        volume.KeyDown += (sender, args) => {
            if (args.KeyCode == Keys.Enter)
            {
                args.SuppressKeyPress = true;
                SaveVolume();
                volume.SelectAll();
            }
        };
        volume.Leave += (sender, args) => SaveVolume();
        effects.DropDown.Closed += (sender, args) => SaveVolume();
        list.Add(volume);
        list.Add(new ToolStripSeparator());
        Toggle(list, "点击 · 爪子敲击", () => c.taps, v => c.taps = v);
        Toggle(list, "滚轮 · 呼噜声", () => c.scroll, v => c.scroll = v);
        Toggle(list, "增减音量 · 喵喵声", () => c.voices, v => c.voices = v);
        Toggle(list, "轻摇 · 呼噜声", () => c.gentleShake, v => c.gentleShake = v);
        Toggle(list, "猛摇 · 跌倒声", () => c.hardShake, v => c.hardShake = v);
        Toggle(l, "开机自启", () => model.AtLogin, v => {
            try { model.AtLogin = v; }
            catch (Exception e) when (e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                MessageBox.Show(Lang.L("cursor.loginRefused", "reason", e.Message), "Cat Cursor");
            }
        });
        Toggle(l, "静默开启", () => c.silentStartup, v => c.silentStartup = v);
        Toggle(l, "录屏和会议共享时隐藏宠物（仅画面）", () => c.blockCapture, v => c.blockCapture = v);
        l.Add(new ToolStripSeparator());
        Add(Lang.L("menu.customize"), OpenStudio); Add(Lang.L("menu.quit"), app.Shutdown);
    }
    public void OpenStudio()
    {
        if (studio == null) { studio = new Studio(model); studio.Closed += (o, e) => studio = null; System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(studio); }
        if (studio.WindowState == System.Windows.WindowState.Minimized) studio.WindowState = System.Windows.WindowState.Normal;
        studio.Show(); studio.Activate();
    }
    public void Dispose() { Native.UnregisterHotKey(Handle, 1); icon.Visible = false; icon.Dispose(); DestroyHandle(); }
}
