using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Sicau
{
    public class Cfg
    {
        public string UserId = "";
        public string Password = "";
        public string PortalHost = Site.PortalHost;   // 域名的唯一来源: Site.cs
        // 这两个值随接入交换机变化, 不能写死。认证时优先用网关跳转里的真实值,
        // 并自动缓存到 portal-cache.conf; 这里留空表示"没有兜底值, 完全靠网关跳转"。
        public string WlanAcName = "";
        public string NasIp = "";
        public bool ForceIPv4 = true;
        public int IntervalMinutes = 5;
        public bool AutoHotspot = false;
        public string Mode = "auto";   // 老配置里的 auto 表示"没选过"; 用之前一律过 Core.ConcreteMode()
        public string WifiSsid = "";
        public string HotspotBand = "auto";
        public string Theme = "auto";
        /// <summary>silent = 开机静默认证后直接退出; confirm = 认证后弹窗询问</summary>
        public string BootMode = "silent";
        /// <summary>日志保留多少小时, 超时的行自动删; 0 = 不自动删。</summary>
        public int LogKeepHours = 24;
        /// <summary>
        /// 关掉 Windows 的「强制门户探测」。
        ///
        /// 为什么需要它: 连上没有互联网的 WiFi(校园网就是这样)时, Windows 会去探测
        /// www.msftconnecttest.com, 网关把请求劫持到登录页 → 系统认为"这网要登录" →
        /// 自动给你开浏览器/弹窗。这个开关关掉探测(NCSI 的 EnableActiveProbing=0)后就不会再弹。
        ///
        /// 这个值是**全局**的(对所有 WiFi 生效), 而且写在 HKLM 下, **要管理员权限**才能改。
        /// </summary>
        public bool QuiethPortal = false;
    }

    public class HttpResult
    {
        public int Status;
        public string Location = "";
        public string Body = "";
        public string FinalUri = "";
    }

    public static class Core
    {
        public const string AppName = "SICAU-AutoLogin";
        /// <summary>版本号：只在「关于」和卸载列表里显示用。改版时同时改 build-win.ps1 的 $VER。</summary>
        public const string AppVersion = "3.0.1";

        // ---- 作者标识（用户要求在程序里带上自己的标识）----
        /// <summary>作者网名。</summary>
        public const string AuthorName = "极夜光";
        /// <summary>作者邮箱。</summary>
        public const string AuthorMail = "yeguang225@outlook.com";
        /// <summary>头像嵌在 EXE 里的资源名片段（图片本体是 build\avatar.png，由 生成头像资源.ps1 生成）。</summary>
        public const string AvatarResource = "avatar";
        public const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

        public static string Dir = "";
        public static string ConfPath = "";
        public static string LogPath = "";
        public static string TaskName = "SICAU-Campus-AutoLogin";

        public static void InitPaths()
        {
            // 配置和日志固定放在 %APPDATA%\SICAU-AutoLogin\
            // 这样无论程序装在哪个目录(包括 Program Files 这种只读目录)都能正常读写,
            // 卸载时也能干净地一并清理。
            Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
            try { Directory.CreateDirectory(Dir); } catch { }
            ConfPath = Path.Combine(Dir, "config.conf");
            LogPath = Path.Combine(Dir, "autologin.log");

            MigrateLegacyConfig();
        }

        /// <summary>老版本把配置放在 EXE 同目录, 这里自动搬一次过来。</summary>
        static void MigrateLegacyConfig()
        {
            try
            {
                string marker = Path.Combine(Dir, ".migrated");
                if (File.Exists(marker)) return;

                string exeDir = "";
                try { exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } catch { }
                if (!string.IsNullOrEmpty(exeDir))
                {
                    string legacy = Path.Combine(exeDir, "config.conf");
                    if (File.Exists(legacy) && !File.Exists(ConfPath)) File.Copy(legacy, ConfPath, false);

                    string legacyCache = Path.Combine(exeDir, "portal-cache.conf");
                    string newCache = Path.Combine(Dir, "portal-cache.conf");
                    if (File.Exists(legacyCache) && !File.Exists(newCache)) File.Copy(legacyCache, newCache, false);
                }
                File.WriteAllText(marker, "1");
            }
            catch { }
        }

        // ------------------------------------------------ 日志
        static readonly object logLock = new object();
        public static Action<string> OnLog;

        /// <summary>
        /// 实际在写的那个日志文件。正常就是 %APPDATA% 里那份;
        /// 写不进去(目录被清掉/权限被改/安全软件拦)时退到 TEMP 或程序目录, 并把退到哪儿记下来。
        /// 为什么要有这个: 2026-10-06 排查事故时发现, 原来 Log 把写失败的异常全吞了 ——
        /// 日志写不进去的时候程序从外面看就是"什么都没干", 一点线索都没有。
        /// </summary>
        public static string LogPathInUse = "";
        static bool logFallbackWarned = false;

        public static string CurrentLogPath()
        {
            return string.IsNullOrEmpty(LogPathInUse) ? LogPath : LogPathInUse;
        }

        /// <summary>主日志写不了时的备选位置, 按顺序试。</summary>
        static string[] LogFallbacks()
        {
            var list = new List<string>();
            try { list.Add(Path.Combine(Path.GetTempPath(), AppName + ".log")); } catch { }
            try
            {
                string d = CurrentExeDir();
                if (!string.IsNullOrEmpty(d)) list.Add(Path.Combine(d, AppName + ".log"));
            }
            catch { }
            return list.ToArray();
        }

        /// <summary>往指定文件追加一行; 成功 true。任何异常都只是 false, 不往外抛。</summary>
        static bool TryAppendLog(string path, string line)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                lock (logLock)
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                    {
                        var all = File.ReadAllLines(path);
                        var tail = all.Skip(Math.Max(0, all.Length - 400));
                        File.WriteAllLines(path, tail, new UTF8Encoding(true));
                    }
                    File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(true));
                }
                return true;
            }
            catch { return false; }
        }

        public static void Log(string msg, string level = "INFO")
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + msg;
            if (OnLog != null) { try { OnLog(line); } catch { } }

            if (TryAppendLog(CurrentLogPath(), line)) { MaybePruneLog(); return; }

            // 主日志写不进去: 换个地方写, 并且把"换过了"这件事本身记下来
            foreach (var alt in LogFallbacks())
            {
                if (string.Equals(alt, CurrentLogPath(), StringComparison.OrdinalIgnoreCase)) continue;
                if (!TryAppendLog(alt, line)) continue;
                string was = CurrentLogPath();
                LogPathInUse = alt;
                if (!logFallbackWarned)
                {
                    logFallbackWarned = true;
                    TryAppendLog(alt, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                                      + " [WARN] 原日志位置写不进去(" + was + "), 已改用 " + alt);
                }
                return;
            }
            // 哪儿都写不进去: 至少让界面上的日志区(OnLog)能看到这行
        }

        /// <summary>日志保留小时数(0 = 不自动删)。LoadCfg/SaveCfg 会同步它。</summary>
        public static int LogKeepHours = 24;
        static DateTime lastPrune = DateTime.MinValue;

        /// <summary>按行首时间戳清掉过期日志。每小时最多真扫一次, 不然每写一行都要读整个文件。</summary>
        static void MaybePruneLog()
        {
            if (LogKeepHours <= 0) return;
            if ((DateTime.Now - lastPrune).TotalMinutes < 60) return;
            lastPrune = DateTime.Now;
            int dropped = PruneLog(LogKeepHours);
            if (dropped > 0) Log("日志清理: 删掉了 " + dropped + " 行超过 " + LogKeepHours + " 小时的记录");
        }

        /// <summary>清空当前日志文件(「清空日志」按钮用), 返回是否成功。</summary>
        public static bool ClearLog()
        {
            try
            {
                lock (logLock)
                {
                    File.WriteAllText(CurrentLogPath(), "", new UTF8Encoding(true));
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>真正清理, 返回删掉的行数。认不出时间戳的行一律保留(多行消息的续行别误删)。</summary>
        public static int PruneLog(int hours)
        {
            if (hours <= 0) return 0;
            try
            {
                if (!File.Exists(CurrentLogPath())) return 0;
                DateTime cut = DateTime.Now.AddHours(-hours);
                var keep = new List<string>();
                int dropped = 0;
                foreach (var raw in File.ReadAllLines(CurrentLogPath()))
                {
                    DateTime ts;
                    if (TryParseLogTime(raw, out ts) && ts < cut) { dropped++; continue; }
                    keep.Add(raw);
                }
                if (dropped == 0) return 0;
                lock (logLock) File.WriteAllLines(CurrentLogPath(), keep, new UTF8Encoding(true));
                return dropped;
            }
            catch { return 0; }
        }

        /// <summary>
        /// 开机认证前先等网卡拿到 IP: 没 IP 时门户页根本打不开, 直接去认证只会白失败一次。
        /// 每 300ms 看一次, 最多等 seconds 秒; 到点还没 IP 也返回 false(外面照样会试一次)。
        /// </summary>
        public static bool WaitForNetwork(int seconds)
        {
            // 事件驱动: 网卡地址一变(拿到 IP)就立刻醒来, 不再死等 300ms 轮询。
            // 但开机时"地址已就绪"这个事件可能在我们订阅之前就发生了, 所以仍保留
            // 短间隔兜底 —— WaitOne(250) 既是等待窗口也是兜底心跳, 两者取最快。
            if (HasAnyIp()) { Log("网卡已就绪(启动即通)"); return true; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using (var changed = new System.Threading.ManualResetEvent(false))
            {
                System.Net.NetworkInformation.NetworkAddressChangedEventHandler onAddr =
                    delegate(object sender, EventArgs e) { try { changed.Set(); } catch { } };
                System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += onAddr;
                try
                {
                    while (sw.Elapsed.TotalSeconds < seconds)
                    {
                        changed.WaitOne(250);
                        if (HasAnyIp())
                        {
                            Log("网卡已就绪, 等了 " + sw.ElapsedMilliseconds + " ms");
                            return true;
                        }
                        changed.Reset();
                    }
                }
                finally
                {
                    System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= onAddr;
                }
            }
            Log("等了 " + seconds + " 秒还没拿到网卡 IP, 直接试一次认证", "WARN");
            return false;
        }

        static bool HasAnyIp()
        {
            return !string.IsNullOrEmpty(InterfaceIPv4(false)) || !string.IsNullOrEmpty(InterfaceIPv4(true));
        }

        /// <summary>
        /// 这次失败是不是"网络/门户还没准备好"? 这种值得过几秒再试。
        /// 门户明确给了原因(密码错/停机/欠费…)的不重试, 重试也没用。
        /// </summary>
        public static bool LooksLikeNotReady(AuthOutcome o)
        {
            if (o == null) return true;                          // 抛异常了, 多半是网络还没好
            if (!string.IsNullOrEmpty(o.Reason)) return false;
            string m = o.Message ?? "";
            string[] soft = { "无法确定认证页地址", "打开认证页失败", "认证页返回",
                              "提交认证请求失败", "认证后仍未联网" };
            foreach (var s in soft)
                if (m.IndexOf(s, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static bool TryParseLogTime(string line, out DateTime ts)
        {
            ts = DateTime.MinValue;
            if (string.IsNullOrEmpty(line) || line.Length < 19) return false;
            return DateTime.TryParseExact(line.Substring(0, 19), "yyyy-MM-dd HH:mm:ss",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out ts);
        }

        // ------------------------------------------------ 配置

        /// <summary>
        /// 密码在磁盘上的存法: DPAPI(CurrentUser) 加密后 Base64, 前缀 <c>dpapi:</c>。
        ///
        /// 为什么用 DPAPI: Windows 自带、密钥由系统按当前用户托管, 自己不造密钥也不写死密钥;
        /// 别的用户/别的机器拷走配置文件也解不开。旧配置里的明文 <c>password=</c> 照样认,
        /// 读到以后 LoadCfg 会自动重新保存成加密形式(见下面的 needResave), 老用户不用重填。
        ///
        /// 注意: 解码失败**不外抛**, 统一返回空串 —— 上层当"没有密码, 请重新输入"处理,
        /// 千万别在这里把密文当明文用。
        /// </summary>
        public static class Pwd
        {
            const string Prefix = "dpapi:";

            /// <summary>固定附加熵: 让同一台机器上别的程序即使拿到密文也不容易直接解开。</summary>
            static byte[] Entropy { get { return Encoding.UTF8.GetBytes("SICAU-AutoLogin/pwd/v1"); } }

            /// <summary>加密; 空串直接返回空串(没密码就别写一行空密文)。失败也返回空串, 绝不退回明文。</summary>
            public static string Protect(string plain)
            {
                if (string.IsNullOrEmpty(plain)) return "";
                try
                {
                    byte[] raw = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
                    return Prefix + Convert.ToBase64String(raw);
                }
                catch { return ""; }
            }

            /// <summary>解密; 老配置(没有前缀)按明文原样返回, 便于平滑迁移。</summary>
            public static string Unprotect(string stored)
            {
                if (string.IsNullOrEmpty(stored)) return "";
                if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
                try
                {
                    byte[] raw = Convert.FromBase64String(stored.Substring(Prefix.Length));
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(raw, Entropy, DataProtectionScope.CurrentUser));
                }
                catch { return ""; }
            }

            /// <summary>这个值是不是"还没加密"的明文(空串不算)。</summary>
            public static bool IsLegacyPlain(string stored)
            {
                return !string.IsNullOrEmpty(stored) && !stored.StartsWith(Prefix, StringComparison.Ordinal);
            }
        }

        // ------------------------------------------------ 自动检查更新的节流
        /// <summary>
        /// 「上次成功检查更新」的时间戳，存在配置目录的一个小文件里。
        ///
        /// 为什么单独一个文件而不塞进 config.conf: config.conf 是用户也可能手改的
        /// 配置文件, 为了一个时间戳去动它的结构不值当。
        /// 为什么存 ticks 而不是日期字符串: 免掉区域设置与时区解析,
        /// 换台机器、换个系统语言都不会解析失败。
        /// </summary>
        public static string UpdateStampPath()
        {
            return Path.Combine(Dir, "update-check.txt");
        }

        public static DateTime LastUpdateCheckUtc()
        {
            try
            {
                string p = UpdateStampPath();
                if (!File.Exists(p)) return DateTime.MinValue;
                long ticks;
                if (long.TryParse(File.ReadAllText(p, Encoding.UTF8).Trim(), out ticks) && ticks > 0)
                    return new DateTime(ticks, DateTimeKind.Utc);
            }
            catch { }
            return DateTime.MinValue;
        }

        public static void MarkUpdateChecked()
        {
            try { File.WriteAllText(UpdateStampPath(), DateTime.UtcNow.Ticks.ToString(), new UTF8Encoding(false)); }
            catch { }
        }

        /// <summary>
        /// 该不该自动查一次: 从没成功查过, 或者上次成功查过已超过 age(默认 7 天)。
        /// 只认「成功」的那次: 网络不通不算查过 —— 否则校园网里失败一次,
        /// 这台机器往后七天都不会再试。
        /// </summary>
        public static bool UpdateCheckDue(TimeSpan? age = null)
        {
            DateTime last = LastUpdateCheckUtc();
            if (last == DateTime.MinValue) return true;
            return (DateTime.UtcNow - last) > (age ?? TimeSpan.FromDays(7));
        }

        // ------------------------------------------------ 检查更新(手动 + 每 7 天自动一次)
        /// <summary>
        /// 查 GitHub Releases 的最新版本。
        ///
        /// 手动: 用户点「检查更新」。
        /// 自动: 启动时若距上次成功检查超过 7 天, 在后台查一次(见 App.StartAutoUpdateCheck)——
        ///       **只在真的有新版时才说话**, 失败一律静默, 所以不会像后台轮询那样
        ///       在校园网里刷一屏失败日志。
        /// 所有失败都翻译成中文可读串放进 Error, 绝不外抛异常。
        /// </summary>
        public static class Update
        {
            public const string RepoOwner = "jiyeguang25";
            public const string RepoName = "SICAU-AutoLogin";
            /// <summary>给用户点的下载页(浏览器能直接打开, 不用 API)。</summary>
            public const string ReleasesUrl = "https://github.com/" + RepoOwner + "/" + RepoName + "/releases/latest";
            static string ApiUrl { get { return "https://api.github.com/repos/" + RepoOwner + "/" + RepoName + "/releases/latest"; } }

            public class Info
            {
                public bool Ok;           // 检查本身成功(不代表有新版本)
                public bool HasNewer;     // 远端程序版本比 AppVersion 新
                public string LatestTag = "";        // 发布包 tag(如 v2.0), 给人看
                public string RemoteVersion = "";    // 实际用来比的程序版本(如 1.9)
                public string Url = ReleasesUrl;
                public string Error = "";
            }

            public static Info Check(int timeoutSec = 8)
            {
                var info = new Info();
                HttpResult r;
                try
                {
                    // 和认证前一样的处理: 老 .NET 默认只谈 TLS 1.0, GitHub 早就不收了
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                }
                catch { }
                try
                {
                    // 不强行走 IPv4: GitHub 走 CDN, 让系统自己挑路; 校园网里通常反而要不了 IPv4
                    r = Fetch(ApiUrl, "GET", null, null, true, timeoutSec, false);
                }
                catch (Exception ex)
                {
                    info.Error = "连不上 GitHub: " + ex.Message;
                    return info;
                }
                if (r == null || r.Status != 200)
                {
                    int st = r == null ? 0 : r.Status;
                    if (st == 404) info.Error = "仓库或发布页不存在(HTTP 404), 可能还没发布过版本";
                    else if (st == 403) info.Error = "GitHub 限制了访问频率(HTTP 403), 过几分钟再试";
                    else if (st == 0) info.Error = "没有收到回应(可能不在能上外网的环境)";
                    else info.Error = "GitHub 返回 HTTP " + st;
                    return info;
                }
                var tag = Regex.Match(r.Body ?? "", "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                if (!tag.Success)
                {
                    info.Error = "GitHub 返回的内容里没找到版本号(格式变了?)";
                    return info;
                }
                info.LatestTag = tag.Groups[1].Value.Trim();
                var url = Regex.Match(r.Body, "\"html_url\"\\s*:\\s*\"([^\"]+)\"");
                if (url.Success) info.Url = url.Groups[1].Value;
                // 从附件名里取程序版本：老包是 SICAU-win-1.9.exe / SICAU-android-1.9.apk，
                // 从 v2.2 起发布包只有 Windows、附件是 SICAU-AutoLogin-v2.2.zip，所以两种都要认。
                // 都取不到（比如老版本没传附件）才退回 tag —— 那种情况下宁可比错也不要漏提示。
                var asset = Regex.Match(r.Body ?? "", "SICAU-(?:win|android)-(\\d+(?:\\.\\d+)*)\\.(?:exe|apk)");
                if (!asset.Success)
                    asset = Regex.Match(r.Body ?? "", "SICAU-AutoLogin-v(\\d+(?:\\.\\d+)*)\\.zip");
                info.RemoteVersion = asset.Success ? asset.Groups[1].Value : info.LatestTag.TrimStart('v', 'V');
                info.HasNewer = CompareVersion(info.RemoteVersion, AppVersion) > 0;
                info.Ok = true;
                return info;
            }

            static int[] NumParts(string v)
            {
                // -beta / -rc 这种预发布后缀不算"更新"(v2.0-beta1 不等于已经发了 2.0), 直接截掉再比数字段
                if (v != null)
                {
                    int dash = v.IndexOf('-');
                    if (dash > 0) v = v.Substring(0, dash);
                }
                var list = new List<int>();
                foreach (Match m in Regex.Matches(v ?? "", "\\d+"))
                {
                    int n;
                    if (int.TryParse(m.Value, out n)) list.Add(n);
                }
                return list.ToArray();
            }

            /// <summary>比版本号: a 比 b 新返回 1, 旧返回 -1, 相同返回 0。v 前缀、-beta 之类后缀都忽略。</summary>
            public static int CompareVersion(string a, string b)
            {
                int[] x = NumParts(a), y = NumParts(b);
                int n = Math.Max(x.Length, y.Length);
                for (int i = 0; i < n; i++)
                {
                    int p = i < x.Length ? x[i] : 0;
                    int q = i < y.Length ? y[i] : 0;
                    if (p != q) return p > q ? 1 : -1;
                }
                return 0;
            }
        }

        public static Cfg LoadCfg()
        {
            var c = new Cfg();
            if (!File.Exists(ConfPath)) return c;
            string pwdPlain = null;    // 老配置里的明文(只为平滑迁移, 读完立刻覆盖成加密)
            string pwdEnc = null;      // 新配置里的密文
            try
            {
                foreach (var raw in File.ReadAllLines(ConfPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    string k = line.Substring(0, i).Trim().ToLowerInvariant();
                    string v = line.Substring(i + 1);
                    switch (k)
                    {
                        case "userid": c.UserId = v.Trim(); break;
                        case "password": pwdPlain = v; break;
                        case "password_enc": pwdEnc = v.Trim(); break;
                        case "portalhost": if (v.Length > 0) c.PortalHost = v.Trim(); break;
                        case "wlanacname": c.WlanAcName = v.Trim(); break;
                        case "nasip": c.NasIp = v.Trim(); break;
                        case "forceipv4": c.ForceIPv4 = v.Trim() != "0"; break;
                        case "intervalminutes": int.TryParse(v.Trim(), out c.IntervalMinutes); break;
                        case "autohotspot": c.AutoHotspot = v.Trim() == "1"; break;
                        case "mode": c.Mode = v.Trim().ToLowerInvariant(); break;
                        case "wifissid": c.WifiSsid = v.Trim(); break;
                        case "hotspotband": c.HotspotBand = v.Trim(); break;
                        case "theme": c.Theme = v.Trim().ToLowerInvariant(); break;
                        case "bootmode": c.BootMode = v.Trim().ToLowerInvariant(); break;
                        case "logkeephours": int.TryParse(v.Trim(), out c.LogKeepHours); break;
                        case "portalquiet": c.QuiethPortal = v.Trim() == "1"; break;
                    }
                }
            }
            catch { }

            // 密码: 有密文就解密, 只有明文(老配置)就当明文用并立刻升级成加密形式重存。
            // 解不开(换了 Windows 账户/机器)则留空, 界面上会显示成没填, 用户重输一次即可。
            bool needResave = false;
            if (!string.IsNullOrEmpty(pwdEnc))
            {
                c.Password = Pwd.Unprotect(pwdEnc);
                if (c.Password.Length == 0 && Pwd.IsLegacyPlain(pwdPlain))
                {
                    c.Password = pwdPlain;   // 密文坏了但明文还在: 先把老密码救回来
                    needResave = true;
                }
            }
            else if (Pwd.IsLegacyPlain(pwdPlain))
            {
                c.Password = pwdPlain;
                needResave = true;
            }
            if (needResave)
            {
                try { SaveCfg(c); } catch { }   // 迁移失败不影响本次使用(密码已经在内存里)
            }

            LogKeepHours = c.LogKeepHours;   // Log() 是静态的, 自动清理由它按这个值判断
            return c;
        }

        public static void SaveCfg(Cfg c)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# SICAU-AutoLogin 配置");
            sb.AppendLine("# password 已用 Windows DPAPI(CurrentUser 作用域)加密, 只有本机本账户能解开;");
            sb.AppendLine("# 把这份配置拷到别的电脑或别的 Windows 账户会解不开, 重新输入一次密码即可(会自动重新加密)。");
            sb.AppendLine("userid=" + c.UserId);
            sb.AppendLine("password_enc=" + Pwd.Protect(c.Password));
            sb.AppendLine("portalhost=" + c.PortalHost);
            sb.AppendLine("wlanacname=" + c.WlanAcName);
            sb.AppendLine("nasip=" + c.NasIp);
            sb.AppendLine("forceipv4=" + (c.ForceIPv4 ? "1" : "0"));
            sb.AppendLine("intervalminutes=" + c.IntervalMinutes);
            sb.AppendLine("autohotspot=" + (c.AutoHotspot ? "1" : "0"));
            // 连接方式把「自动」原样存下来: 自动 = 每次认证时再看哪块网卡在线。
            // 要是这里落成具体的 wired/wifi, 下次换了连接方式(比如拔了网线)就得手动改一遍。
            sb.AppendLine("mode=" + (string.IsNullOrEmpty(c.Mode) ? "auto" : c.Mode.Trim().ToLowerInvariant()));
            sb.AppendLine("wifissid=" + (c.WifiSsid == null ? "" : c.WifiSsid));
            sb.AppendLine("hotspotband=" + (string.IsNullOrEmpty(c.HotspotBand) ? "auto" : c.HotspotBand));
            sb.AppendLine("theme=" + (string.IsNullOrEmpty(c.Theme) ? "auto" : c.Theme));
            sb.AppendLine("bootmode=" + (string.IsNullOrEmpty(c.BootMode) ? "silent" : c.BootMode));
            sb.AppendLine("logkeephours=" + c.LogKeepHours);
            sb.AppendLine("portalquiet=" + (c.QuiethPortal ? "1" : "0"));
            File.WriteAllText(ConfPath, sb.ToString(), new UTF8Encoding(true));
            LogKeepHours = c.LogKeepHours;
        }

        // ------------------------------------------------ HTTP (强制 IPv4)
        /// <summary>手动指定连接方式时固定使用的本地 IP (null = 交给系统路由决定)。</summary>
        public static string PreferredLocalIP = null;

        /// <summary>扫描附近可用的 WiFi 名称(用于界面上的下拉选择)。</summary>
        // ============================================================
        //  无线网络扫描
        //  netsh wlan show networks 在"已连接"状态下只返回缓存里的那一个网络,
        //  所以直接用 wlanapi 强制扫一次, 才能列出周围所有可见的 WiFi。
        // ============================================================
        [DllImport("wlanapi.dll")]
        static extern int WlanOpenHandle(uint ver, IntPtr res, out uint neg, out IntPtr h);
        [DllImport("wlanapi.dll")]
        static extern int WlanCloseHandle(IntPtr h, IntPtr res);
        [DllImport("wlanapi.dll")]
        static extern int WlanEnumInterfaces(IntPtr h, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")]
        static extern int WlanScan(IntPtr h, ref Guid guid, IntPtr ssid, IntPtr ie, IntPtr res);
        [DllImport("wlanapi.dll")]
        static extern int WlanGetAvailableNetworkList(IntPtr h, ref Guid guid, uint flags, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")]
        static extern void WlanFreeMemory(IntPtr p);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WlanIface
        {
            public Guid Guid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Desc;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WlanSsid
        {
            public int Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Data;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WlanAvail
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Profile;
            public WlanSsid Ssid;
            public int BssType;
            public int NumBssid;
            public int Connectable;
            public int Reason;
            public int NumPhy;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public int[] Phy;
            public int MorePhy;
            public int Quality;
            public int Secure;
            public int AuthAlg;
            public int Cipher;
            public int Flags;
            public int Reserved;
        }

        static List<Guid> WlanInterfaces(IntPtr h)
        {
            var r = new List<Guid>();
            IntPtr p;
            if (WlanEnumInterfaces(h, IntPtr.Zero, out p) != 0) return r;
            try
            {
                int n = Marshal.ReadInt32(p);
                int sz = Marshal.SizeOf(typeof(WlanIface));
                for (int i = 0; i < n; i++)
                {
                    var it = (WlanIface)Marshal.PtrToStructure((IntPtr)(p.ToInt64() + 8 + i * sz), typeof(WlanIface));
                    r.Add(it.Guid);
                }
            }
            finally { WlanFreeMemory(p); }
            return r;
        }

        /// <summary>列出周围可见的 WiFi, 按信号从强到弱; 当前连接的排最前。</summary>
        public static List<string> ScanWifiNetworks()
        {
            var best = new Dictionary<string, int>();   // SSID -> 最强信号
            IntPtr h = IntPtr.Zero;
            try
            {
                uint neg;
                if (WlanOpenHandle(2, IntPtr.Zero, out neg, out h) != 0) h = IntPtr.Zero;

                if (h != IntPtr.Zero)
                {
                    var ifs = WlanInterfaces(h);
                    foreach (var g in ifs) { var gg = g; WlanScan(h, ref gg, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
                    if (ifs.Count > 0) System.Threading.Thread.Sleep(3000);   // 等扫描结果回来

                    foreach (var g in ifs)
                    {
                        var gg = g;
                        IntPtr p;
                        if (WlanGetAvailableNetworkList(h, ref gg, 0, IntPtr.Zero, out p) != 0) continue;
                        try
                        {
                            int n = Marshal.ReadInt32(p);
                            int sz = Marshal.SizeOf(typeof(WlanAvail));
                            for (int i = 0; i < n; i++)
                            {
                                var a = (WlanAvail)Marshal.PtrToStructure((IntPtr)(p.ToInt64() + 8 + i * sz), typeof(WlanAvail));
                                if (a.Ssid.Length <= 0 || a.Ssid.Data == null) continue;
                                int len = Math.Min(a.Ssid.Length, a.Ssid.Data.Length);
                                string s = Encoding.UTF8.GetString(a.Ssid.Data, 0, len).Trim();
                                if (s.Length == 0) continue;
                                int old;
                                if (!best.TryGetValue(s, out old) || a.Quality > old) best[s] = a.Quality;
                            }
                        }
                        finally { WlanFreeMemory(p); }
                    }
                }
            }
            catch { }
            finally { if (h != IntPtr.Zero) { try { WlanCloseHandle(h, IntPtr.Zero); } catch { } } }

            var list = new List<string>(best.Keys);
            list.Sort(delegate (string x, string y) { return best[y].CompareTo(best[x]); });   // 信号强的在前

            // 退路: wlanapi 不可用时退回 netsh
            if (list.Count == 0)
            {
                try
                {
                    if (HasWifiAdapter())
                    {
                        string o = RunCmd("netsh.exe", "wlan show networks mode=bssid");
                        foreach (Match m in Regex.Matches(o, @"(?m)^\s*SSID\s+\d+\s*:\s*(.+)$"))
                        {
                            string s = m.Groups[1].Value.Trim();
                            if (s.Length > 0 && !list.Contains(s)) list.Add(s);
                        }
                    }
                }
                catch { }
            }

            string cur = CurrentWifiSsid();
            if (cur.Length > 0 && list.Contains(cur))
            {
                list.Remove(cur);
                list.Insert(0, cur);   // 当前连接的排最前
            }
            return list;
        }

        /// <summary>本机有没有真正的无线网卡(决定热点功能能不能用)。</summary>
        public static bool HasWifiAdapter()
        {
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211) continue;
                    string d = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
                    if (d.Contains("virtual") || d.Contains("wi-fi direct") || d.Contains("hosted network")) continue;
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>取出有线或无线网卡的 IPv4 地址, 会排除虚拟网卡。</summary>
        public static string InterfaceIPv4(bool wifi)
        {
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;

                    var t = ni.NetworkInterfaceType;
                    bool match = wifi
                        ? (t == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211)
                        : (t == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                           || t == System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet
                           || t == System.Net.NetworkInformation.NetworkInterfaceType.FastEthernetT
                           || t == System.Net.NetworkInformation.NetworkInterfaceType.FastEthernetFx);
                    if (!match) continue;

                    string desc = ((ni.Description ?? "") + " " + (ni.Name ?? "")).ToLowerInvariant();
                    if (desc.Contains("vmware") || desc.Contains("virtual") || desc.Contains("hyper-v")
                        || desc.Contains("loopback") || desc.Contains("bluetooth") || desc.Contains("tap-")
                        || desc.Contains("tunnel") || desc.Contains("wan miniport")) continue;

                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = ua.Address.ToString();
                        if (s.StartsWith("127.") || s.StartsWith("169.254.")) continue;
                        return s;
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>读取当前连接的 WiFi 名称。</summary>
        public static string CurrentWifiSsid()
        {
            try
            {
                string o = RunCmd("netsh.exe", "wlan show interfaces");
                var m = Regex.Match(o, @"(?m)^\s*SSID\s*:\s*(.+)$");
                return m.Success ? m.Groups[1].Value.Trim() : "";
            }
            catch { return ""; }
        }

        /// <summary>本机是否保存过该 WiFi 的配置文件(没保存过, netsh connect 必然失败)。</summary>
        public static bool WifiProfileExists(string ssid)
        {
            try
            {
                string o = RunCmd("netsh.exe", "wlan show profiles");
                return o.IndexOf(": " + ssid, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return true; }
        }

        /// <summary>没连到指定 WiFi 时自动连上去。</summary>
        public static bool EnsureWifiConnected(string ssid)
        {
            if (string.IsNullOrWhiteSpace(ssid)) return false;
            try
            {
                string cur = CurrentWifiSsid();
                if (string.Equals(cur, ssid, StringComparison.OrdinalIgnoreCase))
                {
                    Log("WiFi 已连接: " + ssid);
                    return true;
                }
                if (!WifiProfileExists(ssid))
                {
                    Log("本机没保存过 WiFi「" + ssid + "」, 请先在系统里手动连一次再试。", "WARN");
                    return false;
                }
                Log("正在连接 WiFi: " + ssid + "  (当前: " + (string.IsNullOrEmpty(cur) ? "未连接" : cur) + ")");
                RunCmd("netsh.exe", "wlan connect name=\"" + ssid + "\"");
                System.Threading.Thread.Sleep(5000);
                string now = CurrentWifiSsid();
                if (string.Equals(now, ssid, StringComparison.OrdinalIgnoreCase))
                {
                    Log("WiFi 连接成功: " + now);
                    return true;
                }
                Log("WiFi 连接失败, 当前: " + (string.IsNullOrEmpty(now) ? "未连接" : now), "WARN");
                return false;
            }
            catch (Exception ex)
            {
                Log("WiFi 连接异常: " + ex.Message, "WARN");
                return false;
            }
        }

        /// <summary>连接方式的中文名(日志和提示用)。</summary>
        public static string ModeCn(string mode)
        {
            if (string.Equals(mode, "wifi", StringComparison.OrdinalIgnoreCase)) return "仅无线";
            if (string.Equals(mode, "wired", StringComparison.OrdinalIgnoreCase)) return "仅有线";
            return "自动";
        }

        /// <summary>
        /// 把配置里的连接方式落成具体的「有线」或「无线」。
        /// 界面上是三选一(自动 / 仅有线 / 仅无线), 其中「自动」不是一个固定值:
        /// 它表示"等真要认证的时候再看哪块网卡在线", 所以每次认证都要过这个函数。
        /// 判断依据是哪块网卡拿到了 IPv4: 有有线 IP 就用有线(宿舍/机房普遍插网线),
        /// 没有才用无线; 两块都还没拿到 IP(刚开机 DHCP 没完成)时按有线。
        /// </summary>
        public static string ConcreteMode(string mode)
        {
            if (string.Equals(mode, "wired", StringComparison.OrdinalIgnoreCase)) return "wired";
            if (string.Equals(mode, "wifi", StringComparison.OrdinalIgnoreCase)) return "wifi";

            if (!string.IsNullOrEmpty(InterfaceIPv4(false))) return "wired";
            if (!string.IsNullOrEmpty(InterfaceIPv4(true))) return "wifi";
            return "wired";
        }

        /// <summary>按配置决定这次认证走哪块网卡。老配置里的 auto 先收敛成具体方式。</summary>
        public static void ApplyConnectionMode(Cfg c)
        {
            PreferredLocalIP = null;
            string raw = (c.Mode ?? "").Trim().ToLowerInvariant();
            string mode = ConcreteMode(raw);
            if (raw != "wired" && raw != "wifi")
                Log("连接方式: 配置里的「" + (raw.Length == 0 ? "空" : raw) + "」已取消, 本次按当前网卡用 "
                    + ModeCn(mode) + "; 主界面「连接方式」下拉框可改", "WARN");

            if (mode == "wifi")
            {
                if (!string.IsNullOrEmpty(c.WifiSsid)) EnsureWifiConnected(c.WifiSsid);
                string ip = InterfaceIPv4(true);
                if (!string.IsNullOrEmpty(ip)) { PreferredLocalIP = ip; Log("连接方式: 仅无线, 使用 " + ip); }
                else Log("连接方式: 仅无线, 但没找到可用的无线 IP, 回退自动选择", "WARN");
            }
            else
            {
                string ip = InterfaceIPv4(false);
                if (!string.IsNullOrEmpty(ip)) { PreferredLocalIP = ip; Log("连接方式: 仅有线, 使用 " + ip); }
                else Log("连接方式: 仅有线, 但没找到可用的有线 IP, 回退自动选择", "WARN");
            }
        }

        static IPAddress ResolveIPv4(string host)
        {
            IPAddress parsed;
            if (IPAddress.TryParse(host, out parsed))
                return parsed.AddressFamily == AddressFamily.InterNetwork ? parsed : null;
            try
            {
                foreach (var a in Dns.GetHostAddresses(host))
                    if (a.AddressFamily == AddressFamily.InterNetwork) return a;
            }
            catch { }
            return null;
        }

        public static HttpResult Fetch(string url, string method = "GET", string formBody = null,
                                       CookieContainer jar = null, bool follow = true, int timeoutSec = 10, bool forceV4 = true)
        {
            int hops = 0;
            string cur = url;
            string body = formBody;
            string m = method;
            string lastUri = url;

            while (true)
            {
                var uri = new Uri(cur);
                string targetUrl = cur;
                string hostHeader = null;

                if (forceV4)
                {
                    var ip = ResolveIPv4(uri.Host);
                    IPAddress parsedHost;
                    bool hostIsIpLiteral = IPAddress.TryParse(uri.Host, out parsedHost);
                    if (ip != null && !hostIsIpLiteral)
                    {
                        var b = new UriBuilder(uri) { Host = ip.ToString() };
                        targetUrl = b.Uri.AbsoluteUri;
                        hostHeader = uri.Host;
                    }
                }

                var req = (HttpWebRequest)WebRequest.Create(targetUrl);
                if (hostHeader != null) req.Host = hostHeader;
                req.Method = m;
                req.AllowAutoRedirect = false;
                req.Timeout = timeoutSec * 1000;
                req.ReadWriteTimeout = timeoutSec * 1000;
                req.UserAgent = UA;
                // 显式给一个空 WebProxy: 避免学生机开着全局代理时认证被代理拦掉
                req.Proxy = new WebProxy();
                req.KeepAlive = false;
                req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
                if (jar != null) req.CookieContainer = jar;

                if (!string.IsNullOrEmpty(PreferredLocalIP))
                {
                    try
                    {
                        IPAddress lip = IPAddress.Parse(PreferredLocalIP);
                        req.ServicePoint.BindIPEndPointDelegate =
                            (sp, remote, retry) => new IPEndPoint(lip, 0);
                    }
                    catch { }
                }

                if (m == "POST" && body != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(body);
                    req.ContentType = "application/x-www-form-urlencoded";
                    req.ContentLength = bytes.Length;
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                }

                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException wex)
                {
                    if (wex.Response == null) throw;
                    resp = (HttpWebResponse)wex.Response;
                }

                string text = "";
                try
                {
                    using (var rs = resp.GetResponseStream())
                        if (rs != null)
                            using (var sr = new StreamReader(rs, Encoding.UTF8, true))
                                text = sr.ReadToEnd();
                }
                catch { }

                int status = (int)resp.StatusCode;
                string loc = resp.Headers["Location"];
                resp.Close();
                lastUri = cur;

                if (follow && status >= 300 && status < 400 && !string.IsNullOrEmpty(loc) && hops < 5)
                {
                    cur = new Uri(uri, loc).AbsoluteUri;
                    hops++;
                    m = "GET";
                    body = null;
                    continue;
                }

                return new HttpResult { Status = status, Location = loc ?? "", Body = text, FinalUri = lastUri };
            }
        }

        // ------------------------------------------------ 联网判定
        //
        // 校园网未认证时网关会把所有 HTTP 请求劫持到门户登录页并回 200。
        // 所以"HTTP 200 == 已联网"是错的——原来百度那个探针就只看了状态码,
        // 在门户劫持下会误判成"已联网", 于是 DoAuth 直接跳过认证。
        // 现在每个探针都做内容校验: 认出门户页特征一律当成"未通", 并给出诊断文字。
        public static bool TestOnline(int timeoutSec = 6)
        {
            string detail;
            return TestOnlineDetailed(timeoutSec, out detail);
        }

        /// <summary>同 TestOnline, 但通过 detail 返回一句诊断(写日志用)。</summary>
        public static bool TestOnlineDetailed(int timeoutSec, out string detail)
        {
            // 探针1: 小米 204。真正的 204 没有正文, 门户伪造不出来; 被劫持时门户回的是 200+HTML。
            try
            {
                var r = Fetch("http://connect.rom.miui.com/generate_204", "GET", null, null, false, timeoutSec);
                if (r.Status == 204) { detail = "miui/204"; return true; }
            }
            catch { }
            // 探针2: 微软 connecttest.txt, 校验正文特征。
            try
            {
                var r = Fetch("http://www.msftconnecttest.com/connecttest.txt", "GET", null, null, false, timeoutSec);
                if (r.Status == 200 && r.Body.Contains("Microsoft Connect Test")) { detail = "msft/connecttest"; return true; }
            }
            catch { }
            // 探针3: firefox success.txt, 正文必须正好是 success。
            try
            {
                var r = Fetch("http://detectportal.firefox.com/success.txt", "GET", null, null, false, timeoutSec);
                if (r.Status == 200 && r.Body.Trim() == "success") { detail = "firefox/success"; return true; }
            }
            catch { }
            // 探针4: 百度。只认状态码会在校园网里误判, 必须校验正文确实是百度页面。
            try
            {
                var r = Fetch("https://www.baidu.com/", "GET", null, null, false, timeoutSec);
                if (r.Status >= 200 && r.Status < 400
                    && !LooksLikePortalPage(r.Body)
                    && r.Body.IndexOf("baidu", StringComparison.OrdinalIgnoreCase) >= 0)
                { detail = "baidu"; return true; }
            }
            catch { }
            detail = "公网探针全部未通过(未认证或被门户劫持)";
            return false;
        }

        /// <summary>响应体是否像校园网强制门户的登录页——被劫持的典型特征串。</summary>
        public static bool LooksLikePortalPage(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            string[] marks = { "urlParameter", "wlanacname", "JSESSIONID", "passwd", "isRemind", "portal.do", "remInfo" };
            foreach (var m in marks)
                if (body.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // ------------------------------------------------ 认证页定位
        public static string FindPortalUrlInText(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string t = text.Replace("&amp;", "&").Replace("\\/", "/");
            var m = Regex.Match(t, "https?://[A-Za-z0-9\\.\\-]+(:[0-9]+)?/portal\\.do\\?[^\\s\"<>\\\\]*", RegexOptions.IgnoreCase);
            if (m.Success) return m.Value;
            m = Regex.Match(t, "/portal\\.do\\?[^\\s\"<>\\\\]*", RegexOptions.IgnoreCase);
            if (m.Success) return "https://" + Core.PortalHostOf() + m.Value;
            return null;
        }

        static string portalHostCached = Site.PortalHost;
        public static string PortalHostOf() { return portalHostCached; }
        public static void SetPortalHost(string h) { portalHostCached = h; }

        public static string GetPortalUrlFromGateway(string portalHost, int timeoutSec = 6)
        {
            string[] cands = {
                "http://connect.rom.miui.com/generate_204",
                "http://www.msftconnecttest.com/connecttest.txt",
                "http://www.baidu.com/"
            };
            foreach (var u in cands)
            {
                try
                {
                    var r = Fetch(u, "GET", null, null, false, timeoutSec);
                    if (r.Status >= 300 && r.Status < 400 && !string.IsNullOrEmpty(r.Location))
                    {
                        string loc = r.Location.Replace("&amp;", "&");
                        if (loc.Contains(Site.PortalPath + "?")) return loc;
                        if (loc.StartsWith("/")) return new Uri(new Uri(u), loc).AbsoluteUri;
                    }
                    var found = FindPortalUrlInText(r.Body);
                    if (found != null) return found;
                }
                catch { }
            }
            return null;
        }

        public static string GetFallbackPortalUrl(string portalHost, Cfg c)
        {
            string ip = PreferredLocalIP;
            if (string.IsNullOrEmpty(ip)) ip = OutboundIP(portalHost);
            if (ip == null) return null;
            string ac = "", nas = "";
            string cachePath = Path.Combine(Dir, "portal-cache.conf");
            try
            {
                if (File.Exists(cachePath))
                {
                    foreach (var raw in File.ReadAllLines(cachePath, Encoding.UTF8))
                    {
                        var line = raw.Trim();
                        int i = line.IndexOf('=');
                        if (i < 1) continue;
                        string k = line.Substring(0, i).Trim().ToLowerInvariant();
                        string v = line.Substring(i + 1).Trim();
                        if (k == "wlanacname") ac = v;
                        if (k == "nasip") nas = v;
                    }
                }
            }
            catch { }
            if (ac.Length == 0) ac = c.WlanAcName;
            if (nas.Length == 0) nas = c.NasIp;

            string qs = "wlanuserip=" + ip;
            if (ac.Length > 0) qs += "&wlanacname=" + ac;
            if (nas.Length > 0) qs += "&nasip=" + nas;
            return "https://" + portalHost + Site.PortalPath + "?" + qs;
        }

        public static string OutboundIP(string target)
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Connect(target, Site.HttpsPort);
                    return ((IPEndPoint)udp.Client.LocalEndPoint).Address.ToString();
                }
            }
            catch { }
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Connect("223.5.5.5", 53);
                    return ((IPEndPoint)udp.Client.LocalEndPoint).Address.ToString();
                }
            }
            catch { }
            return null;
        }

        static void SavePortalCache(string urlParameter)
        {
            try
            {
                string ip = Grab(urlParameter, "wlanuserip");
                string ac = Grab(urlParameter, "wlanacname");
                string nas = Grab(urlParameter, "nasip");
                var sb = new StringBuilder();
                sb.AppendLine("updatedat=" + DateTime.Now.ToString("s"));
                sb.AppendLine("wlanuserip=" + ip);
                sb.AppendLine("wlanacname=" + ac);
                sb.AppendLine("nasip=" + nas);
                File.WriteAllText(Path.Combine(Dir, "portal-cache.conf"), sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        static string Grab(string qs, string key)
        {
            var m = Regex.Match(qs ?? "", "(?:^|&)" + Regex.Escape(key) + "=([^&]*)");
            return m.Success ? m.Groups[1].Value : "";
        }

        // ------------------------------------------------ 表单解析
        public static Dictionary<string, string> ParseFormFields(string html)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(html)) return map;
            foreach (Match m in Regex.Matches(html, "<input\\b[^>]*>", RegexOptions.IgnoreCase))
            {
                string tag = m.Value;
                var nm = Regex.Match(tag, "name\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                if (!nm.Success) nm = Regex.Match(tag, "name\\s*=\\s*'([^']*)'", RegexOptions.IgnoreCase);
                if (!nm.Success) continue;
                string name = nm.Groups[1].Value;
                if (name.Trim().Length == 0) continue;

                var tm = Regex.Match(tag, "type\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                string type = tm.Success ? tm.Groups[1].Value.ToLowerInvariant() : "text";
                if (type == "button" || type == "submit" || type == "reset" || type == "file" || type == "image") continue;

                var vm = Regex.Match(tag, "value\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                if (!vm.Success) vm = Regex.Match(tag, "value\\s*=\\s*'([^']*)'", RegexOptions.IgnoreCase);
                string val = vm.Success ? vm.Groups[1].Value : "";
                val = val.Replace("&amp;", "&").Replace("&quot;", "\"").Replace("&lt;", "<").Replace("&gt;", ">");
                map[name] = val;
            }
            return map;
        }

        // ------------------------------------------------ 认证主流程
        public class AuthOutcome
        {
            public bool Ok;
            public bool AlreadyOnline;
            public string Message = "";
            public string Reason = "";
        }

        /// <summary>从门户返回的页面里解析出认证失败的具体原因(密码错误/停机/欠费/在线数超限等)。</summary>
        /// <summary>门户把失败原因放在 errMessage 隐藏字段里, 比在正文里瞎猜准得多。</summary>
        public static string ParseErrMessage(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            Match m = Regex.Match(html, "id=\"errMessage\"[^>]*value=\"([^\"]*)\"");
            if (!m.Success) return "";
            try { return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim(); }
            catch { return m.Groups[1].Value.Trim(); }
        }

        /// <summary>密码/账号/停机/欠费/锁定这类硬错误, 再提交一次也没用。</summary>
        static bool IsHardAuthFailure(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return false;
            string[] hard = { "密码错误", "密码不正确", "用户名或密码", "账号不存在", "账号已停机",
                              "账号欠费", "余额不足", "账号被锁定", "已锁定", "不允许", "禁用" };
            foreach (var h in hard) if (reason.IndexOf(h, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static string ParseFailureReason(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string t = Regex.Replace(html, "(?s)<script.*?</script>", " ");
            t = Regex.Replace(t, "(?s)<style.*?</style>", " ");
            t = Regex.Replace(t, "<[^>]+>", " ");
            t = Regex.Replace(t, "\\s+", " ");

            // 只放不会在登录页出现的词, 避免误判
            string[,] rules = {
                { "用户名或密码", "账号或密码错误" },
                { "密码错误", "密码错误" },
                { "密码不正确", "密码错误" },
                { "用户不存在", "账号不存在" },
                { "帐号不存在", "账号不存在" },
                { "账号不存在", "账号不存在" },
                { "已停机", "账号已停机" },
                { "账号停机", "账号已停机" },
                { "欠费", "账号欠费" },
                { "余额不足", "账号余额不足" },
                { "被锁定", "账号被锁定" },
                { "已锁定", "账号被锁定" },
                { "在线数", "在线设备数已达上限" },
                { "已达上限", "已达上限" },
                { "超过最大", "在线设备数超限" },
                { "重复认证", "该 IP 已在线, 无需重复认证" }
            };
            for (int i = 0; i < rules.GetLength(0); i++)
                if (t.IndexOf(rules[i, 0], StringComparison.Ordinal) >= 0) return rules[i, 1];
            return "";
        }

        /// <summary>
        /// 把失败原因翻译成「下一步该做什么」。
        ///
        /// 为什么要有这道工序: 门户只会给结论 ——「密码错误」「在线数已达上限」。
        /// 老用户看到结论知道怎么办, 新同学不知道; 而开机自动认证失败的那个弹窗,
        /// 往往是人刚开机、还没睡醒的时候看到的, 更需要一句具体的动作而不是一个名词。
        ///
        /// 这里刻意**不写任何具体网址**: 学校门户改版、换域名、换自助服务地址都不会
        /// 让这段建议变成错的。只说「去哪里做什么」。
        /// </summary>
        public static string Advice(string message)
        {
            if (string.IsNullOrEmpty(message)) return "";
            string m = message;
            Func<string, bool> has = k => m.IndexOf(k, StringComparison.Ordinal) >= 0;

            if (has("学号或密码") || has("请填写"))
                return "先填上学号和密码：在主界面输入，然后点「保存」。";
            if (has("密码错误") || has("密码不正确") || has("账号或密码"))
                return "确认是不是最近改过密码（比如在学校的统一身份认证平台改过）：在主界面重新输入密码，点「保存」再点「认证」。";
            if (has("账号不存在"))
                return "学号可能写错了：检查有没有漏位、有没有多打空格。";
            if (has("欠费") || has("余额不足"))
                return "先去充值，到账后再点「认证」。";
            if (has("停机") || has("锁定") || has("禁用"))
                return "账号状态不正常，需要先到学校网络中心或自助服务恢复，之后才能认证。";
            if (has("在线设备数") || has("已达上限") || has("超限") || has("重复认证"))
                return "同一账号一般只允许一台设备在线：先把手机或平板上的校园网断掉，再点「认证」。";
            if (has("无法确定认证页") || has("打开认证页失败") || has("认证页返回"))
                return "多半是还没接入校园网：先连上「i_sicau」或「i_sicau_wifi6」，插网线的确认网线是通的，再点「认证」。";
            if (has("提交认证请求失败") || has("认证后仍未联网"))
                return "门户响应不正常，通常是网络抖动：等十几秒再点一次；一直这样就点「复制」把日志发给维护的同学。";
            return "";
        }

        public static AuthOutcome DoAuth(Cfg c, bool force = false)
        {
            var o = new AuthOutcome();
            SetPortalHost(c.PortalHost);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

            if (string.IsNullOrWhiteSpace(c.UserId) || string.IsNullOrEmpty(c.Password))
            {
                o.Message = "配置里没有学号或密码";
                Log(o.Message, "ERROR");
                return o;
            }

            ApplyConnectionMode(c);

            bool online = TestOnline();
            if (!force && online)
            {
                o.Ok = true; o.AlreadyOnline = true; o.Message = "当前已联网, 无需认证";
                Log(o.Message);
                return o;
            }
            if (force) Log("(强制) 跳过联网判断, online=" + online);

            string portalUrl = GetPortalUrlFromGateway(c.PortalHost);
            if (portalUrl != null) Log("认证网关跳转: " + portalUrl);
            else
            {
                portalUrl = GetFallbackPortalUrl(c.PortalHost, c);
                if (portalUrl != null) Log("未捕获到网关跳转, 用兜底地址: " + portalUrl);
            }
            if (portalUrl == null) { o.Message = "无法确定认证页地址(可能不在校园网内)"; Log(o.Message, "WARN"); return o; }

            var jar = new CookieContainer();
            HttpResult page;
            try { page = Fetch(portalUrl, "GET", null, jar, true, 12); }
            catch (Exception ex) { o.Message = "打开认证页失败: " + ex.Message; Log(o.Message, "ERROR"); return o; }

            Log("认证页 HTTP " + page.Status + ", 长度 " + page.Body.Length);
            if (page.Status != 200) { o.Message = "认证页返回 " + page.Status; Log(o.Message, "WARN"); return o; }

            var fields = ParseFormFields(page.Body);
            if (fields.Count == 0 || !fields.ContainsKey("urlParameter"))
            {
                o.Message = "认证页里没有解析到登录表单";
                Log(o.Message, "WARN");
                return o;
            }
            Log("解析到表单字段 " + fields.Count + " 个");

            string urlParam = fields["urlParameter"];
            if (!string.IsNullOrEmpty(urlParam)) SavePortalCache(urlParam);

            // 登录表单里 userId/passwd 两个框本身就在, 只是值是空的。
            // 如果再把它们追加一遍, body 里就会出现两个同名参数; 门户用
            // request.getParameter() 只取第一个 -> 拿到空值 -> 报"账号不存在"。
            // 所以这里必须"覆盖", 不能"追加"。
            fields["userId"] = c.UserId;
            fields["passwd"] = c.Password;
            fields["isRemind"] = "1";
            fields["remInfo"] = "on";

            var sb = new StringBuilder();
            foreach (var kv in fields)
            {
                if (kv.Key.Trim().Length == 0) continue;
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }

            // 门户不设 cookie, 会话号是通过 URL 重写带的: /xxx;JSESSIONID-BOSS-0=A1B2...
            // 提交时必须带上, 否则服务端当成一个全新会话, 只会把登录页原样吐回来。
            string sid = "";
            Match msid = Regex.Match(page.Body, ";JSESSIONID[^=;?&\"'<>]*=[^;?&\"'<>]+");
            if (msid.Success) { sid = msid.Value; Log("会话号: " + sid); }
            else Log("页面里没找到会话号, 按无会话提交", "WARN");

            string baseUrl = "https://" + c.PortalHost + Site.WebAuthPath + sid;
            string target = urlParam.Length > 0 ? baseUrl + "?" + urlParam : baseUrl;

            string postBody = sb.ToString();

            // 校园网同账号只能一台设备在线: 若已有设备在线, 第一次登录会把
            // 对方踢下线, 本机还需要再提交一次才真正认证。所以这里最多提交两次。
            for (int attempt = 1; ; attempt++)
            {
                Log(attempt == 1 ? ("提交认证: " + target) : ("第 " + attempt + " 次提交(切换其他设备): " + target));
                HttpResult r;
                try { r = Fetch(target, "POST", postBody, jar, true, 15); }
                catch (Exception ex) { o.Message = "提交认证请求失败: " + ex.Message; Log(o.Message, "ERROR"); return o; }
                Log("认证响应 HTTP " + r.Status);

                string plain = Regex.Replace(r.Body, "(?s)<script.*?</script>", " ");
                plain = Regex.Replace(plain, "(?s)<style.*?</style>", " ");
                plain = Regex.Replace(plain, "<[^>]+>", " ");
                plain = Regex.Replace(plain, "\\s+", " ").Trim();
                if (plain.Length > 0) Log("响应摘要: " + plain.Substring(0, Math.Min(260, plain.Length)));

                // 原来这里无条件 Thread.Sleep(2000): 每次认证都硬等 2 秒, 哪怕网络早就通了。
                // 改成最多等 2 秒的轮询(每 200ms 试一次), 通了立即往下走。
                string checkDetail;
                for (int w = 0; w < 10; w++)
                {
                    if (TestOnlineDetailed(2, out checkDetail)) break;
                    if (w < 9) System.Threading.Thread.Sleep(200);
                }
                if (TestOnlineDetailed(2, out checkDetail))
                {
                    o.Ok = true;
                    o.Message = attempt == 1 ? "认证成功, 网络已连通" : "认证成功(已将其他设备切换下线)";
                    Log(o.Message + " [" + checkDetail + "]");
                    return o;
                }
                Log("提交后网络仍未通: " + checkDetail, "WARN");

                // errMessage 是门户自己写的失败原因, 优先用它
                string emsg = ParseErrMessage(r.Body);
                string reason = emsg.Length > 0 ? emsg : ParseFailureReason(r.Body);
                // 密码/账号/停机/欠费/锁定这类硬错误, 再提交一次也没用, 直接失败
                if (IsHardAuthFailure(reason))
                {
                    o.Reason = reason;
                    o.Message = "认证失败: " + reason;
                    Log(o.Message, "WARN");
                    return o;
                }
                if (attempt >= 2)
                {
                    o.Reason = reason;
                    o.Message = reason.Length > 0 ? ("认证失败: " + reason) : "认证后仍未联网, 请检查账号密码或门户提示";
                    Log(o.Message, "WARN");
                    return o;
                }
                Log("首次提交后仍未联网, 可能是有其他设备在线, 自动重试一次");
                System.Threading.Thread.Sleep(800);   // 原来固定 2 秒, 缩短到 800ms: 重试间隔不必那么长
            }
        }

        // ------------------------------------------------ 移动热点
        /// <summary>读取当前热点配置(SSID/密码/频段/状态)。</summary>
        public static bool GetHotspotInfo(out string ssid, out string pass, out string band, out string state, out int clients)
        {
            string ignored;
            return GetHotspotInfo(out ssid, out pass, out band, out state, out clients, out ignored);
        }

        /// <summary>
        /// 同上, 但多带一个 <paramref name="failure"/>: 读失败时的原因（脚本里 error= 那行）。
        /// 以前读失败是"一声不响"返回 false, 界面上只说"读不到"，用户完全不知道为什么。
        /// </summary>
        public static bool GetHotspotInfo(out string ssid, out string pass, out string band,
                                          out string state, out int clients, out string failure)
        {
            ssid = ""; pass = ""; band = ""; state = ""; clients = 0; failure = "";
            try
            {
                string o = RunHotspot("info");
                foreach (var raw in o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    string k = line.Substring(0, i).Trim().ToLowerInvariant();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "ssid") ssid = v;
                    else if (k == "pass") pass = v;
                    else if (k == "band") band = v;
                    else if (k == "state") state = v;
                    else if (k == "clients") int.TryParse(v, out clients);
                    else if (k == "error") failure = v;
                }

                if (ssid.Length == 0 && failure.Length == 0)
                {
                    // 脚本没吐出 ssid 也没说原因: 把原始输出带上, 方便定位
                    failure = string.IsNullOrEmpty(o)
                        ? "热点脚本没有任何输出（可能被安全软件拦了，或 powershell.exe 起不来）"
                        : ("热点脚本输出看不懂: " + o.Replace("\r\n", " | ").Replace("\n", " | "));
                }
            }
            catch (Exception ex) { failure = ex.Message; }
            return ssid.Length > 0;
        }

        /// <summary>修改热点的名称和密码。</summary>
        public static bool SetHotspotConfig(string ssid, string pass, out string message)
        {
            message = "";
            try
            {
                string args = "set";
                if (!string.IsNullOrWhiteSpace(ssid))
                    args += " -Ssid \"" + ssid.Trim().Replace("\"", "") + "\"";
                if (!string.IsNullOrEmpty(pass))
                    args += " -Pass \"" + pass.Replace("\"", "") + "\"";
                if (args == "set") { message = "没有要修改的内容"; return false; }

                string outp = RunHotspot(args);
                message = outp.Trim();
                if (!string.IsNullOrWhiteSpace(ssid))
                    return outp.IndexOf(ssid.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
                return outp.IndexOf("错误", StringComparison.Ordinal) < 0
                    && outp.IndexOf("失败", StringComparison.Ordinal) < 0;
            }
            catch (Exception ex) { message = ex.Message; return false; }
        }

        /// <summary>
        /// 热点共享前置自检: 跑 hotspot check, 解析 ICS(Internet 连接共享)服务状态。
        /// 返回 (是否管理员, ICS 服务摘要, 是否需要提权), 开热点前显示出来,
        /// 这样"连得上但没网"能在开之前就预警, 而不是事后让用户猜。
        /// </summary>
        public static bool CheckHotspotIcs(out bool isAdmin, out string services, out bool needAdmin)
        {
            isAdmin = false; needAdmin = false; services = "";
            try
            {
                string o = RunHotspot("check");
                foreach (var raw in o.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "ics.admin") isAdmin = v == "1";
                    else if (k == "ics.services") services = v;
                    else if (k == "ics.needadmin") needAdmin = v == "1";
                }
                return services.Length > 0;
            }
            catch { return false; }
        }

        /// <summary>本机当前进程是否具备管理员权限(热点自检与提示共用)。</summary>
        public static bool IsAdministrator()
        {
            try
            {
                var wi = System.Security.Principal.WindowsIdentity.GetCurrent();
                return new System.Security.Principal.WindowsPrincipal(wi).IsInRole(
                    System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static string RunHotspot(string action)
        {
            try
            {
                string ps = LoadEmbedded("HotspotScript");
                if (ps == null) return "找不到内置热点脚本";

                // 把脚本落到**程序自己的配置目录**（%APPDATA%\SICAU-AutoLogin\hotspot.ps1），不用临时目录。
                // 原因：%TEMP% 里的 .ps1 容易被"临时文件清理器"扫掉、也可能被安全软件拦（写进去会报"访问被拒绝"）；
                // 而配置目录是这个程序一直在用的地方，读写一定有权限。内容没变就不重写，省得每次跑都动文件。
                string scriptPath = null;
                string why = "";
                try
                {
                    string target = Path.Combine(Dir, "hotspot.ps1");
                    bool needWrite = true;
                    try
                    {
                        if (File.Exists(target) &&
                            File.ReadAllText(target, Encoding.UTF8) == ps) needWrite = false;
                    }
                    catch { }
                    if (needWrite) File.WriteAllText(target, ps, new UTF8Encoding(true));
                    scriptPath = target;
                }
                catch (Exception ex)
                {
                    // 配置目录写不了就退回临时目录（老做法）
                    why = "配置目录写不了(" + ex.Message + ")，改用临时目录; ";
                    string tmp = Path.Combine(Path.GetTempPath(), "sicau-hotspot-" + Guid.NewGuid().ToString("N") + ".ps1");
                    File.WriteAllText(tmp, ps, new UTF8Encoding(true));
                    scriptPath = tmp;
                }

                var psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptPath + "\" " + action)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                var p = Process.Start(psi);
                string outp = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch { }
                    Log("热点脚本超过 60 秒没返回，已结束它", "WARN");
                }
                // 只有落在临时目录的那份才需要删；配置目录那份留着当缓存
                if (scriptPath.IndexOf(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) == 0)
                {
                    try { File.Delete(scriptPath); } catch { }
                }
                if (why.Length > 0) Log(why.TrimEnd(' ', ';'), "WARN");
                return outp.Trim();
            }
            catch (Exception ex) { return "热点操作失败: " + ex.Message; }
        }

        static string LoadEmbedded(string namePart)
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (var n in asm.GetManifestResourceNames())
                if (n.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0)
                    using (var s = asm.GetManifestResourceStream(n))
                    using (var sr = new StreamReader(s, Encoding.UTF8))
                        return sr.ReadToEnd();
            return null;
        }

        /// <summary>
        /// 按名字片段读嵌入资源, 返回原始字节（图片用这个; 文本用 LoadEmbedded）。
        /// 读不到返回 null。
        /// </summary>
        public static byte[] LoadEmbeddedBytes(string namePart)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (var n in asm.GetManifestResourceNames())
                {
                    if (n.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var s = asm.GetManifestResourceStream(n);
                    if (s == null) continue;
                    using (s)
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return ms.ToArray();
                    }
                }
            }
            catch { }
            return null;
        }

        // ------------------------------------------------ 计划任务
        public static string ExePath()
        {
            return Assembly.GetExecutingAssembly().Location;
        }

        /// <summary>
        /// 开机自启: 往「启动」文件夹放一个快捷方式, 不再用计划任务。
        ///
        /// ⚠️ 2026-09-21 换的实现 —— 原来用 schtasks 注册「登录时启动」的计划任务, 被
        /// Windows Defender 判成 Behavior:Win32/Persistence.A!ml (严重性 5): 未签名程序 +
        /// 建登录任务 + 写 HKLM\...\Schedule\TaskCache, 正是恶意持久化的经典组合,
        /// 结果它把计划任务和桌面上的 EXE 一起删了。启动文件夹是正常软件的做法,
        /// 不需要管理员, 也不碰注册表。
        /// (代价: 启动文件夹没有「每 N 分钟重复触发」, 周期复检交给程序自己的托盘定时器。)
        /// </summary>
        public static string AutostartLnk()
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            return Path.Combine(dir, LinkName);
        }

        public static bool AutostartEnabled()
        {
            try { return File.Exists(AutostartLnk()); } catch { return false; }
        }

        public static bool EnableAutostart(string exePath, bool hotspotOnBoot, out string message)
        {
            message = "";
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                {
                    message = "找不到程序文件: " + exePath;
                    return false;
                }
                string args = "--auto" + (hotspotOnBoot ? " --hotspot-on-boot" : "");
                CreateShortcut(AutostartLnk(), exePath, Path.GetDirectoryName(exePath), args);
                if (!File.Exists(AutostartLnk())) { message = "快捷方式没写成功"; return false; }
                message = AutostartLnk();
                return true;
            }
            catch (Exception ex) { message = ex.Message; return false; }
        }

        public static void DisableAutostart()
        {
            try { File.Delete(AutostartLnk()); } catch { }
        }

        /// <summary>读一条快捷方式现在指向哪个文件; 读不到就返回 null。</summary>
        public static string ShortcutTarget(string lnkPath)
        {
            try
            {
                if (!File.Exists(lnkPath)) return null;
                Type shType = Type.GetTypeFromProgID("WScript.Shell");
                if (shType == null) return null;
                object shell = Activator.CreateInstance(shType);
                object lnk = shType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                object t = lnk.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, lnk, null);
                return t == null ? null : t.ToString();
            }
            catch { return null; }
        }

        /// <summary>
        /// 开机自启是不是坏的? 返回 "" 表示没问题, 否则是人话描述的问题。
        /// 2026-10-06 的事故就是这个: 程序放在「下载」文件夹里, 下载目录被整个清空之后,
        /// 启动文件夹的快捷方式还指着那个已经不存在的 exe —— 开机什么都不发生, 也没有任何提示,
        /// 用户只会觉得"这工具突然用不了了"。
        /// </summary>
        public static string AutostartProblem()
        {
            try
            {
                string lnk = AutostartLnk();
                if (!File.Exists(lnk)) return "";                     // 本来就没开自启, 不算问题
                string target = ShortcutTarget(lnk);
                if (string.IsNullOrEmpty(target)) return "开机自启快捷方式读不出指向";
                if (!File.Exists(target)) return "开机自启指向的程序已经不在了: " + target;
                string me = CurrentExe();
                if (!string.IsNullOrEmpty(me) && !string.Equals(target, me, StringComparison.OrdinalIgnoreCase))
                    return "开机自启指向的是另一个程序: " + target;
                return "";
            }
            catch (Exception ex) { return "检查开机自启失败: " + ex.Message; }
        }

        /// <summary>
        /// 自愈: 开机自启指向的文件已经不存在时, 把快捷方式指回当前这个程序。
        /// 只在"目标确实不存在"时动手 —— 指向另一个还活着的程序时只提示不擅自改,
        /// 免得用户"跑的是别处的副本"时被悄悄改了自启。
        /// 返回 "" 表示没动/不用动, 否则返回已修复的说明(调用方负责写日志)。
        /// </summary>
        public static string RepairAutostartIfDangling()
        {
            try
            {
                string lnk = AutostartLnk();
                if (!File.Exists(lnk)) return "";
                string target = ShortcutTarget(lnk);
                if (string.IsNullOrEmpty(target)) return "";
                string me = CurrentExe();
                if (string.IsNullOrEmpty(me) || !File.Exists(me)) return "";
                if (string.Equals(target, me, StringComparison.OrdinalIgnoreCase)) return "";
                bool targetExists = File.Exists(target);
                if (targetExists)
                {
                    // 目标还在, 但如果是同目录下另一个 SICAU-win-*.exe (升级后手动运行了新版),
                    // 说明自启还指着旧版本 —— 跟着当前运行的版本走。
                    string tdir = Path.GetDirectoryName(target);
                    string mdir = Path.GetDirectoryName(me);
                    string tname = Path.GetFileName(target);
                    string mname = Path.GetFileName(me);
                    bool sameDir = string.Equals(tdir, mdir, StringComparison.OrdinalIgnoreCase);
                    bool bothVersioned = tname.StartsWith("SICAU-win-", StringComparison.OrdinalIgnoreCase)
                                      && mname.StartsWith("SICAU-win-", StringComparison.OrdinalIgnoreCase);
                    if (!sameDir || !bothVersioned) return "";   // 指向别处的副本: 不动
                }
                string msg;
                if (!EnableAutostart(me, LoadCfg().AutoHotspot, out msg))
                    return "开机自启已失效(原指向 " + target + "), 自动重写也失败了: " + msg;
                if (targetExists)
                    return "开机自启原本指向旧版本 " + target + ", 已自动改指到当前版本 " + me;
                return "开机自启原本指向已不存在的 " + target + ", 已自动改指回 " + me;
            }
            catch { return ""; }
        }

        /// <summary>
        /// 把老版本留下的计划任务清掉。它已经被杀软标成恶意持久化, 留着不但没用,
        /// 还可能让杀软继续盯着这个程序删。
        /// </summary>
        public static void RemoveLegacyTask()
        {
            try
            {
                // 老版本用过多个名字的计划任务, 包括 2.6 前留下的 SICAU-AutoLogin-Boot
                string[] names = new string[] { TaskName, "SICAU-AutoLogin-Boot", "SICAU-AutoLogin" };
                int code;
                for (int i = 0; i < names.Length; i++)
                {
                    string n = names[i];
                    if (string.IsNullOrEmpty(n)) continue;
                    RunCmd("schtasks.exe", "/Query /TN \"" + n + "\"", out code);
                    if (code == 0) RunCmd("schtasks.exe", "/Delete /TN \"" + n + "\" /F", out code);
                }
                // 老版本还在 HKCU Run 写过 SICAU-AutoLogin, 一并清掉; 现在只用启动文件夹快捷方式
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", true))
                    {
                        if (k != null && k.GetValue("SICAU-AutoLogin") != null)
                            k.DeleteValue("SICAU-AutoLogin", false);
                    }
                }
                catch { }
            }
            catch { }
        }

        // ================================================ 安装 / 卸载
        public static string CurrentExe()
        {
            try { return Assembly.GetExecutingAssembly().Location; } catch { return ""; }
        }

        public static string CurrentExeDir()
        {
            try { return Path.GetDirectoryName(CurrentExe()); } catch { return ""; }
        }

        public static string DefaultInstallDir()
        {
            string p = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(p, "Programs\\" + AppName);
        }

        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SICAU-AutoLogin";
        const string LinkName = "校园网自动认证.lnk";

        public static string GetInstalledDir()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    if (k == null) return null;
                    object v = k.GetValue("InstallLocation");
                    return v == null ? null : v.ToString();
                }
            }
            catch { return null; }
        }

        public static bool IsInstalled()
        {
            string d = GetInstalledDir();
            if (string.IsNullOrEmpty(d)) return false;
            return string.Equals(d.TrimEnd('\\'), CurrentExeDir().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public class InstallResult
        {
            public bool Ok;
            public string Message = "";
            public string Target = "";
        }

        public static InstallResult InstallTo(string targetDir, bool createShortcuts, bool registerTask)
        {
            var res = new InstallResult();
            try
            {
                if (string.IsNullOrWhiteSpace(targetDir)) { res.Message = "没有选择安装目录"; return res; }
                targetDir = Path.GetFullPath(targetDir.Trim()).TrimEnd('\\');

                string src = CurrentExe();
                if (string.IsNullOrEmpty(src) || !File.Exists(src)) { res.Message = "无法定位当前程序文件"; return res; }

                if (string.Equals(targetDir, CurrentExeDir().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    res.Message = "目标目录就是当前程序所在目录";
                    return res;
                }

                Directory.CreateDirectory(targetDir);
                string dst = Path.Combine(targetDir, AppName + ".exe");

                if (string.Equals(dst, src, StringComparison.OrdinalIgnoreCase)) { res.Message = "源和目标是同一个文件"; return res; }
                File.Copy(src, dst, true);

                WriteUninstallRegistry(targetDir, dst);
                if (createShortcuts) CreateShortcuts(dst, targetDir);

                if (registerTask)
                {
                    var c = LoadCfg();
                    string msg;
                    EnableAutostart(dst, c.AutoHotspot, out msg);
                }

                res.Ok = true;
                res.Target = dst;
                return res;
            }
            catch (Exception ex)
            {
                res.Message = ex.Message;
                return res;
            }
        }

        /// <summary>卸载: 删自启 / 快捷方式 / 注册表项, 可选删配置, 最后自删程序文件。</summary>
        public static string Uninstall(bool removeConfig, bool removeProgramDir)
        {
            string installedDir = GetInstalledDir();
            string exe = CurrentExe();
            string exeDir = CurrentExeDir();

            DisableAutostart();
            RemoveLegacyTask();     // 顺手把老版本的计划任务也清掉
            RemoveShortcuts();
            RemoveUninstallRegistry();

            if (removeConfig)
            {
                try { if (File.Exists(ConfPath)) File.Delete(ConfPath); } catch { }
                try { if (File.Exists(LogPath)) File.Delete(LogPath); } catch { }
                try
                {
                    string cache = Path.Combine(Dir, "portal-cache.conf");
                    if (File.Exists(cache)) File.Delete(cache);
                }
                catch { }
            }

            bool canRemoveDir = removeProgramDir
                && !string.IsNullOrEmpty(installedDir)
                && !string.IsNullOrEmpty(exeDir)
                && string.Equals(installedDir.TrimEnd('\\'), exeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

            if (canRemoveDir) ScheduleSelfDelete(exe, installedDir);
            else ScheduleSelfDelete(exe, null);

            if (canRemoveDir) return "程序文件将在退出后自动删除：" + installedDir;
            return "程序文件需要你手动删除：" + exeDir;
        }

        // ------------------------------------------------ 强制门户探测开关
        /// <summary>
        /// Windows 存「要不要探测强制门户」的注册表位置。
        /// 这个值只管探测, 改它不会影响上网本身。
        /// </summary>
        const string NcsiKey = @"SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet";

        /// <summary>
        /// 读当前状态: true = 探测开着(系统会自动弹登录页), false = 已关掉。
        /// 读不到就返回 true(老版本缺这个值时 Windows 默认是开的)。
        /// </summary>
        public static bool ProbeEnabled()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(NcsiKey, false))
                {
                    if (k == null) return true;
                    object v = k.GetValue("EnableActiveProbing");
                    if (v == null) return true;
                    return Convert.ToInt32(v) != 0;
                }
            }
            catch { return true; }
        }

        /// <summary>
        /// 写入探测开关。<paramref name="want"/> true = 恢复系统默认(开探测)，
        /// false = 关掉探测(不再自动弹登录页)。
        /// 返回 true 表示写成功；**写 HKLM 需要管理员权限**，没权限时返回 false。
        /// </summary>
        public static bool SetProbe(bool want, out string message)
        {
            message = "";
            try
            {
                int val = want ? 1 : 0;
                using (var k = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(NcsiKey))
                {
                    if (k == null) { message = "打不开注册表键（需要管理员权限）"; return false; }
                    k.SetValue("EnableActiveProbing", val, Microsoft.Win32.RegistryValueKind.DWord);
                }

                // 写进去再读一遍, 确认真的生效了（有些机器被组策略锁住, 写了也会被覆盖）
                if (ProbeEnabled() != want)
                {
                    message = "写进去了但读回来还是旧值，可能被组策略锁定";
                    Log("强制门户探测开关: 写入 " + val + " 后复查不一致", "WARN");
                    return false;
                }
                message = want ? "已恢复系统默认（会探测）" : "已关掉探测，登录页不会再自动弹出";
                Log("强制门户探测开关: " + message);
                return true;
            }
            catch (Exception ex)
            {
                message = "改不了（需要管理员权限）: " + ex.Message;
                Log("强制门户探测开关写入失败: " + ex.Message, "WARN");
                return false;
            }
        }

        /// <summary>本机相关的排查信息, 出问题时打日志用。</summary>
        public static string ProbeInfo()
        {
            bool on = ProbeEnabled();
            bool admin = false;
            try
            {
                var wi = System.Security.Principal.WindowsIdentity.GetCurrent();
                admin = new System.Security.Principal.WindowsPrincipal(wi).IsInRole(
                    System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { }
            return "强制门户探测: " + (on ? "开着（系统会自动弹登录页）" : "已关掉")
                 + "；当前" + (admin ? "有" : "没有") + "管理员权限";
        }

        // ------------------------------------------------ 快捷方式
        static string StartMenuLnk()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LinkName);
        }

        static string DesktopLnk()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LinkName);
        }

        public static void CreateShortcuts(string exePath, string workDir)
        {
            try { CreateShortcut(StartMenuLnk(), exePath, workDir); } catch { }
            try { CreateShortcut(DesktopLnk(), exePath, workDir); } catch { }
        }

        public static void RemoveShortcuts()
        {
            try { if (File.Exists(StartMenuLnk())) File.Delete(StartMenuLnk()); } catch { }
            try { if (File.Exists(DesktopLnk())) File.Delete(DesktopLnk()); } catch { }
        }

        static void CreateShortcut(string lnkPath, string target, string workDir, string arguments = null)
        {
            Type shType = Type.GetTypeFromProgID("WScript.Shell");
            if (shType == null) return;
            object shell = Activator.CreateInstance(shType);
            object lnk = shType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { workDir });
            // 快捷方式也要能带参数: 开机自启那条用的是 "--auto [--hotspot-on-boot]"
            if (!string.IsNullOrEmpty(arguments))
                lt.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { arguments });
            lt.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { "四川农业大学校园网自动认证" });
            lt.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, lnk, null);
        }

        // ------------------------------------------------ 注册表(出现在「设置 - 应用」里)
        public static void WriteUninstallRegistry(string installDir, string exePath)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    k.SetValue("DisplayName", "校园网自动认证 (SICAU-AutoLogin)");
                    k.SetValue("DisplayVersion", AppVersion);
                    k.SetValue("Publisher", "SICAU-AutoLogin");
                    k.SetValue("InstallLocation", installDir);
                    k.SetValue("DisplayIcon", exePath);
                    k.SetValue("UninstallString", "\"" + exePath + "\" --uninstall");
                    k.SetValue("QuietUninstallString", "\"" + exePath + "\" --uninstall --yes");
                    k.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        public static void RemoveUninstallRegistry()
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        }

        // ------------------------------------------------ 退出后自删
        public static void ScheduleSelfDelete(string exePath, string dirToRemove)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath)) return;
                string cmd = "/c ping 127.0.0.1 -n 4 > nul & del /f /q \"" + exePath + "\"";
                if (!string.IsNullOrEmpty(dirToRemove))
                    cmd += " & rmdir /s /q \"" + dirToRemove + "\"";
                var psi = new ProcessStartInfo("cmd.exe", cmd)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
            }
            catch { }
        }

        public static string RunCmd(string file, string args)
        {
            int code;
            return RunCmd(file, args, out code);
        }

        // 注意: 不要指定 StandardOutputEncoding。schtasks/netsh 用的是控制台代码页,
        // 强行按 UTF-8 解码会乱码, 导致按文案判断成败时失效(尤其是非中文系统)。
        public static string RunCmd(string file, string args, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                var p = Process.Start(psi);
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(60000);
                try { exitCode = p.ExitCode; } catch { }
                return o;
            }
            catch (Exception ex) { return "ERR: " + ex.Message; }
        }
    }
}
