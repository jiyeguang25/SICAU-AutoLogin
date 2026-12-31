using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Sicau
{
    static class Program
    {
        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int dwProcessId);

        /// <summary>命令行模式下把输出接到父进程控制台(被重定向时直接用标准输出)。</summary>
        static void ConsoleInit()
        {
            bool redirected = true;
            try { redirected = Console.IsOutputRedirected; } catch { }
            if (!redirected) { try { AttachConsole(-1); } catch { } }
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            // ---- 兜底：程序出事也要留下痕迹，并给用户一句人话 ----
            // 为什么需要：2026-10-28 那次界面重做，启动崩溃在用户那边只表现为
            // 「点了一下、窗口没出来、进程没了」；日志里只有退出码 0xE0434352 和一行
            // “Exception.ToString() 失败”。没有这段话，用户只能干瞪眼。
            // 现在任何未处理异常都会：① 写进日志 ② 弹一个能看懂的中文提示 ③ 告诉用户日志在哪。
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try { Core.Log("未捕获异常: " + e.ExceptionObject, "ERROR"); } catch { }
                try
                {
                    MessageBox.Show(
                        "程序遇到意外错误，已经记进日志：\n" + Core.CurrentLogPath() +
                        "\n\n可以在主界面点「复制」把日志发给维护的同学。",
                        "校园网自动认证", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };
            Application.ThreadException += (s, e) =>
            {
                try { Core.Log("界面线程异常: " + e.Exception, "ERROR"); } catch { }
                try
                {
                    MessageBox.Show(
                        "界面出了点问题：" + e.Exception.Message + "\n\n详情已写进日志：" + Core.CurrentLogPath(),
                        "校园网自动认证", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            try { MainCore(args); }
            catch (Exception ex)
            {
                try { Core.Log("启动失败: " + ex, "ERROR"); } catch { }
                try
                {
                    MessageBox.Show(
                        "启动失败：" + ex.Message + "\n\n日志：" + Core.CurrentLogPath(),
                        "校园网自动认证", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
            }
        }

        static System.Threading.Mutex _inst;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool BringWindowToTop(IntPtr hWnd);

        /// 装/卸/热点是单次命令, 不管有没有正在跑的实例都得能跑
        static bool IsOneShot(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--install" || a == "--uninstall") return true;
                if (a == "--hotspot" || a.StartsWith("--hotspot=")) return true;
            }
            return false;
        }

        /// 已有实例在跑: 把它的窗口叫到前台, 自己安静退出
        static void WakeRunningInstance()
        {
            try
            {
                int self = System.Diagnostics.Process.GetCurrentProcess().Id;
                string pname = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(pname))
                {
                    try
                    {
                        if (p.Id == self) continue;
                        var h = p.MainWindowHandle;
                        if (h != IntPtr.Zero)
                        {
                            ShowWindow(h, 9);
                            BringWindowToTop(h);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        static void MainCore(string[] args)
        {
            Core.InitPaths();

            // ---- 单实例：登录前跑的那个实例已经负责了认证, 登录后再拉起的这个直接退出 ----
            if (!IsOneShot(args))
            {
                bool first = false;
                try
                {
                    _inst = new System.Threading.Mutex(false, "Global\\SICAU-AutoLogin.single", out first);
                    if (!first)
                    {
                        Core.Log("已在运行, 本次启动交给已有实例", "WARN");
                        WakeRunningInstance();
                        return;
                    }
                }
                catch { }
            }

            Core.RemoveLegacyTask();   // 老版本用计划任务自启, 被 Defender 判成恶意持久化, 见到就清掉
            Theme.InitScale();       // 先量出系统 DPI, 布局尺寸全靠它换算, 否则高分屏上字会被挤
            Theme.ApplyMode(Core.LoadCfg().Theme);   // 先定主题, 后面所有界面按它来画

            bool auto = false, hotspotOnBoot = false, bootOnce = false, yes = false, doInstall = false, doUninstall = false;
            string hotspotAction = null;
            string installDir = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--auto") auto = true;
                else if (a == "--boot-once") bootOnce = true;
                else if (a == "--hotspot-on-boot") hotspotOnBoot = true;
                else if (a == "--yes" || a == "-y") yes = true;
                else if (a == "--install")
                {
                    doInstall = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-")) { installDir = args[i + 1]; i++; }
                }
                else if (a == "--uninstall") doUninstall = true;
                else if (a == "--hotspot")
                {
                    var hs = new StringBuilder();
                    for (int j = i + 1; j < args.Length; j++)
                    {
                        if (hs.Length > 0) hs.Append(' ');
                        string v = args[j];
                        if (v.IndexOf(' ') >= 0) v = "\"" + v + "\"";
                        hs.Append(v);
                    }
                    hotspotAction = hs.ToString();
                    i = args.Length;
                }
                else if (a.StartsWith("--hotspot=")) hotspotAction = a.Substring("--hotspot=".Length);
            }

            // ---- 卸载 ----
            if (doUninstall)
            {
                if (!yes)
                {
                    var ask = MessageBox.Show(
                        "确定要卸载「校园网自动认证」吗？\n\n" +
                        "将删除：\n" +
                        "  · 开机自启动任务\n" +
                        "  · 开始菜单 / 桌面快捷方式\n" +
                        "  · 程序文件\n\n" +
                        "配置和运行日志会保留。",
                        "卸载 校园网自动认证", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (ask != DialogResult.Yes) return;
                }
                string msg = Core.Uninstall(false, true);
                if (!yes) MessageBox.Show("卸载完成。\n\n" + msg, "校园网自动认证", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // ---- 安装 ----
            if (doInstall)
            {
                if (string.IsNullOrEmpty(installDir)) installDir = Core.DefaultInstallDir();
                var cfgIns = Core.LoadCfg();
                bool wantTask = !string.IsNullOrWhiteSpace(cfgIns.UserId) && !string.IsNullOrEmpty(cfgIns.Password);
                var ir = Core.InstallTo(installDir, true, wantTask);
                ConsoleInit();
                Console.Out.WriteLine(ir.Ok ? ("已安装到: " + ir.Target) : ("安装失败: " + ir.Message));
                Console.Out.Flush();
                return;
            }

            // ---- 热点命令行 ----
            if (hotspotAction != null)
            {
                string hsOut = Core.RunHotspot(hotspotAction);
                ConsoleInit();
                Console.Out.WriteLine(hsOut);
                Console.Out.Flush();
                return;
            }

            if (auto)
            {
                // 开机这一刻是在跟浏览器的认证页弹窗抢时间: 把自己的优先级提上去
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; } catch { }

                var cfg = Core.LoadCfg();
                Core.Log("--------------------------------------------------");
                // 登录前跑（--boot-once）：只负责认证，认证完就退。
                // 不能留在 session 0 里驻留——那时没有桌面，界面起不来，
                // 还会挡住登录后那一次正常启动（互斥体被占用）。
                bool trayMode = bootOnce ? false : MainForm.WantTray(cfg.BootMode);
                Core.Log("开机自动认证: " + (bootOnce ? "登录前跑一次, 认证完就退出" : "静默认证")
                         + ", 成功后" + (trayMode ? "留在托盘继续监测" : "直接退出")
                         + ", 失败" + (bootOnce ? "只记日志不弹窗" : "才弹窗"));

                // 开机自启坏了(指向的程序被删掉/被搬走)要留下痕迹, 并顺手指回当前程序
                try
                {
                    string fixedMsg = Core.RepairAutostartIfDangling();
                    if (!string.IsNullOrEmpty(fixedMsg)) Core.Log(fixedMsg, "WARN");
                    string problem = Core.AutostartProblem();
                    if (!string.IsNullOrEmpty(problem)) Core.Log("开机自启有问题: " + problem, "WARN");
                }
                catch { }

                // 计划任务已经不再延迟启动了(原来登录后要等 20 秒), 所以这里自己等网卡就绪:
                // 一般是开机后 2~6 秒就好, 比固定等 20 秒快得多, 也不会在没网时就白认证一次。
                var bootWatch = System.Diagnostics.Stopwatch.StartNew();
                Core.WaitForNetwork(45);

                Core.AuthOutcome outcome = null;
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try { outcome = Core.DoAuth(cfg); }
                    catch (Exception ex) { Core.Log("异常: " + ex.Message, "ERROR"); }
                    if (outcome != null && outcome.Ok) break;
                    if (attempt < 3 && Core.LooksLikeNotReady(outcome))
                    {
                        Core.Log("第 " + attempt + " 次没成, 可能是网络还没就绪, 5 秒后再试一次");
                        System.Threading.Thread.Sleep(5000);
                        continue;
                    }
                    break;
                }
                bool ok = (outcome != null && outcome.Ok);
                Core.Log("开机认证共耗时 " + bootWatch.ElapsedMilliseconds + " ms");
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal; } catch { }

                bool hotspotBootFailed = false;
                if (hotspotOnBoot && ok)
                {
                    Core.Log("登录后自动开启移动热点");
                    bool started = false;
                    try
                    {
                        string r = Core.RunHotspot("on");
                        if (!string.IsNullOrEmpty(r)) Core.Log(r.Replace("\r\n", " | ").Replace("\n", " | "));
                        started = MainForm.HotspotLooksOn(r);
                    }
                    catch (Exception ex) { Core.Log("热点启动失败: " + ex.Message, "WARN"); }
                    if (!started)
                    {
                        // 开机那一刻系统的"连接配置"列表常常还没就绪, 这一炮打空很正常。
                        // 别就此算了: 记下来, 等界面起来后按 60 秒一次补试(见 StartHotspotRetry)。
                        hotspotBootFailed = true;
                        Core.Log("这次没开成热点, 稍后自动补试", "WARN");
                    }
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // 成功: 安安静静地收束, 不打扰用户
                if (ok)
                {
                    if (!trayMode)
                    {
                        Core.Log("认证成功, 本次不驻留, 直接退出");
                        return;
                    }
                    Core.Log("认证成功, 收束到托盘继续监测");
                    Application.Run(new MainForm { StartHidden = true, RetryHotspotOnBoot = hotspotBootFailed });
                    return;
                }

                // 没成功才弹窗, 让用户看到到底卡在哪
                if (bootOnce)
                {
                    // 登录前跑的这一轮没有桌面, 弹窗没人看得见, 还会把进程挂住
                    Core.Log("认证未成功, 登录前不弹窗, 只记日志; 登录后会再试一次");
                    return;
                }
                Core.Log("认证未成功, 弹出提示窗口");
                bool stay = false;
                try
                {
                    using (var f = new BootResultForm(outcome, cfg))
                    {
                        f.ShowDialog();
                        stay = f.StayInTray;
                    }
                }
                catch (Exception ex) { Core.Log("提示窗口异常: " + ex, "ERROR"); }

                if (stay)
                {
                    Core.Log("用户选择打开主界面");
                    Application.Run(new MainForm());
                }
                else Core.Log("用户选择退出");
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 首次运行: 弹一个向导, 自动检测环境并引导填账号
            var cfg0 = Core.LoadCfg();
            if (string.IsNullOrWhiteSpace(cfg0.UserId))
            {
                using (var wiz = new FirstRunForm())
                {
                    wiz.ShowDialog();
                }
            }

            // 开主界面之前先看一眼开机自启是不是坏的: 用户手动双击打开时,
            // 界面下方的日志区里就能直接看到原因(见 Core.AutostartProblem 的说明)
            try
            {
                string fixedMsg = Core.RepairAutostartIfDangling();
                if (!string.IsNullOrEmpty(fixedMsg)) Core.Log(fixedMsg, "WARN");
                string problem = Core.AutostartProblem();
                if (!string.IsNullOrEmpty(problem)) Core.Log("开机自启有问题: " + problem, "WARN");
            }
            catch { }

            Application.Run(new MainForm());
        }
    }

    /// <summary>
    /// 开机模式二用的确认窗口: 认证完成后把结果告诉用户,
    /// 由用户决定是直接退出还是留在托盘继续后台跑。
    /// </summary>
    public class BootResultForm : Form
    {
        public bool StayInTray = false;

        public BootResultForm(Core.AuthOutcome o, Cfg c)
        {
            bool ok = (o != null && o.Ok);
            string head, detail;

            if (o == null)
            {
                head = "认证异常";
                detail = "认证过程中出了错，可以点「留在托盘」打开主界面看日志。";
            }
            else if (o.Ok && o.AlreadyOnline)
            {
                head = "已联网，无需认证";
                detail = "当前网络本来就是通的，没有做任何操作。";
            }
            else if (o.Ok)
            {
                head = "认证成功";
                detail = "校园网已连接，可以正常上网了。";
            }
            else
            {
                head = "认证失败";
                if (!string.IsNullOrEmpty(o.Reason)) detail = o.Reason;
                else if (!string.IsNullOrEmpty(o.Message)) detail = o.Message;
                else detail = "原因未知，可以点「留在托盘」打开主界面看日志。";
                // 结论后面补一句"下一步做什么"：这个窗口多半是刚开机时看到的，
                // 只给一个名词（「密码错误」）等于让人自己猜。
                string adv = Core.Advice(detail);
                if (adv.Length > 0) detail = detail + "\n\n" + adv;
            }

            Color dot = ok ? Theme.Ok : Theme.Err;

            Text = "开机自动认证";
            Icon = AppIcon.Get(AppIcon.Green);
            AutoScaleMode = AutoScaleMode.None;
            Font = Fonts.UI;
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var root = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 4,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                Padding = Theme.Pad(26, 22, 26, 20),
                BackColor = Theme.Bg
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < 4; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ---- 标题 ----
            root.Controls.Add(new Label
            {
                Text = "校园网自动认证",
                Font = Fonts.Title,
                ForeColor = Theme.Ink,
                BackColor = Theme.Bg,
                AutoSize = true,
                Margin = Theme.Pad(0, 0, 0, 14)
            }, 0, 0);

            // ---- 结果卡片 ----
            var card = new CardPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Theme.Pad(22, 18, 22, 18),
                Margin = Theme.Pad(0, 0, 0, 14)
            };
            var body = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.CardSolid,
                Margin = new Padding(0)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < 3; i++) body.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            body.Controls.Add(new Label
            {
                Text = "●  " + head,
                Font = Fonts.Status,
                ForeColor = dot,
                BackColor = Theme.CardSolid,
                AutoSize = true,
                Margin = Theme.Pad(0, 0, 0, 8)
            }, 0, 0);
            body.Controls.Add(new Label
            {
                Text = detail,
                ForeColor = Theme.Ink,
                BackColor = Theme.CardSolid,
                AutoSize = true,
                MaximumSize = new Size(Theme.Px(400), 0),
                Margin = Theme.Pad(0, 0, 0, 8)
            }, 0, 1);
            body.Controls.Add(new Label
            {
                Tag = "dim",
                Text = "学号 " + (string.IsNullOrWhiteSpace(c.UserId) ? "(未设置)" : c.UserId)
                     + "      " + DateTime.Now.ToString("HH:mm:ss"),
                ForeColor = Theme.InkDim,
                BackColor = Theme.CardSolid,
                AutoSize = true,
                Margin = new Padding(0)
            }, 0, 2);
            card.Controls.Add(body);
            root.Controls.Add(card, 0, 1);

            // ---- 按钮 ----
            // 这个窗口只在"开机认证没成功"时才出现, 所以主按钮是"打开主界面去处理"
            var btnTray = new Win11Button { Text = "打开主界面", Primary = true, MinimumSize = new Size(Theme.Px(120), Theme.Px(32)) };
            var btnExit = new Win11Button { Text = "退出程序", MinimumSize = new Size(Theme.Px(110), Theme.Px(32)) };
            btnExit.Click += (s, e) => { StayInTray = false; DialogResult = DialogResult.OK; Close(); };
            btnTray.Click += (s, e) => { StayInTray = true; DialogResult = DialogResult.OK; Close(); };

            var btns = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                BackColor = Theme.Bg,
                Margin = new Padding(0)
            };
            btns.Controls.Add(btnExit);
            btns.Controls.Add(btnTray);
            root.Controls.Add(btns, 0, 3);

            Controls.Add(root);
            AcceptButton = btnExit;
            CancelButton = btnTray;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Dwm.RoundCorners(Handle);
            Dwm.SetTitleBarDark(Handle, Theme.Dark);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 有的系统要等窗口真正显示出来才认这个属性, 所以显示后再补一次
            Dwm.SetTitleBarDark(Handle, Theme.Dark);
        }

    }

    public class MainForm : Form, IMessageFilter
    {
        InputBox txtUser, txtPass;
        InputBox txtHotspotSsid, txtHotspotPass;
        RichTextBox txtLog;                                          // 用 RichTextBox 才能给搜索命中处标色
        InputBox txtLogSearch;                                       // 日志筛选框
        CustomScrollBar logScroll;                                   // 自绘滚动条
        Label lblLogCount;                                           // 日志行数/匹配计数
        DropDown cboLogLevel;                                        // 日志级别过滤
        Win11Button btnLogReset;                                     // 重置筛选
        int logLevelIdx = 0;                                         // 0=全部 1=INFO 2=WARN+ 3=ERROR
        Win11Button btnExport;                                       // 导出日志
        readonly List<string> allLogLines = new List<string>();      // 完整日志行(筛选只影响显示, 不动这份)
        string logFilter = "";                                       // 当前筛选词
        string curHotspotSsid = "", curHotspotPass = "";
        CheckBox chkAutostart, chkAutoHotspot, chkQuietPortal, chkShow;
        Stepper numInterval, numLogKeep;
        StatusBadge lblStatus;
        Label lblHint, lblLogKeepHint;
        /// <summary>日志为空时盖在日志框上的灰提示。是独立 Label、**不写进 txtLog**，
        /// 否则会被「复制」带走、被滚动、还会被当成一条日志。</summary>
        Label lblLogEmpty;
        Win11Button btnSave, btnAuth, btnHotOn, btnHotOff, btnHotStatus, btnProbe, btnMore;
        Win11Button btnLogCopy, btnLogClear;
        ContextMenuStrip moreMenu, trayMenu;
        StatusBadge lblHotspotState;
        string lastHotspotState = "";
        string lastStatusText = "";
        string lastStatusDetail = "";
        ToolTip tips;      // 按钮名为了挤进一排被缩短了, 全名在这里
        DropDown cboBand, cboTheme, cboBoot;
        // 连接方式: 0=自动, 1=仅有线, 2=仅无线。
        // 中间有一版做成「有线 / 无线」两个页签, 那等于强迫二选一、没有"自动";
        // 笔记本插着网线也可能走无线, 让人自己挑反而费事。改回一个下拉三选一。
        int modeIdx = 0;
        TableLayoutPanel gridHost, grid;   // gridHost 包住 grid;  grid = 设置表
        bool uiReady = false;
        DropDown cboSsid, cboMode;
        Label lblSsid;                     // 「WiFi 名称」标签: 只有"仅无线"时才显示
        NotifyIcon tray;
        bool trayTipShown = false;
        bool reallyExit = false;
        /// <summary>true = 启动时不显示窗口, 只留托盘图标(选"留在托盘"时用)。</summary>
        public bool StartHidden = false;
        Color lastStatusColor = SystemColors.ControlText;
        bool busy = false;
        int trayTicks = 0;   // 周期复检跑了几轮, 用来每隔几轮强制认证一次(见 StartTrayTimer)
        /// <summary>开机那次开热点没成功时置 true: 等系统稳下来再补试几次(见 StartHotspotRetry)。</summary>
        public bool RetryHotspotOnBoot = false;
        System.Windows.Forms.Timer hotspotRetryTimer;
        int hotspotRetryLeft = 0;

        static readonly Font FontUI = new Font("Microsoft YaHei UI", 9F);
        static readonly Font FontTitle = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
        static readonly Font FontMono = new Font("Consolas", 8.5F);

        public MainForm()
        {
            Application.AddMessageFilter(this);   // 日志区滚轮: 光标在日志上时即使没有焦点也滚动
            Icon = AppIcon.Get(AppIcon.Green);   // 窗口/任务栏图标, 跟 EXE 图标保持一致
            BuildUi();
            BuildTray();
            Core.OnLog += AppendLog;
            LoadToUi();
            AppendLog("SICAU-AutoLogin 启动");
            SetStatus("就绪", Theme.InkDim);

            // 配置里如果记着"不要自动弹登录页", 启动时尽量把它落到位
            // (没管理员权限时只是写条日志, 不弹窗打扰)
            try { ApplyQuietPortal(Core.LoadCfg().QuiethPortal, true); } catch { }

            // 启动时按主题刷一遍控件色。
            // (不能指望 cboTheme 的 SelectedIndexChanged: 值没变时它不会触发)
            Restyle(this, Theme.Bg);
            RestyleMoreMenu();
            uiReady = true;
        }

        // ================================================================
        //  界面布局
        //  设计基准 96 DPI; 运行时按 DeviceDpi/96 等比放大整块布局,
        //  这样高分屏下字体和控件一起放大, 不会出现文字被裁切。
        // ================================================================
        const int BaseW = 700;
        const int BaseH = 620;
        Label tipLabel;

        // ================================================================
        //  界面: 全部用 TableLayoutPanel + AutoSize 自动排版。
        //  标签宽度由文字自己撑开, 不管系统 DPI / 字体怎么变都不会被裁切。
        // ================================================================

        // ================================================================
        //  Win11 风格界面
        //  浅灰底 + 白色圆角卡片 + 扁平圆角按钮/输入框
        //  排版用 TableLayoutPanel + AutoSize, 标签宽度由文字自己撑开
        // ================================================================
        TableLayoutPanel root;
        FlowLayoutPanel pnlButtons, pnlBottom;
        FlowLayoutPanel pnlChecks;
        TableLayoutPanel actionRow;
        CardPanel cardSettings, cardHotspot, cardLog;
        Panel header;   // 标题栏(左: 名称 / 右: 界面主题 + 认证成功后)
        TableLayoutPanel titleBox;      // 标题栏左边那块(名称 + 副标题)
        FlowLayoutPanel headerSettings; // 标题栏右边那两个下拉框
        Win11Button btnScan;

        void BuildUi()
        {
            Text = "四川农业大学 校园网自动认证";
            AutoScaleMode = AutoScaleMode.None;
            Font = Fonts.UI;
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.Px(780), Theme.Px(700));
            MinimumSize = new Size(Theme.Px(700), Theme.Px(560));
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                Padding = Theme.Pad(16, 14, 16, 12),
                BackColor = Theme.Bg
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 5; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ---------------- 顶部两个全局下拉 ----------------
            cboTheme = new DropDown(128);
            cboTheme.Height = Theme.Px(30);
            cboTheme.Margin = Padding.Empty;
            cboTheme.Items.AddRange(new object[] { "跟随系统", "浅色", "深色" });
            cboTheme.SelectedIndex = 0;
            cboTheme.SelectedIndexChanged += (s, e) => ApplyTheme(SelectedTheme(), false);

            cboBoot = new DropDown(176);
            cboBoot.Height = Theme.Px(30);
            cboBoot.Margin = Padding.Empty;
            cboBoot.Items.AddRange(new object[] { "自动退出程序", "留在托盘监测" });
            cboBoot.SelectedIndex = 0;
            cboBoot.SelectedIndexChanged += (s, e) => UpdateIntervalEnabled();

            // ---------------- 标题栏 ----------------
            header = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Bg,
                Margin = Theme.Pad(2, 0, 2, 12)
            };
            titleBox = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Theme.Bg,
                Margin = new Padding(0)
            };
            titleBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titleBox.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titleBox.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titleBox.Controls.Add(new Label
            {
                Text = "校园网自动认证",
                Font = Fonts.H1,
                ForeColor = Theme.Ink,
                BackColor = Theme.Bg,
                AutoSize = true,
                Margin = Theme.Pad(0, 0, 0, 4)
            }, 0, 0);
            var pillRow = Flow(pnl =>
            {
                pnl.BackColor = Theme.Bg;
                pnl.Margin = new Padding(0);
                var pill = new StatusBadge { ShowDot = false, BackColor = Theme.Bg, Font = Fonts.Small, Margin = new Padding(0) };
                pill.SetBadge(Sicau.Site.PortalHost, BadgeKind.Neutral);
                pnl.Controls.Add(pill);
                pnl.Controls.Add(new Label
                {
                    Text = "开机自动登录",
                    Font = Fonts.Small,
                    ForeColor = Theme.InkFaint,
                    BackColor = Theme.Bg,
                    AutoSize = true,
                    Tag = "faint",
                    Margin = Theme.Pad(8, 3, 0, 0)
                });
            });
            titleBox.Controls.Add(pillRow, 0, 1);
            titleBox.Location = new Point(0, 0);
            header.Controls.Add(titleBox);

            headerSettings = Flow(pnl =>
            {
                pnl.BackColor = Theme.Bg;
                pnl.Controls.Add(HeaderField("界面主题", cboTheme));
                pnl.Controls.Add(HeaderField("认证成功后", cboBoot));
            });
            header.Controls.Add(headerSettings);
            header.SizeChanged += (s, e) =>
            {
                int x = header.ClientSize.Width - headerSettings.Width;
                headerSettings.Left = Math.Max(titleBox.Right + Theme.Px(14), x);
                headerSettings.Top = Math.Max(0, (titleBox.Height - headerSettings.Height) / 2);
            };
            root.Controls.Add(header, 0, 0);

            // ---------------- Card 1: 账号与网络 ----------------
            cardSettings = new CardPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Theme.Pad(16, 12, 16, 6),
                Margin = Theme.Pad(0, 0, 0, 10)
            };
            gridHost = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 1,
                BackColor = Theme.CardSolid,
                Margin = new Padding(0)
            };
            gridHost.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gridHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            txtUser = new InputBox(168);
            txtPass = new InputBox(168);
            txtPass.Inner.UseSystemPasswordChar = true;
            txtPass.Inner.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoAuthAsync(false); }
            };
            Stretch(txtUser);
            Stretch(txtPass);

            numInterval = new Stepper(100);
            numInterval.Minimum = 0;
            numInterval.Maximum = 1440;
            numInterval.Value = 5;
            lblHint = new Label
            {
                Tag = "faint",
                Text = "分钟 · 0不复检",
                Font = Fonts.Small,
                ForeColor = Theme.InkFaint,
                BackColor = Theme.CardSolid,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = Theme.Pad(0, 0, 0, 10)
            };
            numLogKeep = new Stepper(100);
            numLogKeep.Minimum = 0;
            numLogKeep.Maximum = 720;
            numLogKeep.Value = 24;
            lblLogKeepHint = new Label
            {
                Tag = "faint",
                Text = "小时 · 0不删",
                Font = Fonts.Small,
                ForeColor = Theme.InkFaint,
                BackColor = Theme.CardSolid,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = Theme.Pad(0, 0, 0, 10)
            };
            var pnlInterval = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Controls.Add(numInterval);
                pnl.Controls.Add(lblHint);
            });
            var pnlLogKeep = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Controls.Add(numLogKeep);
                pnl.Controls.Add(lblLogKeepHint);
            });

            cboMode = new DropDown(168);
            cboMode.Items.AddRange(new object[] { "自动", "仅有线", "仅无线" });
            cboMode.SelectedIndex = 0;
            cboMode.SelectedIndexChanged += (s, e) => ApplyMode(cboMode.SelectedIndex);

            cboSsid = new DropDown(168);
            cboSsid.Editable = true;
            btnScan = new Win11Button
            {
                Text = "扫描",
                Subtle = true,
                MinimumSize = new Size(Theme.Px(60), Theme.Px(30)),
                Padding = Theme.Pad(10, 0, 10, 0),
                Margin = Theme.Pad(0, 0, 0, 10)
            };
            btnScan.Click += (s, e) => ScanWifiAsync();
            var pnlSsid = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Controls.Add(cboSsid);
                pnl.Controls.Add(btnScan);
            });

            grid = MakeGrid(3);
            for (int i = 0; i < 4; i++) grid.ColumnStyles[i] = new ColumnStyle(SizeType.AutoSize);
            PutRow(grid, 0, "学号", txtUser, "密码", txtPass);
            PutRow(grid, 1, "检查周期", pnlInterval, "日志保留", pnlLogKeep);
            grid.Controls.Add(MakeLabel("连接方式"), 0, 2);
            cboMode.Margin = Theme.Pad(0, 0, 24, 8);
            Stretch(cboMode);
            grid.Controls.Add(cboMode, 1, 2);
            lblSsid = MakeLabel("WiFi 名称");
            grid.Controls.Add(lblSsid, 2, 2);
            pnlSsid.Margin = Theme.Pad(0, 0, 0, 8);
            grid.Controls.Add(pnlSsid, 3, 2);
            gridHost.Controls.Add(grid, 0, 0);
            cardSettings.Controls.Add(gridHost);
            root.Controls.Add(cardSettings, 0, 1);

            // ---------------- Card 2: 移动热点 ----------------
            txtHotspotSsid = new InputBox(168);
            txtHotspotPass = new InputBox(168);
            txtHotspotPass.Inner.UseSystemPasswordChar = true;
            Stretch(txtHotspotSsid);
            Stretch(txtHotspotPass);

            cboBand = new DropDown(168);
            cboBand.Items.AddRange(new object[] { "自动", "仅 2.4GHz", "仅 5GHz" });
            cboBand.SelectedIndex = 0;

            cardHotspot = new CardPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Theme.Pad(16, 12, 16, 6),
                Margin = Theme.Pad(0, 0, 0, 10)
            };
            var hotWrap = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Theme.CardSolid,
                Margin = new Padding(0)
            };
            hotWrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            hotWrap.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            hotWrap.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var hotTitle = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Margin = Theme.Pad(0, 0, 0, 8);
                pnl.Controls.Add(new Label
                {
                    Text = "移动热点",
                    Font = Fonts.UIBold,
                    ForeColor = Theme.Ink,
                    BackColor = Theme.CardSolid,
                    AutoSize = true,
                    Margin = Theme.Pad(0, 0, 8, 0)
                });
                lblHotspotState = new StatusBadge { BackColor = Theme.CardSolid, Font = Fonts.Small, Margin = Theme.Pad(0, 2, 0, 0) };
                lblHotspotState.SetBadge("状态未知", BadgeKind.Neutral);
                pnl.Controls.Add(lblHotspotState);
            });
            var gridHot = MakeGrid(2);
            PutRow(gridHot, 0, "热点名称", txtHotspotSsid, "热点密码", txtHotspotPass);
            var pnlHotBtns = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Controls.Add(cboBand);
                pnl.Controls.Add(Gap());
                pnl.Controls.Add(btnHotOn = MkB("开热点", false, (s, e) => DoHotspot("on")));
                pnl.Controls.Add(btnHotOff = MkB("关热点", false, (s, e) => DoHotspot("off")));
                pnl.Controls.Add(btnHotStatus = MkB("状态诊断", false, (s, e) => DoHotspot("status")));
            });
            btnHotOn.Secondary = true;
            btnHotOff.Subtle = true;
            btnHotStatus.Subtle = true;
            pnlHotBtns.Margin = Theme.Pad(0, 0, 0, 4);
            cboBand.Margin = Theme.Pad(0, 0, 4, 0);
            gridHot.Controls.Add(MakeLabel("热点频段"), 0, 1);
            gridHot.SetColumnSpan(pnlHotBtns, 3);
            gridHot.Controls.Add(pnlHotBtns, 1, 1);
            hotWrap.Controls.Add(hotTitle, 0, 0);
            hotWrap.Controls.Add(gridHot, 0, 1);
            cardHotspot.Controls.Add(hotWrap);
            root.Controls.Add(cardHotspot, 0, 2);

            // ---------------- 控制选项: 直接放在窗口底上, 不再套一条细胶囊卡片 ----------------
            pnlChecks = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = Theme.Bg,
                Margin = Theme.Pad(2, 0, 0, 8),
                Padding = new Padding(0)
            };
            chkAutostart = MakeCheck("开机自动认证");
            chkAutostart.Checked = true;
            chkAutostart.Margin = Theme.Pad(0, 0, 18, 0);
            chkAutoHotspot = MakeCheck("登录后自动开热点");
            chkAutoHotspot.Margin = Theme.Pad(0, 0, 18, 0);
            chkQuietPortal = MakeCheck("不自动弹登录页");
            chkQuietPortal.Margin = Theme.Pad(0, 0, 18, 0);
            chkShow = MakeCheck("显示密码");
            chkShow.Margin = new Padding(0);
            chkShow.CheckedChanged += (s, e) =>
            {
                txtPass.Inner.UseSystemPasswordChar = !chkShow.Checked;
                txtHotspotPass.Inner.UseSystemPasswordChar = !chkShow.Checked;
            };
            pnlChecks.Controls.Add(chkAutostart);
            pnlChecks.Controls.Add(chkAutoHotspot);
            pnlChecks.Controls.Add(chkQuietPortal);
            pnlChecks.Controls.Add(chkShow);
            root.Controls.Add(pnlChecks, 0, 3);

            // ---------------- 主操作栏: 左按钮, 右状态胶囊 ----------------
            actionRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Theme.Bg,
                Margin = Theme.Pad(2, 0, 2, 10)
            };
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actionRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlButtons = Flow(pnl =>
            {
                pnl.BackColor = Theme.Bg;
                pnl.Margin = new Padding(0);
                pnl.Controls.Add(btnSave = MkB("保存", false, (s, e) => DoSave()));
                pnl.Controls.Add(btnAuth = MkB("认证", true, (s, e) => DoAuthAsync(false)));
                pnl.Controls.Add(btnProbe = MkB("检测", false, (s, e) => DoProbeAsync()));
                pnl.Controls.Add(Gap());
                pnl.Controls.Add(btnMore = MkB("更多 ▾", false, (s, e) => ShowMoreMenu()));
            });
            btnSave.Secondary = true;
            btnProbe.Subtle = true;
            btnMore.Subtle = true;
            lblStatus = new StatusBadge { BackColor = Theme.Bg, Font = Fonts.UI, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            lblStatus.SetBadge("就绪", BadgeKind.Neutral);
            actionRow.Controls.Add(pnlButtons, 0, 0);
            actionRow.Controls.Add(lblStatus, 1, 0);
            root.Controls.Add(actionRow, 0, 4);

            moreMenu = BuildMoreMenu();

            tips = new ToolTip { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 8000 };
            tips.SetToolTip(btnSave, "保存设置并立即应用");
            tips.SetToolTip(btnAuth, "立即认证一次");
            tips.SetToolTip(btnProbe, "检测当前连接状态");
            tips.SetToolTip(btnMore, "更多：配置目录、修复热点、安装/卸载、检查更新、关于");
            tips.SetToolTip(chkQuietPortal, "不自动弹出校园网登录页（改的是 Windows 的联网探测，需要管理员权限）");
            tips.SetToolTip(chkAutostart, "开机时自动执行认证");
            tips.SetToolTip(chkAutoHotspot, "认证成功后自动开启移动热点");
            tips.SetToolTip(chkShow, "同时显示/隐藏校园网密码与热点密码");
            tips.SetToolTip(txtUser.Inner, "学号（13 位）");
            tips.SetToolTip(txtPass.Inner, "校园网密码（用 DPAPI 加密保存在本机，日志里不会出现明文）");
            tips.SetToolTip(txtHotspotSsid.Inner, "热点名称。只连有线时要填，名字要和手机开的热点完全一致");
            tips.SetToolTip(txtHotspotPass.Inner, "热点密码（至少 8 位）");

            // ---------------- 日志与诊断卡片 ----------------
            cardLog = new CardPanel
            {
                Dock = DockStyle.Fill,
                Padding = Theme.Pad(16, 12, 16, 12),
                Margin = Theme.Pad(0, 0, 0, 8),
                MinimumSize = new Size(0, Theme.Px(150))
            };
            var logWrap = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Theme.CardSolid,
                Margin = Padding.Empty
            };
            logWrap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logWrap.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logWrap.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var logToolbar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Theme.CardSolid,
                Margin = Theme.Pad(0, 0, 0, 8)
            };
            logToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logToolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logToolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 第一行: 标题 + 行数/匹配计数 ... 右侧: 导出/复制/清空(明确的次级按钮)
            var logTitleRow = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Margin = new Padding(0);
                pnl.Controls.Add(new Label
                {
                    Text = "运行日志",
                    Font = Fonts.UIBold,
                    ForeColor = Theme.Ink,
                    BackColor = Theme.CardSolid,
                    AutoSize = true,
                    Margin = Theme.Pad(0, 0, 10, 0)
                });
                lblLogCount = new Label
                {
                    Text = "0 行",
                    Font = Fonts.Small,
                    ForeColor = Theme.InkFaint,
                    BackColor = Theme.CardSolid,
                    AutoSize = true,
                    Tag = "faint",
                    Margin = new Padding(0)
                };
                pnl.Controls.Add(lblLogCount);
            });
            var logRight = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = Theme.CardSolid,
                Margin = new Padding(0),
                Padding = new Padding(0),
                Anchor = AnchorStyles.Right
            };
            btnLogClear = MkB("清空", false, (s, e) => DoClearLog());
            btnLogCopy = MkB("复制", false, (s, e) => DoCopyLog());
            btnExport = MkB("导出", false, (s, e) => DoExportLog());
            btnLogClear.Secondary = true;
            btnLogCopy.Secondary = true;
            btnExport.Secondary = true;
            btnLogClear.MinimumSize = new Size(Theme.Px(60), Theme.Px(28));
            btnLogCopy.MinimumSize = new Size(Theme.Px(60), Theme.Px(28));
            btnExport.MinimumSize = new Size(Theme.Px(60), Theme.Px(28));
            btnLogClear.Padding = Theme.Pad(10, 0, 10, 0);
            btnLogCopy.Padding = Theme.Pad(10, 0, 10, 0);
            btnExport.Padding = Theme.Pad(10, 0, 10, 0);
            logRight.Controls.Add(btnLogClear);
            logRight.Controls.Add(btnLogCopy);
            logRight.Controls.Add(btnExport);

            // 第二行: 筛选输入框 + 级别下拉 + 重置筛选
            var logLeft = Flow(pnl =>
            {
                pnl.BackColor = Theme.CardSolid;
                pnl.Margin = Theme.Pad(0, 6, 0, 0);
                pnl.Controls.Add(new Label
                {
                    Text = "筛选",
                    Font = Fonts.Small,
                    ForeColor = Theme.InkDim,
                    BackColor = Theme.CardSolid,
                    AutoSize = true,
                    Margin = Theme.Pad(0, 0, 6, 0)
                });
                txtLogSearch = new InputBox(190);
                txtLogSearch.Height = Theme.Px(28);
                txtLogSearch.Margin = Theme.Pad(0, 0, 8, 0);
                txtLogSearch.SetPlaceholder("搜索日志关键字…");
                txtLogSearch.TextChangedInner += (s, e) => { logFilter = txtLogSearch.Text.Trim(); RenderLog(true); };
                pnl.Controls.Add(txtLogSearch);
                cboLogLevel = new DropDown(112);
                cboLogLevel.Height = Theme.Px(28);
                cboLogLevel.Margin = Theme.Pad(0, 0, 8, 0);
                cboLogLevel.Items.AddRange(new object[] { "全部级别", "仅 INFO", "仅 WARN+", "仅 ERROR" });
                cboLogLevel.SelectedIndex = 0;
                cboLogLevel.SelectedIndexChanged += (s, e) => { logLevelIdx = Math.Max(0, cboLogLevel.SelectedIndex); RenderLog(true); };
                pnl.Controls.Add(cboLogLevel);
                btnLogReset = MkB("重置筛选", false, (s, e) => ResetLogFilter());
                btnLogReset.Secondary = true;
                btnLogReset.Font = Fonts.Small;
                btnLogReset.MinimumSize = new Size(Theme.Px(70), Theme.Px(28));
                btnLogReset.Padding = Theme.Pad(8, 0, 8, 0);
                btnLogReset.Margin = new Padding(0);
                pnl.Controls.Add(btnLogReset);
            });
            logToolbar.Controls.Add(logTitleRow, 0, 0);
            logToolbar.Controls.Add(logRight, 1, 0);
            logToolbar.Controls.Add(logLeft, 0, 1);
            logToolbar.SetColumnSpan(logLeft, 2);
            tips.SetToolTip(btnExport, "把全部日志导出为 txt 文件（不受筛选影响）");
            tips.SetToolTip(btnLogCopy, "复制当前筛选结果到剪贴板");
            tips.SetToolTip(btnLogClear, "清空界面和磁盘上的日志文件");
            tips.SetToolTip(btnLogReset, "清除关键字与级别筛选，显示全部日志");
            tips.SetToolTip(txtLogSearch.Inner, "按关键字实时筛选日志（不区分大小写）");
            tips.SetToolTip(cboLogLevel, "按日志级别筛选：全部 / INFO / WARN+ / ERROR");

            var logBody = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardSolid, Margin = new Padding(0) };
            txtLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = RichTextBoxScrollBars.None,
                WordWrap = true,
                Font = Fonts.Mono,
                BackColor = Theme.CardSolid,
                ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.None,
                DetectUrls = false
            };
            logScroll = new CustomScrollBar { Dock = DockStyle.Right, Width = Theme.Px(8), BackColor = Theme.CardSolid };
            txtLog.VScroll += (s, e) => SyncLogScroll();
            txtLog.Resize += (s, e) => SyncLogScroll();
            txtLog.HandleCreated += (s, e) => SyncLogScroll();
            logScroll.ValueChanged += (s, e) => ScrollLogTo(logScroll.Value);
            lblLogEmpty = new Label
            {
                Text = "暂无记录，点「认证」开始",
                Font = Fonts.UI,
                ForeColor = Theme.InkFaint,
                BackColor = Theme.CardSolid,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Visible = false
            };
            logBody.Controls.Add(txtLog);
            logBody.Controls.Add(logScroll);
            logBody.Controls.Add(lblLogEmpty);
            lblLogEmpty.BringToFront();
            logWrap.Controls.Add(logToolbar, 0, 0);
            logWrap.Controls.Add(logBody, 0, 1);
            cardLog.Controls.Add(logWrap);
            root.Controls.Add(cardLog, 0, 5);

            // ---------------- 底部弱脚注: 可点击打开配置目录 ----------------
            pnlBottom = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), Padding = new Padding(0) };
            tipLabel = new Label
            {
                Tag = "faint",
                Text = "配置和日志保存在 " + Core.Dir + "  ·  点击打开",
                Font = Fonts.Link,
                ForeColor = Theme.InkFaint,
                BackColor = Theme.Bg,
                AutoSize = true,
                Cursor = Cursors.Hand,
                Margin = Theme.Pad(2, 2, 0, 0)
            };
            tipLabel.Click += (s, e) => { try { Process.Start("explorer.exe", "\"" + Core.Dir + "\""); } catch { } };
            root.Controls.Add(tipLabel, 0, 6);

            Controls.Add(root);
        }

        /// <summary>
        /// 窗口底色: 竖向淡渐变 + 左上角一团强调色柔光。
        /// 呼应 DSH 的玻璃质感 —— 卡片是半透明的, 底下得有点颜色变化才显得出层次。
        /// </summary>
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetDpiForWindow(IntPtr hwnd);

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0)   // WM_DPICHANGED
            {
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (newDpi >= 72 && newDpi <= 480)
                {
                    try
                    {
                        Core.Log("WM_DPICHANGED: " + newDpi);
                        BeginInvoke(new Action(() => RebuildForDpi(newDpi)));
                    }
                    catch (Exception ex) { try { Core.Log("DPI 消息处理失败: " + ex.Message, "WARN"); } catch { } }
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>跨屏 DPI 变化时按新 DPI 重建整棵界面, 并保留当前未保存的输入。</summary>
        void RebuildForDpi(int dpi)
        {
            try
            {
                float newScale = dpi / 96f;
                if (newScale < 0.75f) newScale = 0.75f;
                if (newScale > 3f) newScale = 3f;
                if (Math.Abs(newScale - Theme.Scale) < 0.01f) return;
                try { Core.Log("DPI 重建: " + Theme.Scale + " -> " + newScale); } catch { }

                // 1) 抓取当前界面值(未保存的编辑也不能丢)
                string dUser = txtUser == null ? "" : txtUser.Text;
                string dPass = txtPass == null ? "" : txtPass.Text;
                string dHotSsid = txtHotspotSsid == null ? "" : txtHotspotSsid.Text;
                string dHotPass = txtHotspotPass == null ? "" : txtHotspotPass.Text;
                string dSsid = cboSsid == null ? "" : cboSsid.Text;
                int dInterval = numInterval == null ? 0 : numInterval.Value;
                int dLogKeep = numLogKeep == null ? 0 : numLogKeep.Value;
                int dMode = cboMode == null ? 0 : cboMode.SelectedIndex;
                int dBand = cboBand == null ? 0 : cboBand.SelectedIndex;
                int dTheme = cboTheme == null ? 0 : cboTheme.SelectedIndex;
                int dBoot = cboBoot == null ? 0 : cboBoot.SelectedIndex;
                bool dAuto = chkAutostart == null || chkAutostart.Checked;
                bool dAutoHot = chkAutoHotspot != null && chkAutoHotspot.Checked;
                bool dQuiet = chkQuietPortal != null && chkQuietPortal.Checked;
                bool dShow = chkShow != null && chkShow.Checked;

                // 2) 换缩放并释放旧控件
                Theme.Scale = newScale;
                if (tips != null) { tips.Dispose(); tips = null; }
                if (moreMenu != null) { moreMenu.Dispose(); moreMenu = null; }
                SuspendLayout();
                var old = new List<Control>();
                foreach (Control c in Controls) old.Add(c);
                Controls.Clear();
                foreach (Control c in old) { try { c.Dispose(); } catch { } }

                // 3) 重建并恢复
                BuildUi();
                txtUser.Text = dUser;
                txtPass.Text = dPass;
                txtHotspotSsid.Text = dHotSsid;
                txtHotspotPass.Text = dHotPass;
                cboSsid.Text = dSsid;
                numInterval.Value = dInterval;
                numLogKeep.Value = dLogKeep;
                chkAutostart.Checked = dAuto;
                chkAutoHotspot.Checked = dAutoHot;
                chkQuietPortal.Checked = dQuiet;
                chkShow.Checked = dShow;
                txtPass.Inner.UseSystemPasswordChar = !dShow;
                txtHotspotPass.Inner.UseSystemPasswordChar = !dShow;
                cboMode.SelectedIndex = dMode;
                cboBand.SelectedIndex = dBand;
                cboTheme.SelectedIndex = dTheme;
                cboBoot.SelectedIndex = dBoot;
                UpdateIntervalEnabled();
                txtLogSearch.Text = logFilter;
                cboLogLevel.SelectedIndex = logLevelIdx;

                Restyle(this, Theme.Bg);
                RestyleMoreMenu();
                RenderLog();
                SetStatus(lastStatusText.Length > 0 ? lastStatusText : "就绪", lastStatusColor);
                SetHotspotState(lastHotspotState);
                ResumeLayout(true);
                AdaptSize();
                PerformLayout();
                Invalidate(true);
                try { Dwm.SetTitleBarDark(Handle, Theme.Dark); } catch { }
            }
            catch (Exception ex) { try { Core.Log("DPI 重建失败: " + ex, "ERROR"); } catch { } }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 干净的窗口底色, 不再叠大面积渐变和柔光
            e.Graphics.Clear(Theme.Bg);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Dwm.RoundCorners(Handle);      // Win11 圆角窗口(旧系统自动忽略)
            Dwm.SetTitleBarDark(Handle, Theme.Dark);
            RefreshTrayStateAsync();       // 探一次网络, 决定托盘图标蓝还是红
            StartTrayTimer();              // 留在托盘时按周期自动复检
            HookPowerEvents();             // 睡眠/断网恢复后立刻复检(见 WakeCheck)
            if (RetryHotspotOnBoot) { RetryHotspotOnBoot = false; StartHotspotRetry(); }   // 只有开机那次开热点失败才用
            try
            {
                int wd = GetDpiForWindow(Handle);
                if (wd > 0 && Math.Abs(wd / 96f - Theme.Scale) > 0.01f)
                    BeginInvoke(new Action(() => RebuildForDpi(wd)));
            }
            catch { }
        }

        /// <summary>标题栏右边用的「小标签 + 下拉框」, 标签跟下拉框垂直居中。</summary>
        Control HeaderField(string label, Control box)
        {
            box.Margin = new Padding(0);
            return Flow(pnl =>
            {
                pnl.BackColor = Theme.Bg;
                pnl.Margin = Theme.Pad(14, 0, 0, 0);
                var lb = new Label
                {
                    Text = label,
                    Font = Fonts.Small,
                    ForeColor = Theme.InkDim,
                    BackColor = Theme.Bg,
                    AutoSize = false,
                    Height = box.Height,
                    Width = TextRenderer.MeasureText(label, Fonts.Small).Width + Theme.Px(2),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Tag = "dim",
                    Margin = Theme.Pad(0, 0, 6, 0)
                };
                pnl.Controls.Add(lb);
                pnl.Controls.Add(box);
            });
        }

        Win11Button MkB(string text, bool primary, EventHandler onClick)
        {
            var b = new Win11Button { Text = text, Primary = primary };
            b.Click += onClick;
            return b;
        }

        /// <summary>按钮排里的一条细竖线: 把「主操作」和「维护类」隔开。
        /// 不用普通 Panel 是因为它的 BackColor 不能带 alpha（会抛"控件不支持透明的背景色"），
        /// 而主题里的分隔色都是带 alpha 的, 所以自己画一条线。</summary>
        static Control Gap()
        {
            return new Divider
            {
                Size = new Size(Theme.Px(1), Theme.Px(20)),
                Margin = Theme.Pad(7, 14, 7, 0)
            };
        }

        sealed class Divider : Control
        {
            public Divider()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = Theme.CardSolid;     // 必须是不透明实色
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                using (var p = new Pen(Theme.InputBorder, Math.Max(1f, Theme.Scale)))
                    e.Graphics.DrawLine(p, Width / 2f, 0, Width / 2f, Height);
            }
        }

        string SelectedTheme()
        {
            if (cboTheme.SelectedIndex == 1) return "light";
            if (cboTheme.SelectedIndex == 2) return "dark";
            return "auto";
        }

        string SelectedBootMode()
        {
            // 0 = 认证成功后自动退出, 1 = 认证成功后留在托盘继续监测
            return cboBoot.SelectedIndex == 1 ? "tray" : "exit";
        }

        static int BootIndex(string mode)
        {
            return WantTray(mode) ? 1 : 0;
        }

        /// <summary>
        /// 认证成功后要不要留在托盘后台继续跑。
        /// 兼容老配置: confirm(原来的"弹窗确认") 归到留在托盘, silent 归到自动退出。
        /// </summary>
        public static bool WantTray(string bootMode)
        {
            return string.Equals(bootMode, "tray", StringComparison.OrdinalIgnoreCase)
                || string.Equals(bootMode, "confirm", StringComparison.OrdinalIgnoreCase);
        }

        static int ThemeIndex(string mode)
        {
            if (string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        /// <summary>切换主题并立即重绘整个界面。</summary>
        void ApplyTheme(string mode, bool save)
        {
            Color oldOk = Theme.Ok, oldErr = Theme.Err, oldDim = Theme.InkDim;
            Theme.ApplyMode(mode);

            if (lastStatusColor == oldOk) lastStatusColor = Theme.Ok;
            else if (lastStatusColor == oldErr) lastStatusColor = Theme.Err;
            else if (lastStatusColor == oldDim) lastStatusColor = Theme.InkDim;

            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            Restyle(this, Theme.Bg);
            if (lblStatus != null && lastStatusText.Length > 0) SetStatus(lastStatusText, lastStatusColor);
            RestyleMoreMenu();
            SetHotspotState(lastHotspotState);

            try { if (IsHandleCreated) Dwm.SetTitleBarDark(Handle, Theme.Dark); } catch { }
            Invalidate(true);

            if (save)
            {
                var c = Core.LoadCfg();
                c.Theme = mode;
                try { Core.SaveCfg(c); } catch { }
            }
        }

        /// <summary>按当前主题重新给整棵控件树刷色。</summary>
        void Restyle(Control parent, Color surface)
        {
            foreach (Control c in parent.Controls)
            {
                Color childSurface = surface;
                var ib = c as InputBox;
                var cp = c as CardPanel;
                var dd = c as DropDown;
                var sp = c as Stepper;

                if (ib != null)
                {
                    ib.BackColor = surface;
                    ib.Fill = Theme.FieldSolid;
                    ib.Line = Theme.FieldBorder;
                    if (ib.Inner != null) { ib.Inner.BackColor = Theme.FieldSolid; ib.Inner.ForeColor = Theme.Ink; }
                }
                else if (cp != null)
                {
                    // 卡片底 = 父级实色(圆角外就是父级色), 填充用不透明的 CardSolid。
                    cp.BackColor = surface;
                    cp.Fill = Theme.CardSolid;
                    cp.Line = Theme.CardBorder;
                    childSurface = Theme.CardSolid;
                }
                else if (dd != null)
                {
                    dd.Restyle();
                }
                else if (sp != null)
                {
                    sp.Restyle();
                }
                else if (c is TextBox || c is RichTextBox)
                {
                    // RichTextBox 不继承 TextBox(两者都继承 TextBoxBase), 所以要单列一支,
                    // 否则日志区在切换主题时不会被刷色。
                    c.BackColor = Theme.CardSolid;
                    c.ForeColor = Theme.Ink;
                }
                else if (c is ComboBox || c is ListBox)
                {
                    c.BackColor = Theme.FieldBg;
                    c.ForeColor = Theme.Ink;
                }
                else
                {
                    // 普通控件(面板/文字/复选框)一律用父级实色打底: 不再出现「透明控件」。
                    // WinForms 的透明子控件会要求父级先把自己重绘一遍再贴上来, 嵌套几层之后
                    // 在真实消息循环里会错位 —— 页签/按钮上叠出别的控件的文字(2026-10-28 实测)。
                    c.BackColor = surface;
                    if (c is Label || c is CheckBox)
                    {
                        if (c is Label && ("faint".Equals(c.Tag) || c == tipLabel)) c.ForeColor = Theme.InkFaint;
                        else c.ForeColor = ("dim".Equals(c.Tag)) ? Theme.InkDim : Theme.Ink;
                    }
                }

                if (c.HasChildren) Restyle(c, childSurface);
                c.Invalidate();
            }
        }
        // ================================================================
        //  设置区分页: 有线 / 无线 / 热点
        //  高度按"当前页"算, 所以切到短的那页窗口会跟着缩
        // ================================================================
        TableLayoutPanel MakeGrid(int rows)
        {
            var g = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = rows,
                BackColor = Theme.CardSolid,
                Margin = new Padding(0)
            };
            for (int i = 0; i < 4; i++) g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < rows; i++) g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return g;
        }

        /// <summary>让控件跟着所在列一起变宽（不改变高度）。
        /// 网格是 4 列全 AutoSize：列宽由「最宽那一格」决定，其他格里的控件如果保持原宽，
        /// 右边就留一段死区（实测学号框右沿到「密码」标签之间有 125px 空白）。
        /// 套上这个之后，窄列里的控件也会铺满自己的格子。</summary>
        static void Stretch(Control c)
        {
            if (c == null) return;
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        }

        /// <summary>往指定页里放一行, 左右各一组「标签 + 控件」, 任一侧传 null 就留空。</summary>
        void PutRow(TableLayoutPanel g, int row, string labelL, Control cL, string labelR, Control cR)
        {
            if (labelL != null)
            {
                g.Controls.Add(MakeLabel(labelL), 0, row);
                if (cL != null) { cL.Margin = Theme.Pad(0, 0, 24, 8); Stretch(cL); g.Controls.Add(cL, 1, row); }
            }
            if (labelR != null)
            {
                g.Controls.Add(MakeLabel(labelR), 2, row);
                if (cR != null) { cR.Margin = Theme.Pad(0, 0, 0, 8); Stretch(cR); g.Controls.Add(cR, 3, row); }
            }
        }

        /// <summary>显示/隐藏表格里的一整行: 行里的控件和行高一起改, 藏起来的行不留空位。</summary>
        static void ShowRow(TableLayoutPanel g, int row, bool show)
        {
            if (g == null) return;
            foreach (Control c in g.Controls)
                if (g.GetRow(c) == row) c.Visible = show;
            if (row < g.RowStyles.Count)
                g.RowStyles[row] = show ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Absolute, 0);
            g.PerformLayout();
        }

        /// <summary>连接方式变化: 0=自动 1=仅有线 2=仅无线。
        /// 只有「仅无线」需要填 WiFi 名称, 其余两种把它收起来(行里的其他格子不受影响)。</summary>
        void ApplyMode(int idx)
        {
            if (idx < 0 || idx > 2) idx = 0;
            modeIdx = idx;
            bool needSsid = idx == 2;
            if (lblSsid != null) lblSsid.Visible = needSsid;
            if (cboSsid != null && cboSsid.Parent != null) cboSsid.Parent.Visible = needSsid;
            // 「WiFi 名称」整组藏起来时，右边三列（标签+两格控件）就空了 594px。
            // 让「连接方式」横跨这三列把这一行铺满，切回「仅无线」再收成普通一格。
            if (cboMode != null && grid != null) grid.SetColumnSpan(cboMode, needSsid ? 1 : 3);
            if (uiReady) AdaptSize();
        }

        /// <summary>配置里的连接方式 -> 下拉索引。老配置的 auto 就是 0(自动)。</summary>
        static int ModeIndex(string mode)
        {
            if (string.Equals(mode, "wired", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(mode, "wifi", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        Label MakeLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = Fonts.UI,
                ForeColor = Theme.InkDim,
                BackColor = Theme.CardSolid,
                Tag = "dim",
                Margin = Theme.Pad(0, 0, 12, 8)
            };
        }

        CheckBox MakeCheck(string text)
        {
            var c = new Win11CheckBox();
            c.Text = text;
            c.Font = Fonts.UI;
            c.AutoSize = false;
            c.Size = new Size(Theme.Px(26) + TextRenderer.MeasureText(text, Fonts.UI).Width + Theme.Px(4), Theme.Px(24));
            c.BackColor = Theme.Bg;
            c.ForeColor = Theme.Ink;
            c.Anchor = AnchorStyles.Left;
            return c;
        }

        FlowLayoutPanel Flow(Action<FlowLayoutPanel> fill)
        {
            var p = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            fill(p);
            // 包在里面的控件默认带 3px 上下外边距, 会让整行比输入框高 6px —— 行距就白多一格。
            foreach (Control k in p.Controls)
                k.Margin = new Padding(k.Margin.Left, 0, k.Margin.Right, 0);
            return p;
        }

        /// <summary>扫描附近的 WiFi, 填进下拉框。</summary>
        void ScanWifiAsync()
        {
            if (btnScan == null || !btnScan.Enabled) return;
            btnScan.Enabled = false;
            btnScan.Text = "扫描中";
            Task.Run(() =>
            {
                var list = Core.ScanWifiNetworks();
                string cur = Core.CurrentWifiSsid();
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        string keep = cboSsid.Text;
                        cboSsid.Items.Clear();
                        foreach (var s in list) cboSsid.Items.Add(s);
                        if (keep.Length > 0) cboSsid.Text = keep;
                        else if (cur.Length > 0) cboSsid.Text = cur;

                        btnScan.Enabled = true;
                        btnScan.Text = "扫描";
                        if (list.Count == 0) AppendLog("没扫描到 WiFi（可能没有无线网卡，或无线服务未开启）");
                        else AppendLog("扫描到 " + list.Count + " 个 WiFi" + (cur.Length > 0 ? "，当前连接: " + cur : ""));
                    }));
                }
                catch { }
            });
        }

        /// <summary>按内容自适应初始窗口大小, 既不裁切也不超出屏幕。</summary>
        void AdaptSize()
        {
            try
            {
                int headerNeed = titleBox == null ? 0
                    : titleBox.PreferredSize.Width + headerSettings.Margin.Horizontal + headerSettings.PreferredSize.Width;
                int needW = Math.Max(actionRow.PreferredSize.Width,
                            Math.Max(headerNeed,
                            Math.Max(cardSettings.PreferredSize.Width,
                            Math.Max(cardHotspot.PreferredSize.Width, pnlChecks.PreferredSize.Width)))) + Theme.Px(40);

                // 高度 = 每一行「自己要的高度 + 自己的下外边距」逐行累加, 不漏 Margin。
                int fixedH = root.Padding.Vertical + cardLog.MinimumSize.Height + cardLog.Margin.Vertical;
                foreach (Control c in root.Controls)
                {
                    if (c == cardLog) continue;
                    fixedH += c.PreferredSize.Height + c.Margin.Vertical;
                }

                int bw = Width - ClientSize.Width, bh = Height - ClientSize.Height;
                MinimumSize = new Size(
                    Math.Max(Theme.Px(700), needW + bw),
                    Math.Min(fixedH + bh, Theme.Px(560)));

                ClientSize = new Size(
                    Math.Max(needW, Math.Max(Theme.Px(560), MinimumSize.Width - bw)),
                    Math.Max(fixedH, Theme.Px(380)));

                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int w = Math.Min(ClientSize.Width, wa.Width - Theme.Px(24));
                int h = Math.Min(ClientSize.Height, wa.Height - Theme.Px(24));
                if (w != ClientSize.Width || h != ClientSize.Height) ClientSize = new Size(w, h);
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AdaptSize();
            try { Dwm.SetTitleBarDark(Handle, Theme.Dark); } catch { }
            ScanWifiAsync();
            LoadHotspotInfoAsync();
            StartAutoUpdateCheck();
            // 测试钩子: SICAU_TEST_DPI=96/144/192 可在启动后走一遍动态 DPI 重建
            string td = Environment.GetEnvironmentVariable("SICAU_TEST_DPI");
            if (!string.IsNullOrEmpty(td))
            {
                int v;
                if (int.TryParse(td, out v)) BeginInvoke(new Action(() => RebuildForDpi(v)));
            }
        }

        /// <summary>
        /// 每 7 天在后台问一次「有没有新版本」。
        ///
        /// 为什么需要它: 检查更新藏在「关于」里, 绝大多数同学一辈子不会点,
        /// 于是永远停在旧版本 —— 而旧版本正是修掉的 bug。
        /// 为什么可以放心跑: 失败一律静默(校园网里 api.github.com 常常不通),
        /// 只有真的有新版才写一行日志 + 一个托盘气泡, 不会刷屏。
        /// </summary>
        void StartAutoUpdateCheck()
        {
            try { if (!Core.UpdateCheckDue()) return; }
            catch { return; }
            Task.Run(() =>
            {
                Core.Update.Info info;
                try { info = Core.Update.Check(); } catch { return; }
                if (info == null || !info.Ok) return;    // 不通不算查过: 下次启动再试
                Core.MarkUpdateChecked();
                if (!info.HasNewer) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        AppendLog("发现新版本 v" + info.RemoteVersion.TrimStart('v', 'V')
                                  + "（当前 v" + Core.AppVersion + "）：打开「关于」可以点「打开下载页」");
                        if (tray != null && tray.Visible)
                            tray.ShowBalloonTip(4000, "校园网自动认证",
                                "有新版本 v" + info.RemoteVersion.TrimStart('v', 'V') + "，打开「关于」可更新",
                                ToolTipIcon.Info);
                    }));
                }
                catch { }
            });
        }

        // ------------------------------------------------ 托盘
        // ------------------------------------------------ 托盘图标状态
        /// <summary>托盘图标底色: 蓝色 = 已连上校园网, 红色 = 未连上。</summary>
        void SetTrayState(bool online)
        {
            if (tray == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => SetTrayState(online))); } catch { }
                return;
            }
            try
            {
                tray.Icon = AppIcon.Get(online ? AppIcon.Blue : AppIcon.Red);
                tray.Text = online ? "校园网自动认证 · 已连上" : "校园网自动认证 · 未连上";
            }
            catch { }
        }

        /// <summary>后台探一次网络, 回主线程更新托盘图标与状态胶囊。</summary>
        void RefreshTrayStateAsync()
        {
            Task.Run(() =>
            {
                bool on = false;
                string detail = "";
                try { on = Core.TestOnlineDetailed(4, out detail); } catch { }
                string ip = "";
                try { ip = Core.OutboundIP("223.5.5.5"); } catch { }
                string mode = "";
                try { mode = Core.ModeCn(Core.LoadCfg().Mode); } catch { }
                SetTrayState(on);
                string modePart = mode.Length > 0 ? (" · " + mode) : "";
                SetStatus(on ? ("已联网" + modePart) : "未联网 · 需要认证", on ? Theme.Ok : Theme.Err);
                SetStatusDetail("探针: " + detail + (ip.Length > 0 ? "；出口 IP: " + ip : ""));
            });
        }

        // ------------------------------------------------ 周期复检
        System.Windows.Forms.Timer trayTimer;

        /// <summary>
        /// 检查周期只在"留在托盘后台跑"的时候才有意义。
        /// 静默退出是开机认证一次就走, 没有周期这回事。所以这里是 0 就不启动。
        /// </summary>
        void StartTrayTimer()
        {
            try
            {
                var c = Core.LoadCfg();
                int mins = c.IntervalMinutes;
                if (mins <= 0)
                {
                    if (trayTimer != null) { trayTimer.Stop(); trayTimer.Dispose(); trayTimer = null; }
                    return;
                }
                // 周期没变就别重建: OnHandleCreated 和 SetVisibleCore 都会调到这里,
                // 重建一次就多刷一行"已开启周期复检", 日志里看着像起了两个定时器。
                if (trayTimer != null && trayTimer.Interval == mins * 60000) return;

                if (trayTimer != null) { trayTimer.Stop(); trayTimer.Dispose(); trayTimer = null; }
                trayTicks = 0;
                trayTimer = new System.Windows.Forms.Timer();
                trayTimer.Interval = mins * 60000;
                trayTimer.Tick += (s, e) =>
                {
                    if (busy) return;
                    trayTicks++;
                    // 以前这里是无条件 DoAuthAsync(true): 每 5 分钟就往门户 POST 一次,
                    // 日志里全是"此IP已在线请勿重复认证"。现在:
                    //   - 平时只做一次"还通不通"的自检, 通就什么都不做(不发 POST、不打扰网络);
                    //   - 每 6 轮(默认半小时)强制认证一次当兜底 —— 门户会话偶尔会"看着还在"地失效,
                    //     而本地探测在强制门户上可能被骗过去(劫持页也能回 200)。
                    bool force = (trayTicks % 6) == 0;
                    AppendLog(force ? ("按周期(" + mins + " 分钟)强制复检一次(兜底)")
                                    : ("按周期(" + mins + " 分钟)检查网络"));
                    DoAuthAsync(force);
                    // 周期复检顺带看热点: 任何原因被关掉都自动恢复(见 EnsureHotspotOn)
                    EnsureHotspotOn("周期");
                };
                trayTimer.Start();
                AppendLog("已开启周期复检: 每 " + mins + " 分钟一次(有网就跳过, 每 6 轮强制一次)");
                Core.Log("已开启周期复检: 每 " + mins + " 分钟一次(有网就跳过, 每 6 轮强制一次)");   // AppendLog 只进界面, 文件里也要留一条
            }
            catch { }
        }

        /// <summary>脚本输出算不算"热点开起来了"(开机那条命令行也要用, 所以是 public static)。</summary>
        public static bool HotspotLooksOn(string so)
        {
            if (string.IsNullOrEmpty(so)) return false;
            return so.IndexOf("已开启热点", StringComparison.Ordinal) >= 0
                || so.IndexOf("已经是开启状态", StringComparison.Ordinal) >= 0;
        }

        /// <summary>
        /// 开机那次开热点失败后的补试(60 秒一次, 最多 8 次 = 覆盖开机后 1~8 分钟)。
        /// 为什么要补: 开机那一刻 WinRT 的"连接配置"列表经常还是空的(或者 GetInternetConnectionProfile
        /// 直接报 Access is denied), 那时候谁都开不起来; 等系统的网络管家起来就好了。
        /// 不放在热点脚本里干等, 是因为 Core.RunHotspot 有 60 秒子进程超时, 等太久会被砍掉。
        /// </summary>
        const int hotspotMaxTries = 8;   // 8 次 × 60 秒 = 覆盖开机后 1~8 分钟

        /// <summary>补试开热点一次(定时器与网络恢复事件共用), 成功则停掉补试定时器。</summary>
        void TryStartHotspotOnce(string why)
        {
            if (hotspotRetryLeft <= 0) return;
            hotspotRetryLeft--;
            int nth = hotspotMaxTries - hotspotRetryLeft;
            try { if (!Core.LoadCfg().AutoHotspot) { if (hotspotRetryTimer != null) hotspotRetryTimer.Stop(); return; } } catch { }
            AppendLog(why + "补试开启移动热点(第 " + nth + "/" + hotspotMaxTries + " 次)");
            Task.Run(() =>
            {
                string r = "";
                try { r = Core.RunHotspot("on"); }
                catch (Exception ex) { r = "热点操作失败: " + ex.Message; }
                string one = r.Replace("\r\n", " | ").Replace("\n", " | ");
                bool ok2 = HotspotLooksOn(r);
                try { Core.Log("补试开热点(" + nth + "/" + hotspotMaxTries + "): " + one, ok2 ? "INFO" : "WARN"); } catch { }
                if (ok2)
                {
                    try { BeginInvoke(new Action(() => { try { if (hotspotRetryTimer != null) hotspotRetryTimer.Stop(); } catch { } })); }
                    catch { }
                }
            });
        }

        void StartHotspotRetry()
        {
            try
            {
                if (hotspotRetryTimer != null) { hotspotRetryTimer.Stop(); hotspotRetryTimer.Dispose(); }
                hotspotRetryLeft = hotspotMaxTries;
                hotspotRetryTimer = new System.Windows.Forms.Timer();
                hotspotRetryTimer.Interval = 60000;
                hotspotRetryTimer.Tick += (s, e) =>
                {
                    if (hotspotRetryLeft <= 0) { hotspotRetryTimer.Stop(); return; }
                    TryStartHotspotOnce("定时");
                };
                hotspotRetryTimer.Start();
                Core.Log("开热点补试已排上: 每 60 秒一次, 最多 " + hotspotMaxTries + " 次(网络恢复时也会立刻补试)");
            }
            catch { }
        }

        // ------------------------------------------------ 热点守护
        // 开机开一次热点 + 开机后 8 分钟补试, 覆盖不了「合盖睡眠」这种场景:
        // 睡眠会把热点关掉, 醒来时补试窗口早过了, 热点就再也不会开。
        // 所以在周期复检和睡眠唤醒复检时顺带看一眼: 被关了就自动重开。
        DateTime lastHotspotGuard = DateTime.MinValue;
        const int hotspotGuardCooldownSec = 60;   // 唤醒瞬间网络/电源/周期事件连着来, 节流别每次都起 powershell

        void EnsureHotspotOn(string why)
        {
            // 没勾「自动开热点」就别擅自开 —— 尊重用户设置
            try { if (!Core.LoadCfg().AutoHotspot) return; } catch { return; }
            // 开机补试还在跑时交给补试逻辑, 别两边一起开
            if (hotspotRetryLeft > 0 && hotspotRetryTimer != null && hotspotRetryTimer.Enabled) return;
            var now = DateTime.Now;
            if ((now - lastHotspotGuard).TotalSeconds < hotspotGuardCooldownSec) return;
            lastHotspotGuard = now;

            Task.Run(() =>
            {
                try
                {
                    string ssid, pass, band, state, failure;
                    int clients;
                    if (!Core.GetHotspotInfo(out ssid, out pass, out band, out state, out clients, out failure))
                    {
                        Core.Log(why + "热点守护: 读不到热点状态(" + failure + "), 跳过", "WARN");
                        return;
                    }
                    if (string.Equals(state, "On", StringComparison.OrdinalIgnoreCase))
                    {
                        Core.Log(why + "热点守护: 热点已开, 无需操作");
                        return;
                    }
                    // 热点被关了 → 自动重开
                    string r;
                    try { r = Core.RunHotspot("on"); }
                    catch (Exception ex) { r = "开热点异常: " + ex.Message; }
                    bool ok = HotspotLooksOn(r);
                    string one = r.Replace("\r\n", " | ").Replace("\n", " | ");
                    Core.Log(why + "热点守护: 热点被关, 自动重开 → " + (ok ? "成功" : "失败") + ": " + one,
                             ok ? "INFO" : "WARN");
                }
                catch (Exception ex)
                {
                    try { Core.Log(why + "热点守护异常: " + ex.Message, "WARN"); } catch { }
                }
            });
        }

        // ------------------------------------------------ 睡眠/断网恢复后立刻复检
        // 合盖=睡眠。醒来后门户会话已经作废, 但网卡自始至终是 up 的, 所以
        // NetworkChange 不一定会报; 而"开机自动认证"一辈子只在开机那一刻做过一次。
        // 以前醒来发现没网, 只能手动点「立即认证」。现在:
        //   1) 订阅系统电源事件, 一从睡眠/休眠恢复就立刻复检;
        //   2) 顺带订阅网络可用事件, 网线拔了再插上也算;
        //   3) 托盘周期定时器不动, 继续当兜底。
        bool powerHooked = false;
        DateTime lastWakeCheck = DateTime.MinValue;

        /// <summary>恢复后复检。10 秒防抖: 唤醒瞬间网卡会连着报好几次事件。</summary>
        void WakeCheck(string why)
        {
            try
            {
                if (busy) return;
                var c = Core.LoadCfg();
                if (!WantTray(c.BootMode)) return;   // 静默退出模式没有常驻进程, 轮不到这里
                var now = DateTime.Now;
                if ((now - lastWakeCheck).TotalSeconds < 10) return;
                lastWakeCheck = now;
                Core.Log(why + " → 立即复检");
                DoAuthAsync(true);
                // 睡眠会把热点关掉; 唤醒时顺手把热点也恢复(见 EnsureHotspotOn)
                EnsureHotspotOn(why);
            }
            catch { }
        }

        void HookPowerEvents()
        {
            if (powerHooked) return;
            powerHooked = true;
            try
            {
                Microsoft.Win32.SystemEvents.PowerModeChanged += (s, e) =>
                {
                    if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
                    // 事件在 SystemEvents 自己的线程上, 得回到 UI 线程(DoAuthAsync 要碰控件)
                    try { BeginInvoke(new Action(() => WakeCheck("检测到从睡眠/休眠恢复"))); } catch { }
                };
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (s, e) =>
                {
                    if (!e.IsAvailable) return;
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            WakeCheck("网络重新可用");
                            // 网络刚恢复时, 若开机那次热点没开成, 立刻补试一次(比等 60 秒定时器及时)。
                            // AddressChanged 会更早, 这里用 Availability 已足够覆盖"网线插回/WiFi 连上"。
                            if (hotspotRetryLeft > 0 && hotspotRetryTimer != null && hotspotRetryTimer.Enabled)
                                TryStartHotspotOnce("网络恢复");
                        }));
                    }
                    catch { }
                };
                Core.Log("已挂上睡眠恢复复检(醒来立刻认证)");
            }
            catch (Exception ex) { Core.Log("挂睡眠恢复复检失败: " + ex.Message, "WARN"); }
        }

        // ------------------------------------------------ 检查周期可用性
        /// <summary>静默退出没有周期检查, 把这一项直接禁掉。</summary>
        void UpdateIntervalEnabled()
        {
            bool trayMode = (SelectedBootMode() == "tray");
            if (numInterval != null)
            {
                numInterval.Enabled = trayMode;
                if (!trayMode) numInterval.Value = 0;
            }
            if (lblHint != null)
                lblHint.Text = trayMode
                    ? "分钟 · 0不复检"
                    : "分钟 · 不适用";
        }

        // ------------------------------------------------ 更多菜单 / 热点状态
        ContextMenuStrip BuildMoreMenu()
        {
            var m = new ContextMenuStrip();
            StyleMenu(m);
            m.Items.Add("打开配置目录", null, (s, e) => { try { Process.Start("explorer.exe", "\"" + Core.Dir + "\""); } catch { } });
            m.Items.Add("复制日志", null, (s, e) => DoCopyLog());
            m.Items.Add("清空日志", null, (s, e) => DoClearLog());
            m.Items.Add("导出日志", null, (s, e) => DoExportLog());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("修复热点（需要管理员）", null, (s, e) => DoRepairHotspot());
            m.Items.Add("换目录安装…", null, (s, e) => DoInstallTo());
            m.Items.Add("卸载…", null, (s, e) => DoUninstall());
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("检查更新", null, (s, e) => TrayCheckUpdate());
            m.Items.Add("关于", null, (s, e) => ShowAbout());
            return m;
        }

        void ShowMoreMenu()
        {
            if (moreMenu == null || btnMore == null) return;
            moreMenu.Show(btnMore, new Point(0, btnMore.Height + Theme.Px(4)));
        }

        void StyleMenu(ContextMenuStrip m)
        {
            if (m == null) return;
            m.ShowImageMargin = false;
            m.ShowCheckMargin = false;
            m.Renderer = new Win11MenuRenderer();
            m.BackColor = Theme.CardSolid;
            m.ForeColor = Theme.Ink;
            m.Font = Fonts.UI;
            m.Padding = new Padding(0, 4, 0, 4);
            foreach (ToolStripItem it in m.Items)
            {
                it.ForeColor = Theme.Ink;
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null) mi.Padding = new Padding(6, 3, 6, 3);
            }
        }

        void RestyleMoreMenu()
        {
            StyleMenu(moreMenu);
            StyleMenu(trayMenu);
            if (moreMenu != null) moreMenu.Invalidate();
            if (trayMenu != null) trayMenu.Invalidate();
        }

        /// <summary>更新热点卡片标题旁的状态胶囊: On/Off/空(未知)。</summary>
        void SetHotspotState(string state)
        {
            if (lblHotspotState == null) return;
            if (InvokeRequired) { try { BeginInvoke(new Action(() => SetHotspotState(state))); } catch { } return; }
            string s = (state ?? "").Trim();
            lastHotspotState = s;
            if (s.Equals("On", StringComparison.OrdinalIgnoreCase) || s.Equals("已开启", StringComparison.Ordinal))
                lblHotspotState.SetBadge("已开启", BadgeKind.Ok);
            else if (s.Equals("Off", StringComparison.OrdinalIgnoreCase) || s.Equals("已关闭", StringComparison.Ordinal))
                lblHotspotState.SetBadge("已关闭", BadgeKind.Neutral);
            else
                lblHotspotState.SetBadge("状态未知", BadgeKind.Neutral);
        }

        void BuildTray()
        {
            try
            {
                tray = new NotifyIcon();
                tray.Icon = AppIcon.Get(AppIcon.Red);   // 还没探测, 先按"未连上"显示红色
                tray.Text = "校园网自动认证 · 未连上";
                tray.Visible = true;

                trayMenu = new ContextMenuStrip();
                var menu = trayMenu;
                StyleMenu(menu);
                menu.Items.Add("显示窗口", null, (s, e) => RestoreWindow());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("立即认证", null, (s, e) => { RestoreWindow(); DoAuthAsync(false); });
                menu.Items.Add("检测状态", null, (s, e) => { RestoreWindow(); DoProbeAsync(); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("开热点", null, (s, e) => DoHotspot("on"));
                menu.Items.Add("关热点", null, (s, e) => DoHotspot("off"));
                menu.Items.Add("热点状态", null, (s, e) => { RestoreWindow(); DoHotspot("status"); });
                menu.Items.Add(new ToolStripSeparator());
                // 这一组是给「留在托盘监测」的同学的：他们根本不打开主界面，
                // 而复制日志/打开目录/检查更新原来只在主界面里 —— 对他们等于不存在。
                menu.Items.Add("复制日志", null, (s, e) => DoCopyLog());
                menu.Items.Add("打开配置目录", null, (s, e) =>
                {
                    try { Process.Start("explorer.exe", "\"" + Core.Dir + "\""); } catch { }
                });
                menu.Items.Add("检查更新", null, (s, e) => TrayCheckUpdate());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("退出", null, (s, e) => ExitApp());
                tray.ContextMenuStrip = menu;
                tray.DoubleClick += (s, e) => RestoreWindow();
            }
            catch { }
        }

        void RestoreWindow()
        {
            try
            {
                Show();
                WindowState = FormWindowState.Normal;
                Activate();
                BringToFront();
            }
            catch { }
        }

        void ExitApp()
        {
            reallyExit = true;
            try { if (tray != null) tray.Visible = false; } catch { }
            Application.Exit();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (StartHidden)
            {
                StartHidden = false;
                if (!IsHandleCreated) CreateHandle();
                base.SetVisibleCore(false);   // 建好句柄但不显示, 托盘图标才有得用
                // 开机认证成功才会走到这里: 起周期复检, 再告诉用户一声
                AppendLog("认证成功, 已收束到托盘");
                RefreshTrayStateAsync();
                StartTrayTimer();
                try
                {
                    if (tray != null)
                        tray.ShowBalloonTip(2500, "校园网自动认证",
                            "开机认证成功，已收束到托盘后台运行。\n右键托盘图标可操作，选「退出」才真正关闭。",
                            ToolTipIcon.Info);
                }
                catch { }
                return;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 点右上角 X 干什么, 跟着「认证成功后」那个下拉走:
            //   留在托盘监测   -> 最小化到托盘, 后台继续跑(老行为)
            //   自动退出程序   -> 直接退出 —— 这个模式下检查周期本来就是灰的, 没有后台可言
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                if (WantTray(SelectedBootMode()))
                {
                    e.Cancel = true;
                    Hide();
                    if (!trayTipShown && tray != null)
                    {
                        trayTipShown = true;
                        try
                        {
                            tray.ShowBalloonTip(2500, "校园网自动认证",
                                "已最小化到托盘，后台自动认证继续运行。\n右键托盘图标可操作，选「退出」才真正关闭。",
                                ToolTipIcon.Info);
                        }
                        catch { }
                    }
                    return;
                }
                reallyExit = true;
                try { if (tray != null) tray.Visible = false; } catch { }
            }
            base.OnFormClosing(e);
        }

        Button MkBtn(string text, int x, int y, int w)
        {
            return new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(Theme.Px(w), Theme.Px(32)),
                FlatStyle = FlatStyle.System,
                Font = FontUI
            };
        }

        void LoadToUi()
        {
            var c = Core.LoadCfg();
            txtUser.Text = c.UserId;
            txtPass.Text = c.Password;
            numInterval.Value = Math.Max(0, Math.Min(1440, c.IntervalMinutes));
            numLogKeep.Value = Math.Max(0, Math.Min(720, c.LogKeepHours));
            chkAutoHotspot.Checked = c.AutoHotspot;
            chkAutostart.Checked = Core.AutostartEnabled();

            // 「不自动弹校园网登录页」= 想让探测关掉。
            // 以系统实际状态为准(注册表里可能已经被别的地方改过), 配置只是记个意愿。
            chkQuietPortal.Checked = !Core.ProbeEnabled();

            cboMode.SelectedIndex = ModeIndex(c.Mode);
            ApplyMode(cboMode.SelectedIndex);   // 有线/自动 时把 WiFi 名称收起来
            cboBand.SelectedIndex = BandIndex(c.HotspotBand);
            cboTheme.SelectedIndex = ThemeIndex(c.Theme);
            cboBoot.SelectedIndex = BootIndex(c.BootMode);
            UpdateIntervalEnabled();
            txtHotspotSsid.Text = curHotspotSsid;
            txtHotspotPass.Text = curHotspotPass;
            cboSsid.Text = c.WifiSsid == null ? "" : c.WifiSsid;
        }

        /// <summary>界面频段值(auto/2.4/5) 和系统值(Auto/TwoPointFourGigahertz/FiveGigahertz) 是否不同。</summary>
        static bool BandDiffers(string cfgBand, string sysBand)
        {
            string want = string.IsNullOrEmpty(cfgBand) ? "auto" : cfgBand.Trim().ToLowerInvariant();
            string have = (sysBand ?? "").Trim().ToLowerInvariant();
            if (want == "2.4" || want == "2.4g") return have != "twopointfourgigahertz";
            if (want == "5" || want == "5g") return have != "fivegigahertz";
            return (have.Length > 0 && have != "auto");   // 界面选的是"自动"
        }

        /// <summary>系统频段值 -> 下拉索引(0=自动,1=2.4G,2=5G); 认不出返回 -1。</summary>
        static int BandIndexOfSystem(string sysBand)
        {
            string s = (sysBand ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0 || s == "auto") return 0;
            if (s == "twopointfourgigahertz") return 1;
            if (s == "fivegigahertz") return 2;
            return -1;
        }

        static int BandIndex(string band)
        {
            if (band == "2.4" || band == "2.4g") return 1;
            if (band == "5" || band == "5g") return 2;
            return 0;
        }

        string SelectedMode()
        {
            // 0=自动 1=仅有线 2=仅无线; "自动" 真的会存进配置,
            // 认证时由 Core.ConcreteMode 按"哪块网卡有 IPv4"当场决定。
            if (modeIdx == 1) return "wired";
            if (modeIdx == 2) return "wifi";
            return "auto";
        }

        string SelectedBand()
        {
            if (cboBand.SelectedIndex == 1) return "2.4";
            if (cboBand.SelectedIndex == 2) return "5";
            return "auto";
        }

        /// <summary>
        /// 把日志区里看得见的内容整段放进剪贴板。
        /// 只复制界面上的那份（和文件里是同一批行），不额外读盘，
        /// 免得用户正在写日志时把文件锁住。
        /// </summary>
        void DoCopyLog()
        {
            try
            {
                string text = txtLog.Text == null ? "" : txtLog.Text.Trim();
                if (text.Length == 0) { SetStatus("日志是空的，没有可复制的内容", Theme.InkDim); return; }
                // WinForms 剪贴板对大段文本没有硬上限，但几十万字贴进聊天窗口也没人看，
                // 留最后 20 万字足够定位问题。
                const int cap = 200000;
                if (text.Length > cap) text = text.Substring(text.Length - cap);
                Clipboard.SetText(text);
                SetStatus("日志已复制到剪贴板", Theme.Ok);
            }
            catch (Exception) { SetStatus("复制失败：剪贴板被别的程序占用，再点一次", Theme.Err); }
        }

        /// <summary>
        /// 托盘菜单里的「检查更新」。
        /// 为什么不复用「关于」里那个：那个把结果写在自己的对话框标签上，
        /// 托盘入口没有那个对话框，得用主界面的状态栏 + 日志 + 一个结果提示说清楚。
        /// 查成功就 MarkUpdateChecked()，免得启动时的静默检查再做一遍无用功。
        /// </summary>
        void TrayCheckUpdate()
        {
            SetStatus("正在检查更新…", Theme.InkDim);
            AppendLog("手动检查更新…");
            Task.Run(() =>
            {
                bool ok = false, newer = false;
                string remote = "", url = Core.Update.ReleasesUrl, err = "";
                try
                {
                    var info = Core.Update.Check();
                    ok = info.Ok; newer = info.HasNewer;
                    remote = info.RemoteVersion; url = info.Url; err = info.Error;
                    if (ok) Core.MarkUpdateChecked();
                }
                catch (Exception ex) { err = ex.Message; }

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (newer)
                        {
                            SetStatus("发现新版 " + remote, Theme.Ok);
                            AppendLog("发现新版 " + remote + "（当前 " + Core.AppVersion + "）");
                            if (MessageBox.Show(this,
                                    "发现新版 " + remote + "，当前是 " + Core.AppVersion + "。\n\n是否打开下载页？",
                                    "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                            {
                                try { Process.Start(url); }
                                catch (Exception ex) { MessageBox.Show(this, "打不开浏览器: " + ex.Message, "检查更新"); }
                            }
                        }
                        else if (ok)
                        {
                            SetStatus("已是最新版 " + Core.AppVersion, Theme.Ok);
                            AppendLog("已是最新版: " + Core.AppVersion);
                            MessageBox.Show(this, "已是最新版（" + Core.AppVersion + "）。",
                                "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            SetStatus("检查更新失败", Theme.Warn);
                            AppendLog("检查更新失败: " + err);
                            MessageBox.Show(this,
                                "检查更新失败：" + err + "\n\n也可以自己到下载页看看：\n" + Core.Update.ReleasesUrl,
                                "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }));
                }
                catch { }
            });
        }

        void SetStatus(string text, Color color)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetStatus(text, color))); return; }
            lastStatusColor = color;
            lastStatusText = text == null ? "" : text;
            BadgeKind kind = BadgeKind.Neutral;
            if (color == Theme.Ok) kind = BadgeKind.Ok;
            else if (color == Theme.Err) kind = BadgeKind.Err;
            else if (color == Theme.Warn) kind = BadgeKind.Warn;
            if (lblStatus != null) lblStatus.SetBadge(lastStatusText, kind);
            if (tips != null)
                tips.SetToolTip(lblStatus, lastStatusText + (lastStatusDetail.Length > 0 ? "\r\n" + lastStatusDetail : ""));
        }

        void SetStatusDetail(string detail)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetStatusDetail(detail))); return; }
            lastStatusDetail = detail == null ? "" : detail;
            if (tips != null)
                tips.SetToolTip(lblStatus, lastStatusText + (lastStatusDetail.Length > 0 ? "\r\n" + lastStatusDetail : ""));
        }

        void ResetLogFilter()
        {
            logFilter = "";
            logLevelIdx = 0;
            if (txtLogSearch != null) txtLogSearch.Text = "";
            if (cboLogLevel != null) cboLogLevel.SelectedIndex = 0;
            RenderLog(true);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        const int EM_GETFIRSTVISIBLELINE = 0xCE;
        const int EM_GETLINECOUNT = 0xBA;
        const int EM_LINESCROLL = 0xB6;

        /// <summary>把 RichTextBox 的滚动位置同步到自绘滚动条。</summary>
        void SyncLogScroll()
        {
            try
            {
                if (txtLog == null || logScroll == null || !txtLog.IsHandleCreated) return;
                int total = (int)SendMessage(txtLog.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
                int lineH = Math.Max(1, txtLog.Font.Height);
                int visible = Math.Max(1, txtLog.ClientSize.Height / lineH);
                int first = (int)SendMessage(txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                logScroll.LargeChange = visible;
                logScroll.Maximum = Math.Max(0, total - visible);
                logScroll.Value = Math.Max(0, Math.Min(first, logScroll.Maximum));
                logScroll.Invalidate();
            }
            catch { }
        }

        /// <summary>拖动自绘滚动条时滚动 RichTextBox。</summary>
        void ScrollLogTo(int target)
        {
            try
            {
                if (txtLog == null || !txtLog.IsHandleCreated) return;
                int cur = (int)SendMessage(txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                int delta = target - cur;
                if (delta != 0) SendMessage(txtLog.Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(delta));
                SyncLogScroll();
            }
            catch { }
        }

        /// <summary>日志区内的滚轮: 光标停在日志正文或自绘滚动条上就滚动, 不要求控件有焦点。</summary>
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == 0x020A && txtLog != null && txtLog.IsHandleCreated)
            {
                try
                {
                    Point pt = Cursor.Position;
                    Rectangle logRect = txtLog.RectangleToScreen(txtLog.ClientRectangle);
                    Rectangle sbRect = Rectangle.Empty;
                    if (logScroll != null && logScroll.IsHandleCreated)
                        sbRect = logScroll.RectangleToScreen(logScroll.ClientRectangle);
                    if (logRect.Contains(pt) || (sbRect.Width > 0 && sbRect.Contains(pt)))
                    {
                        int delta = (short)((long)m.WParam.ToInt64() >> 16);
                        if (delta != 0)
                        {
                            ScrollLogBy(delta > 0 ? -3 : 3);
                            return true;
                        }
                    }
                }
                catch { }
            }
            return false;
        }

        void ScrollLogBy(int lines)
        {
            try
            {
                if (txtLog == null || !txtLog.IsHandleCreated) return;
                int total = (int)SendMessage(txtLog.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
                int lineH = Math.Max(1, txtLog.Font.Height);
                int visible = Math.Max(1, txtLog.ClientSize.Height / lineH);
                int max = Math.Max(0, total - visible);
                int first = (int)SendMessage(txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                int target = Math.Max(0, Math.Min(max, first + lines));
                if (target != first) ScrollLogTo(target);
            }
            catch { }
        }

        void AppendLog(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => AppendLog(line))); return; }
            allLogLines.Add(line);
            RenderLog();
            if (lblLogEmpty != null && lblLogEmpty.Visible) lblLogEmpty.Visible = false;
        }

        /// <summary>按筛选词与级别重画日志区: 命中行高亮, WARN/ERROR 按级别着色。</summary>
        void RenderLog(bool resetView = false)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => RenderLog(resetView))); return; }
            int oldFirst = 0;
            bool wasAtBottom = true;
            try
            {
                if (txtLog.IsHandleCreated)
                {
                    int total0 = (int)SendMessage(txtLog.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
                    int lineH0 = Math.Max(1, txtLog.Font.Height);
                    int vis0 = Math.Max(1, txtLog.ClientSize.Height / lineH0);
                    int first0 = (int)SendMessage(txtLog.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                    oldFirst = first0;
                    wasAtBottom = first0 >= Math.Max(0, total0 - vis0) - 1;
                }
                txtLog.SuspendLayout();
                txtLog.Clear();
                bool any = false;
                int shown = 0;
                foreach (string line in allLogLines)
                {
                    bool hit = logFilter.Length > 0
                        && line.IndexOf(logFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (logFilter.Length > 0 && !hit) continue;
                    if (logLevelIdx == 1 && line.IndexOf("[INFO]", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (logLevelIdx == 2
                        && line.IndexOf("[WARN]", StringComparison.OrdinalIgnoreCase) < 0
                        && line.IndexOf("[ERROR]", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (logLevelIdx == 3 && line.IndexOf("[ERROR]", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    any = true;
                    shown++;
                    txtLog.SelectionStart = txtLog.TextLength;
                    txtLog.SelectionLength = 0;
                    Color lineColor = Theme.Ink;
                    if (line.IndexOf("[ERROR]", StringComparison.OrdinalIgnoreCase) >= 0) lineColor = Theme.Err;
                    else if (line.IndexOf("[WARN]", StringComparison.OrdinalIgnoreCase) >= 0) lineColor = Theme.Warn;
                    txtLog.SelectionColor = hit ? Theme.Ok : lineColor;
                    txtLog.SelectedText = line + Environment.NewLine;
                }
                txtLog.SelectionColor = Theme.Ink;
                txtLog.ResumeLayout();
                if (lblLogEmpty != null)
                    lblLogEmpty.Text = (logFilter.Length > 0 || logLevelIdx > 0) && !any
                        ? "没有匹配的日志"
                        : "暂无记录，点「认证」开始";
                if (lblLogEmpty != null) lblLogEmpty.Visible = !any;
                if (lblLogCount != null)
                    lblLogCount.Text = (logFilter.Length > 0 || logLevelIdx > 0)
                        ? ("匹配 " + shown + " / " + allLogLines.Count + " 行")
                        : (allLogLines.Count + " 行");
                if (any)
                {
                    if (resetView) ScrollLogTo(0);
                    else if (wasAtBottom) { txtLog.SelectionStart = txtLog.TextLength; txtLog.ScrollToCaret(); }
                    else ScrollLogTo(oldFirst);
                }
                SyncLogScroll();
            }
            catch { }
        }

        /// <summary>「清空」按钮: 界面和磁盘上的日志文件一起清, 名实相符。</summary>
        void DoClearLog()
        {
            bool ok = Core.ClearLog();
            allLogLines.Clear();
            RenderLog();
            if (lblLogEmpty != null) lblLogEmpty.Visible = true;
            SetStatus(ok ? "日志已清空" : "界面已清空(日志文件被占用, 下次重启生效)", ok ? Theme.Ok : Theme.InkDim);
        }

        /// <summary>导出全部日志(不受筛选影响)到一个日志文件, 用记事本打开方便搜索/保存。</summary>
        void DoExportLog()
        {
            if (allLogLines.Count == 0) { SetStatus("日志是空的，没有可导出的内容", Theme.InkDim); return; }
            try
            {
                string path = Path.Combine(Core.Dir,
                    "SICAU-日志导出-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllLines(path, allLogLines, new UTF8Encoding(true));
                SetStatus("日志已导出: " + path, Theme.Ok);
                try { Process.Start("notepad.exe", "\"" + path + "\""); } catch { }
            }
            catch (Exception ex) { SetStatus("导出失败: " + ex.Message, Theme.Err); }
        }

        void SetBusy(bool b)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetBusy(b))); return; }
            busy = b;
            btnSave.Enabled = !b;
            btnAuth.Enabled = !b;
            btnProbe.Enabled = !b;
            btnHotOn.Enabled = !b;
            btnHotOff.Enabled = !b;
            btnHotStatus.Enabled = !b;
            Cursor = b ? Cursors.WaitCursor : Cursors.Default;
        }

        void DoSave()
        {
            var c = Core.LoadCfg();
            c.UserId = txtUser.Text.Trim();
            c.Password = txtPass.Text;
            c.IntervalMinutes = (int)numInterval.Value;
            c.LogKeepHours = (int)numLogKeep.Value;
            c.AutoHotspot = chkAutoHotspot.Checked;
            c.QuiethPortal = chkQuietPortal.Checked;
            c.Mode = SelectedMode();
            c.WifiSsid = cboSsid.Text.Trim();
            c.HotspotBand = SelectedBand();
            c.Theme = SelectedTheme();
            c.BootMode = SelectedBootMode();
            // 认证成功后就退出 = 只认证这一次, 没有周期这回事
            if (!WantTray(c.BootMode)) c.IntervalMinutes = 0;
            if (c.Mode == "wifi" && c.WifiSsid.Length == 0)
            {
                MessageBox.Show("选择了「仅无线」时，请填写要连接的 WiFi 名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (c.UserId.Length == 0) { MessageBox.Show("请填写学号", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (c.Password.Length == 0) { MessageBox.Show("请填写密码", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            try { Core.SaveCfg(c); }
            catch (Exception ex) { MessageBox.Show("保存失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            AppendLog("配置已保存: " + Core.ConfPath);
            if (c.LogKeepHours > 0)
            {
                int dropped = Core.PruneLog(c.LogKeepHours);
                AppendLog(dropped > 0
                    ? ("已清理日志: 删掉 " + dropped + " 行超过 " + c.LogKeepHours + " 小时的记录")
                    : ("日志已按「保留 " + c.LogKeepHours + " 小时」检查过，没有要删的"));
            }

            if (chkAutostart.Checked)
            {
                string msg;
                bool ok = Core.EnableAutostart(Core.ExePath(), c.AutoHotspot, out msg);
                AppendLog(ok ? ("开机自启动已启用（启动文件夹快捷方式）: " + msg) : ("自启设置失败: " + msg));
                SetStatus(ok ? "已保存，开机自动认证已启用" : "已保存，但自启设置失败", ok ? Theme.Ok : Theme.Err);
            }
            else
            {
                Core.DisableAutostart();
                AppendLog("开机自启动已关闭");
                SetStatus("已保存，未启用开机自启动", Theme.InkDim);
            }

            StartTrayTimer();   // 周期变了就重设定时器

            // 「不自动弹校园网登录页」: 这个开关改的是 Windows 的强制门户探测(在 HKLM 下),
            // 要有管理员权限。这里写不成不报错卡住, 而是告诉用户怎么以管理员身份再点一次。
            ApplyQuietPortal(chkQuietPortal.Checked, false);

            // 热点设置: 改热点会重启热点并把已连设备踢下线, 所以不能凭缓存值猜,
            // 而是在保存时现读系统当前配置, 逐项比对, 只有真的不同才写。
            // (之前写的 (c.HotspotBand != "auto") 不是"变了", 而是"只要不是自动就每次重设")
            string ns = txtHotspotSsid.Text.Trim();
            string np = txtHotspotPass.Text;
            bool nameProvided = (ns.Length > 0 && np.Length > 0);
            if (nameProvided && np.Length < 8)
            {
                MessageBox.Show("热点密码至少 8 位。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                nameProvided = false;
            }
            string wantBand = c.HotspotBand;
            Task.Run(() =>
            {
                string sysSsid, sysPass, sysBand, sysState, why;
                int sysClients;
                if (!Core.GetHotspotInfo(out sysSsid, out sysPass, out sysBand, out sysState, out sysClients, out why))
                {
                    AppendLog("读不到系统热点配置, 本次不改动热点(避免误重置)。原因: " + why);
                    AppendLog("（可以先点一下「热点状态」重试；还是不行就在点之前先等两秒——"
                              + "如果你刚在系统「设置」里改过热点的名称或密码，系统要一两秒才切换完）");
                    return;
                }
                AppendLog("系统当前热点: " + sysSsid + "   频段 " + sysBand);

                bool wantName = nameProvided && (ns != sysSsid || np != sysPass);
                bool wantBand2 = BandDiffers(wantBand, sysBand);

                if (!wantName && !wantBand2)
                {
                    AppendLog("热点设置与系统一致, 未改动");
                    return;
                }
                if (wantName)
                {
                    string m2 = "";
                    bool ok2 = Core.SetHotspotConfig(ns, np, out m2);
                    if (ok2)
                    {
                        curHotspotSsid = ns;
                        curHotspotPass = np;
                        AppendLog("热点名称/密码已更新");
                    }
                    else
                    {
                        AppendLog("热点名称/密码更新失败: " + m2.Replace("\r\n", " | ").Replace("\n", " | "));
                    }
                }
                if (wantBand2)
                {
                    string o3 = Core.RunHotspot("band -Band " + wantBand);
                    foreach (var ln in o3.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        AppendLog(ln);
                }
            });
        }

        // ------------------------------------------------ 修复热点
        /// <summary>
        /// 给从没设置过热点的机器编一组默认名称/密码。
        ///
        /// 密码字符集去掉了 l、i、o、0、1 这类看着像的字符 ——
        /// 这串是要用户拿手机一个字母一个字母手输的, 认错一个字母就连不上。
        /// 名称带 SICAU- 前缀, 4 位取自密码前四位, 便于在手机上认出来是哪台电脑。
        /// </summary>
        static void MakeHotspotDefaults(out string name, out string pass)
        {
            const string alpha = "abcdefghjkmnpqrstuvwxyz23456789";
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            var sb = new StringBuilder();
            for (int i = 0; i < 10; i++) sb.Append(alpha[rnd.Next(alpha.Length)]);
            pass = sb.ToString();
            name = "SICAU-" + pass.Substring(0, 4);
        }

        /// <summary>后台读出当前热点的名称/密码, 填进输入框。</summary>
        void LoadHotspotInfoAsync()
        {
            Task.Run(() =>
            {
                string ssid, pass, band, state, why;
                int clients;
                bool ok = Core.GetHotspotInfo(out ssid, out pass, out band, out state, out clients, out why);
                SetHotspotState("");
                if (!ok)
                {
                    AppendLog("读不到热点配置。原因: " + why);
                    // 读不到有两种情况: 这台机器从来没设置过热点(新装机常见), 或者读失败了。
                    // 两栏都空着时按"没有热点"处理, 直接帮他填一组能用的默认值 ——
                    // 否则用户点「开热点」只会收到一句系统报错, 还得自己去系统设置里翻。
                    if (txtHotspotSsid.Text.Trim().Length == 0 && txtHotspotPass.Text.Length == 0)
                    {
                        string dn, dp;
                        MakeHotspotDefaults(out dn, out dp);
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                txtHotspotSsid.Text = dn;
                                txtHotspotPass.Text = dp;
                            }));
                        }
                        catch { }
                        AppendLog("这台机器还没设置过热点，已自动填好名称 " + dn + " 和密码（密码不写日志，界面里可见）");
                        AppendLog("（点「保存」就写进系统生效；不需要热点可以把这两栏清空）");
                    }
                    AppendLog("（点「热点状态」可以重试一次；如果你刚在系统「设置」里改过热点名称或密码，"
                              + "等一两秒再点——系统要一点时间切换）");
                    return;
                }
                curHotspotSsid = ssid;
                curHotspotPass = pass;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        txtHotspotSsid.Text = ssid;
                        txtHotspotPass.Text = pass;
                        // 频段下拉也按系统实际值回填: 否则界面显示的和系统不一致,
                        // 一保存就会把系统频段"纠正"回去, 用户会以为被重置了
                        int bi = BandIndexOfSystem(band);
                        if (bi >= 0) cboBand.SelectedIndex = bi;
                        SetHotspotState(state);
                    }));
                }
                catch { }
            });
        }

        /// <summary>
        /// 应用「不自动弹校园网登录页」这个开关。
        ///
        /// 它改的是 Windows 的强制门户探测(注册表 HKLM 下的 EnableActiveProbing):
        ///   勾上 → 关掉探测, 系统不再自动给你开登录页;
        ///   取消 → 恢复系统默认。
        /// **没管理员权限是改不了的**, 这时不硬来, 而是问要不要以管理员身份重开一次。
        /// </summary>
        void ApplyQuietPortal(bool wantQuiet, bool startup)
        {
            bool want = !wantQuiet;                 // 想把探测关掉 = 不希望探测开着
            bool now = Core.ProbeEnabled();
            if (now == want)
            {
                if (!startup) AppendLog(Core.ProbeInfo());
                return;                              // 已经是想要的状态, 不动
            }

            string msg;
            bool ok = Core.SetProbe(want, out msg);
            if (ok)
            {
                AppendLog("强制门户探测: " + msg + "（断开重连一次 WiFi 或重启后完全生效）");
                SetStatus(wantQuiet ? "已关掉自动弹登录页" : "已恢复系统默认探测", Theme.Ok);
                return;
            }

            AppendLog("强制门户探测开关没改成: " + msg);
            if (!startup)
            {
                var r = MessageBox.Show(
                    "这个开关要改 Windows 的系统设置，需要管理员权限。\n\n" +
                    "要以管理员身份重新打开本程序吗？\n" +
                    "（重新打开后再点一次「保存」就生效）",
                    "需要管理员权限", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes) RelaunchAsAdmin();
            }
            else
            {
                SetStatus("开关需要管理员权限，点「保存」可以重开一次", Theme.Err);
            }
        }

        /// <summary>以管理员身份重开并带参数跑一次(如 --hotspot=repair)。</summary>
        bool RelaunchAsAdminWithArgs(string args)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Core.ExePath(), args)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = Core.CurrentExeDir()
                };
                System.Diagnostics.Process.Start(psi);
                ExitApp();
                return true;
            }
            catch { return false; }
        }

        /// <summary>以管理员身份重新启动本程序（会弹 UAC）。</summary>
        void RelaunchAsAdmin()
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Core.ExePath())
                {
                    UseShellExecute = true,
                    Verb = "runas",                  // 关键: 触发 UAC 提权
                    WorkingDirectory = Core.CurrentExeDir()
                };
                System.Diagnostics.Process.Start(psi);
                ExitApp();                            // 新进程起来了, 这个就退出
            }
            catch (Exception ex)
            {
                // 用户在 UAC 上点了"否", 会走到这里
                AppendLog("没有提权: " + ex.Message);
                MessageBox.Show("没有以管理员身份打开，这个开关就没法改。\n" +
                                "想改的话：右键程序图标 →「以管理员身份运行」，再点「保存」。",
                                "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        void DoRepairHotspot()
        {
            if (busy) return;
            string band = SelectedBand();
            // 修复热点核心是重启 ICS 服务、改它的启动类型, 这两样都要管理员权限。
            // 没权限就别白跑一遍: 直接问要不要提权重开, 弹 UAC 后自动执行修复。
            if (!Core.IsAdministrator())
            {
                var ask = MessageBox.Show(
                    "修复热点要重启「Internet 连接共享」服务，需要管理员权限。\n\n" +
                    "要以管理员身份重开并自动修复吗？（会弹 UAC 窗口）",
                    "需要管理员权限", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (ask == DialogResult.Yes)
                {
                    string arg = "--hotspot=repair -Band " + band;
                    if (!RelaunchAsAdminWithArgs(arg))
                        MessageBox.Show("没能提权。可以右键程序图标 →「以管理员身份运行」，再点「修复热点」。",
                            "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }
            SetBusy(true);
            SetStatus("正在修复热点…", Theme.InkDim);
            Task.Run(() =>
            {
                try
                {
                    string r = Core.RunHotspot("repair -Band " + band);
                    foreach (var ln in r.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        AppendLog(ln);
                    SetStatus("热点已重置", Theme.Ok);
                }
                catch (Exception ex)
                {
                    AppendLog("修复热点失败: " + ex.Message);
                    SetStatus("修复热点失败：需要管理员权限", Theme.Err);
                }
                finally { SetBusy(false); }
            });
        }

        void DoProbeAsync()
        {
            if (busy) return;
            SetBusy(true);
            SetStatus("正在检测…", Theme.InkDim);
            Task.Run(() =>
            {
                try
                {
                    bool on = Core.TestOnline();
                    AppendLog(on ? "检测结果: 已联网" : "检测结果: 未联网(需要认证)");
                    SetStatus(on ? "已联网" : "未联网，需要认证", on ? Theme.Ok : Theme.Err);
                    SetTrayState(on);
                }
                catch (Exception ex) { AppendLog("检测失败: " + ex.Message); SetStatus("检测失败：点「复制」把日志发出来", Theme.Err); }
                finally { SetBusy(false); }
            });
        }

        void DoAuthAsync(bool force)
        {
            if (busy) return;
            var c = Core.LoadCfg();
            c.UserId = txtUser.Text.Trim();
            c.Password = txtPass.Text;
            if (c.UserId.Length == 0 || c.Password.Length == 0)
            {
                SetStatus("请填写学号与密码", Theme.Warn);
                SetStatusDetail("学号和密码都不能为空，填好后再点「认证」");
                if (c.UserId.Length == 0) txtUser.Inner.Focus(); else txtPass.Inner.Focus();
                return;
            }
            SetBusy(true);
            SetStatus("正在认证…", Theme.InkDim);
            Task.Run(() =>
            {
                try
                {
                    AppendLog("--------------------------------------------------");
                    var o = Core.DoAuth(c, force);
                    if (o.Ok && o.AlreadyOnline) SetStatus("已联网，无需认证", Theme.Ok);
                    else if (o.Ok) SetStatus("认证成功", Theme.Ok);
                    else
                    {
                        SetStatus(o.Message, Theme.Err);
                        string adv = Core.Advice(o.Message);
                        if (adv.Length > 0) AppendLog("建议：" + adv);
                    }
                    SetTrayState(o.Ok);

                    // 选了「认证成功后自动退出程序」的: 手动点「立即认证」成功也一样收尾退出,
                    // 不留后台(这个模式下检查周期本来就是灰的)。留 0.9 秒让用户看见结果。
                    if (o.Ok && !WantTray(SelectedBootMode()))
                    {
                        AppendLog("按「认证成功后自动退出程序」收尾: 稍后自动关闭");
                        Task.Delay(900).ContinueWith(t2 =>
                        {
                            try { BeginInvoke(new Action(ExitApp)); } catch { }
                        });
                    }
                }
                catch (Exception ex) { AppendLog("认证异常: " + ex.Message); SetStatus("认证异常：点「认证」重试一次", Theme.Err); }
                finally { SetBusy(false); }
            });
        }

        void DoHotspot(string action)
        {
            if (busy) return;
            SetBusy(true);
            SetStatus("正在操作热点…", Theme.InkDim);
            Task.Run(() =>
            {
                try
                {
                    // 开热点前先做 ICS 前置自检: 「连得上但没网」十有八九是 ICS 服务没跑/没自启。
                    // 提前把这条报出来, 用户就不必等手机连上再一头雾水。
                    if (action == "on")
                    {
                        bool adm, need;
                        string svc;
                        if (Core.CheckHotspotIcs(out adm, out svc, out need))
                        {
                            AppendLog("热点前置自检: " + (adm ? "有管理员权限" : "无管理员权限")
                                      + "; ICS 服务: " + svc);
                            if (need)
                                AppendLog("注意: ICS(网络共享)服务没就绪或没设自启 —— 设备可能连上热点却没网。点「修复热点」可一键处理(会弹 UAC)。");
                        }
                    }
                    string r = Core.RunHotspot(action);
                    foreach (var ln in r.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        AppendLog(ln);

                    // 「热点状态」不只是读配置: 再补两条诊断, 直接回答"为什么连上却没网"。
                    // 这两项都是只读检查, 放在后台线程跑, 不卡界面。
                    if (action == "status")
                    {
                        bool adm, need;
                        string svc;
                        if (Core.CheckHotspotIcs(out adm, out svc, out need))
                            AppendLog("共享服务(ICS): " + svc
                                      + (need ? "  ← 未就绪/没设自启，设备连上热点也会没网，点「修复热点」一键处理" : "  (正常)"));
                        string detail;
                        bool online = Core.TestOnlineDetailed(4, out detail);
                        AppendLog("外网连通性: " + (online
                                  ? "正常（探针 " + detail + "）"
                                  : "不通 —— 若手机已连上热点，问题多半出在 ICS 共享或上游网络"));
                    }

                    if (action == "on") { SetStatus("热点已开启", Theme.Ok); SetHotspotState("On"); }
                    else if (action == "off") { SetStatus("热点已关闭", Theme.InkDim); SetHotspotState("Off"); }
                    else
                    {
                        SetStatus("热点状态已读取", Theme.InkDim);
                        string hsSsid, hsPass, hsBand, hsState, hsWhy; int hsClients;
                        if (Core.GetHotspotInfo(out hsSsid, out hsPass, out hsBand, out hsState, out hsClients, out hsWhy))
                            SetHotspotState(hsState);
                    }
                }
                catch (Exception ex) { AppendLog("热点操作失败: " + ex.Message); SetStatus("热点操作失败：确认手机热点已打开", Theme.Err); }
                finally { SetBusy(false); }
            });
        }

        // ------------------------------------------------ 安装到其他目录
        void DoInstallTo()
        {
            string oldInstalled = Core.GetInstalledDir();
            string curDir = Core.CurrentExeDir();

            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择安装目录（程序会被复制到这里，并创建开始菜单/桌面快捷方式）";
                dlg.ShowNewFolderButton = true;
                try
                {
                    string def = Core.DefaultInstallDir();
                    dlg.SelectedPath = Directory.Exists(def) ? def : Path.GetDirectoryName(def);
                }
                catch { }

                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string target = dlg.SelectedPath;
                if (string.Equals(target.TrimEnd('\\'), curDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("这个目录就是程序当前所在的目录，不用再安装一次。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                if (MessageBox.Show(
                        "将把程序安装到：\n" + target + "\n\n" +
                        "会同时创建开始菜单和桌面快捷方式，\n" +
                        "之后可以在「设置 → 应用」里卸载。\n\n" +
                        "是否继续？",
                        "安装确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                bool wantTask = chkAutostart.Checked || Core.AutostartEnabled();
                var r = Core.InstallTo(target, true, wantTask);
                if (!r.Ok)
                {
                    MessageBox.Show("安装失败：" + r.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                AppendLog("已安装到: " + r.Target);
                if (wantTask) AppendLog("开机自启动任务已指向新位置");
                SetStatus("安装完成", Theme.Ok);

                // 清理旧的安装目录
                if (!string.IsNullOrEmpty(oldInstalled)
                    && !string.Equals(oldInstalled.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    if (MessageBox.Show(
                            "检测到旧安装目录：\n" + oldInstalled + "\n\n是否删除？",
                            "清理旧目录", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        try { Directory.Delete(oldInstalled, true); AppendLog("已删除旧目录: " + oldInstalled); }
                        catch { AppendLog("旧目录正被占用，稍后可手动删除: " + oldInstalled); }
                    }
                }

                if (MessageBox.Show(
                        "安装完成。\n\n是否立即从新位置启动，并删除当前位置的程序文件？",
                        "安装完成", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    try { Process.Start(r.Target); } catch { }
                    Core.ScheduleSelfDelete(Core.CurrentExe(), null);
                    Application.Exit();
                }
            }
        }

        // ------------------------------------------------ 卸载
        void DoUninstall()
        {
            bool installed = Core.IsInstalled();

            if (MessageBox.Show(
                    "确定要卸载「校园网自动认证」吗？\n\n" +
                    "将删除：\n" +
                    "  · 开机自启动任务\n" +
                    "  · 开始菜单 / 桌面快捷方式\n" +
                    (installed ? "  · 程序文件\n" : "") +
                    "\n是否继续？",
                    "卸载 校园网自动认证", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            var keep = MessageBox.Show(
                "是否同时删除配置和运行日志？\n\n" +
                "是 = 一起删除（下次装回来要重新输学号密码）\n" +
                "否 = 保留在 " + Core.Dir,
                "配置如何处理", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            string msg = Core.Uninstall(keep == DialogResult.Yes, true);
            AppendLog(msg);
            MessageBox.Show("卸载完成。\n\n" + msg, "校园网自动认证", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Application.Exit();
        }

        // ------------------------------------------------ 关于
        /// <summary>
        /// 关于对话框。左边放作者头像, 右边是版本/环境/原理。
        /// 头像是编译时嵌进 EXE 的资源(build\avatar.png, 由 生成头像资源.ps1 生成),
        /// 不依赖任何外部文件 —— 程序只有一个 EXE 这个约定不能破。
        /// </summary>
        void ShowAbout()
        {
            string where = Core.IsInstalled() ? ("已安装到: " + Core.CurrentExeDir()) : ("便携运行: " + Core.CurrentExeDir());
            string text =
                "校园网自动认证  v" + Core.AppVersion + "\n" +
                "四川农业大学 " + Sicau.Site.PortalHost + "\n\n" +
                "作者: " + Core.AuthorName + "\n" +
                "邮箱: " + Core.AuthorMail + "\n" +
                "项目主页: https://github.com/" + Core.Update.RepoOwner + "/" + Core.Update.RepoName + "\n\n" +
                where + "\n" +
                "配置目录: " + Core.Dir + "\n" +
                "开机自启: " + (Core.AutostartEnabled() ? "已启用" : "未启用") + "\n\n" +
                "原理: 未认证时网关会 302 跳到 portal.do?wlanuserip=...&wlanacname=...&nasip=...，\n" +
                "页面里的隐藏表单明文 POST 到 /webauth.do 即完成认证。\n" +
                "因校园网 IPv6 不通，程序强制走 IPv4。";

            using (var f = new Form())
            {
                f.Text = "关于 校园网自动认证";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.BackColor = Theme.CardSolid;
                f.Font = Fonts.UI;
                f.AutoScaleMode = AutoScaleMode.Dpi;

                // 先用文字量出内容尺寸, 别让路径那种长内容把标签挤成一条竖条
                Size bodySize = TextRenderer.MeasureText(text, Fonts.UI, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

                var pic = new PictureBox
                {
                    Size = new Size(Theme.Px(96), Theme.Px(96)),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Theme.CardSolid,
                    Image = LoadAvatarImage(),
                    Location = new Point(22, 26)
                };
                // 头像下面写名字, 像名片一样
                var name = new Label
                {
                    Text = Core.AuthorName,
                    AutoSize = true,
                    Font = Fonts.UIBold,
                    ForeColor = Theme.Ink,
                    BackColor = Theme.CardSolid,
                    Location = new Point(22, 22 + 96 + 10)
                };

                var body = new Label
                {
                    Text = text,
                    AutoSize = true,
                    MaximumSize = new Size(bodySize.Width + 8, 0),
                    Font = Fonts.UI,
                    ForeColor = Theme.Ink,
                    BackColor = Theme.CardSolid,
                    Location = new Point(142, 24)
                };

                var ok = new Win11Button
                {
                    Text = "好",
                    Primary = true,
                    MinimumSize = new Size(Theme.Px(90), Theme.Px(32)),
                    DialogResult = DialogResult.OK
                };
                ok.Click += (s, e) => f.Close();

                // 检查更新: 只有用户点这个按钮才会去碰网络(不轮询、不静默下载)
                var btnUpd = new Win11Button { Text = "检查更新", MinimumSize = new Size(Theme.Px(96), Theme.Px(32)) };
                var lblUpd = new Label
                {
                    Text = "",
                    AutoSize = true,
                    Font = Fonts.UI,
                    ForeColor = Theme.InkDim,
                    BackColor = Theme.CardSolid,
                    MaximumSize = new Size(Theme.Px(320), 0)
                };
                bool gotNewer = false;

                f.Controls.Add(pic);
                f.Controls.Add(name);
                f.Controls.Add(body);
                f.Controls.Add(ok);
                f.Controls.Add(btnUpd);
                f.Controls.Add(lblUpd);
                f.AcceptButton = ok;

                // 尺寸按内容算: 左边头像列固定 142, 右边文字按量出来的宽度
                int wantW = 142 + bodySize.Width + 30;
                int wantH = Math.Max(24 + bodySize.Height, 22 + 96 + 10 + name.PreferredHeight) + 64 + 46;
                f.ClientSize = new Size(Math.Max(wantW, 380), Math.Max(wantH, 260));
                ok.Location = new Point(f.ClientSize.Width - ok.Width - 20, f.ClientSize.Height - ok.Height - 18);
                btnUpd.Location = new Point(ok.Left - btnUpd.Width - 8, ok.Top + (ok.Height - btnUpd.Height) / 2);
                lblUpd.MaximumSize = new Size(Math.Max(200, btnUpd.Left - 22 - 8), 0);
                lblUpd.Location = new Point(22, Math.Max(body.Bottom + 12, ok.Top - lblUpd.PreferredHeight));

                btnUpd.Click += (s, e) =>
                {
                    // 已经查到新版: 这个按钮第二下就是"打开下载页"
                    if (gotNewer)
                    {
                        try { Process.Start(Core.Update.ReleasesUrl); }
                        catch (Exception ex) { MessageBox.Show(this, "打不开浏览器: " + ex.Message, "检查更新"); }
                        return;
                    }
                    btnUpd.Enabled = false;
                    lblUpd.ForeColor = Theme.InkDim;
                    lblUpd.Text = "正在检查 GitHub Releases…";
                    var th = new System.Threading.Thread(() =>
                    {
                        var info = Core.Update.Check();
                        if (info.Ok) Core.MarkUpdateChecked();   // 手动查过就记一笔, 免得启动时又自动查一次
                        try
                        {
                            if (f.IsDisposed) return;
                            f.BeginInvoke(new Action(() =>
                            {
                                if (f.IsDisposed) return;
                                if (!info.Ok)
                                {
                                    lblUpd.ForeColor = Theme.Err;
                                    lblUpd.Text = "检查失败: " + info.Error;
                                }
                                else if (info.HasNewer)
                                {
                                    gotNewer = true;
                                    lblUpd.ForeColor = Theme.Accent;
                                    // 显示程序版本(用户能对照文件名), 发布包 tag 只在两者不同时才附一句
                                    string rv = info.RemoteVersion.TrimStart('v', 'V');
                                    string tail = info.LatestTag != "" && info.LatestTag.TrimStart('v', 'V') != rv
                                        ? "（发布包 " + info.LatestTag + "）" : "";
                                    lblUpd.Text = "有新版本 v" + rv + tail
                                        + "，当前 v" + Core.AppVersion + "，点「打开下载页」去下";
                                    btnUpd.Text = "打开下载页";
                                }
                                else
                                {
                                    lblUpd.ForeColor = Theme.Ok;
                                    lblUpd.Text = "已是最新版本 v" + Core.AppVersion;
                                }
                                btnUpd.Enabled = true;
                            }));
                        }
                        catch { }
                    });
                    th.IsBackground = true;
                    th.Start();
                };

                f.ShowDialog(this);
            }
        }

        /// <summary>把嵌在 EXE 里的 avatar.png 读成 Image; 读不到就返回 null(对话框照样能开)。</summary>
        Image LoadAvatarImage()
        {
            try
            {
                byte[] b = Core.LoadEmbeddedBytes(Core.AvatarResource);
                if (b == null || b.Length == 0) return null;
                var ms = new MemoryStream(b);
                return Image.FromStream(ms);     // ms 不能 Dispose: GDI+ 要用它
            }
            catch { return null; }
        }
    }

    /// <summary>首次运行向导: 自动检测环境 + 引导填账号。排版同样用 AutoSize, 不会挤。</summary>
    public class FirstRunForm : Form
    {
        InputBox txtU, txtP;
        Label lblDetect;
        CardPanel cardInfo, cardDetect;
        TableLayoutPanel root;
        FlowLayoutPanel pnlBtns;

        public FirstRunForm()
        {
            Text = "首次使用设置";
            Icon = AppIcon.Get(AppIcon.Green);
            AutoScaleMode = AutoScaleMode.None;
            Font = Fonts.UI;
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            root = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 5,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                Padding = Theme.Pad(26, 22, 26, 20),
                BackColor = Theme.Bg
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < 5; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ---- 标题 ----
            // 原来是一个 Panel 里用 Location 手摆 (0,0) 和 (3,40)：那个 40 是写死的设备像素，
            // 150% 缩放下 Fonts.Title 本身就有 60px 高，两行字直接叠在一起。
            // 改成两行的 TableLayoutPanel：行高由内容决定，缩放到哪一档都不重叠。
            var head = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Bg,
                Margin = Theme.Pad(0, 0, 0, 16)
            };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var t = new Label { Text = "欢迎使用 校园网自动认证", Font = Fonts.Title, ForeColor = Theme.Ink, BackColor = Theme.Bg, AutoSize = true, Margin = Theme.Pad(0, 0, 0, 3) };
            var s = new Label
            {
                Text = "填好学号和密码，点「开始使用」即可。\n之后每次开机都会自动认证，不用再手动登录。",
                ForeColor = Theme.InkDim,
                BackColor = Theme.Bg,
                AutoSize = true,
                Margin = new Padding(0)
            };
            head.Controls.Add(t, 0, 0);
            head.Controls.Add(s, 0, 1);
            root.Controls.Add(head, 0, 0);

            // ---- 账号卡片 ----
            cardInfo = new CardPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Theme.Pad(14, 10, 14, 4),
                Margin = Theme.Pad(0, 0, 0, 6)
            };
            var g = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.CardSolid,
                Margin = new Padding(0)
            };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < 2; i++) g.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            txtU = new InputBox(300);
            txtP = new InputBox(300);
            txtP.Inner.UseSystemPasswordChar = true;

            var l1 = new Label { Text = "学号", AutoSize = true, Anchor = AnchorStyles.Left, Font = Fonts.UI, ForeColor = Theme.Ink, BackColor = Theme.CardSolid, Margin = Theme.Pad(0, 0, 16, 10) };
            var l2 = new Label { Text = "密码", AutoSize = true, Anchor = AnchorStyles.Left, Font = Fonts.UI, ForeColor = Theme.Ink, BackColor = Theme.CardSolid, Margin = Theme.Pad(0, 0, 16, 10) };
            g.Controls.Add(l1, 0, 0);
            g.Controls.Add(txtU, 1, 0);
            g.Controls.Add(l2, 0, 1);
            g.Controls.Add(txtP, 1, 1);
            cardInfo.Controls.Add(g);
            root.Controls.Add(cardInfo, 0, 1);

            // ---- 环境检测卡片 ----
            cardDetect = new CardPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Theme.Pad(20, 14, 20, 14),
                Margin = Theme.Pad(0, 0, 0, 16)
            };
            var dt = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.CardSolid, Margin = new Padding(0) };
            dt.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var dtTitle = new Label { Text = "环境检测", Font = Fonts.UIBold, ForeColor = Theme.Ink, BackColor = Theme.CardSolid, AutoSize = true, Margin = Theme.Pad(0, 0, 0, 6) };
            lblDetect = new Label { Text = "正在检测…", ForeColor = Theme.InkDim, BackColor = Theme.CardSolid, AutoSize = true, MaximumSize = new Size(Theme.Px(560), 0), Margin = new Padding(0) };
            dt.Controls.Add(dtTitle, 0, 0);
            dt.Controls.Add(lblDetect, 0, 1);
            cardDetect.Controls.Add(dt);
            root.Controls.Add(cardDetect, 0, 2);

            // ---- 按钮 ----
            var btnOk = new Win11Button { Text = "开始使用", Primary = true, MinimumSize = new Size(Theme.Px(140), Theme.Px(32)) };
            var btnLater = new Win11Button { Text = "稍后手动设置", MinimumSize = new Size(Theme.Px(140), Theme.Px(32)) };
            btnOk.Click += (a, b) => OkClick();
            btnLater.Click += (a, b) => { DialogResult = DialogResult.Cancel; Close(); };
            pnlBtns = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                BackColor = Theme.Bg,
                Margin = new Padding(0)
            };
            pnlBtns.Controls.Add(btnOk);
            pnlBtns.Controls.Add(btnLater);
            root.Controls.Add(pnlBtns, 0, 3);

            Controls.Add(root);
            Shown += (a, b) =>
            {
                Dwm.RoundCorners(Handle);
                Dwm.SetTitleBarDark(Handle, Theme.Dark);
                Task.Run(() => Detect());
            };
        }

        void Detect()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                bool hasWifi = Core.HasWifiAdapter();
                string wired = Core.InterfaceIPv4(false);
                string wifi = Core.InterfaceIPv4(true);
                string curWifi = Core.CurrentWifiSsid();
                bool online = Core.TestOnline();

                sb.AppendLine("无线网卡 ： " + (hasWifi ? "已检测到，可用热点功能" : "未检测到，热点功能不可用（认证不受影响）"));
                // InterfaceIPv4 找不到网卡时返回的是 null, 直接 .Length 会空引用 -> 向导里显示"检测失败"
                if (curWifi.Length > 0)
                    sb.AppendLine("无线连接 ： " + curWifi + (string.IsNullOrEmpty(wifi) ? "" : "   (" + wifi + ")"));
                else
                    sb.AppendLine("无线连接 ： " + (string.IsNullOrEmpty(wifi) ? "未连接" : wifi));
                sb.AppendLine("有线连接 ： " + (string.IsNullOrEmpty(wired) ? "未连接" : wired));
                sb.AppendLine("网络状态 ： " + (online ? "已联通（当前无需认证）" : "未认证 / 不通（属于正常）"));
            }
            catch (Exception ex) { sb.AppendLine("检测失败: " + ex.Message); }

            string text = sb.ToString().TrimEnd();
            try { BeginInvoke(new Action(() => { lblDetect.Text = text; })); } catch { }
        }

        void OkClick()
        {
            string u = txtU.Text.Trim();
            string p = txtP.Text;
            if (u.Length == 0) { MessageBox.Show("请填写学号", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); txtU.Inner.Focus(); return; }
            if (p.Length == 0) { MessageBox.Show("请填写密码", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); txtP.Inner.Focus(); return; }

            var c = Core.LoadCfg();
            c.UserId = u;
            c.Password = p;
            try { Core.SaveCfg(c); }
            catch (Exception ex) { MessageBox.Show("保存失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

            string msg;
            Core.EnableAutostart(Core.ExePath(), c.AutoHotspot, out msg);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
