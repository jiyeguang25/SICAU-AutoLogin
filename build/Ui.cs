using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Sicau
{
    // ================================================================
    //  主题: 以 DSH 的 Catppuccin 玻璃主题为蓝本
    //  浅色 = Latte, 深色 = Mocha; 卡片圆角 14, 输入框 8, 按钮 10
    //  颜色里带 alpha 的一律用 FromArgb(a, r, g, b), 让底下的渐变透上来
    // ================================================================
    public static class Theme
    {
        // ---- 形状(逻辑像素, 一律走 Px()) ----
        public const int RCard  = 10;
        public const int RField = 6;
        public const int RBtn   = 6;
        public const int RPill  = 10;

        // ---- DPI: 布局里写的是 96 DPI 下的数, 用之前一律过 Px() ----
        public static float Scale = 1f;

        [DllImport("user32.dll")]
        static extern int GetDpiForSystem();

        /// <summary>启动时量一次系统 DPI; 所有尺寸都从 96 DPI 基准换算。</summary>
        public static void InitScale()
        {
            float s = 1f;
            try
            {
                // 测试钩子: 可用环境变量 SICAU_UI_SCALE 强制缩放做 100%/150%/200% 布局验证
                string ov = Environment.GetEnvironmentVariable("SICAU_UI_SCALE");
                float f;
                if (!string.IsNullOrEmpty(ov)
                    && float.TryParse(ov, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)
                    && f >= 0.75f && f <= 3f)
                    s = f;
                else
                {
                    int dpi = GetDpiForSystem();
                    if (dpi > 0) s = dpi / 96f;
                }
            }
            catch { }
            if (s <= 0f || s > 4f) s = 1f;
            Scale = s;
        }

        public static int Px(int v) { return (int)Math.Round(v * Scale); }

        public static Padding Pad(int all)
        {
            int p = Px(all); return new Padding(p, p, p, p);
        }

        public static Padding Pad(int l, int t, int r, int b)
        {
            return new Padding(Px(l), Px(t), Px(r), Px(b));
        }

        // ---- 当前配色(由 Apply 填) ----
        public static Color Bg = Color.FromArgb(0xF4, 0xF6, 0xF9);
        public static Color BgTop = Color.FromArgb(0xF4, 0xF6, 0xF9);
        public static Color Card = Color.FromArgb(0xFF, 0xFF, 0xFF);
        public static Color CardSolid = Color.FromArgb(0xFF, 0xFF, 0xFF);
        public static Color CardBorder = Color.FromArgb(0xDC, 0xE2, 0xEC);
        public static Color FieldSolid = Color.FromArgb(0xF8, 0xFA, 0xFC);
        public static Color FieldBorder = Color.FromArgb(0xCB, 0xD5, 0xE1);
        public static Color FieldFocusBorder = Color.FromArgb(0x25, 0x63, 0xEB);
        public static Color Ink = Color.FromArgb(0x1E, 0x29, 0x3B);
        public static Color InkDim = Color.FromArgb(0x47, 0x55, 0x69);
        public static Color InkFaint = Color.FromArgb(0x5E, 0x6B, 0x80);
        public static Color Accent = Color.FromArgb(0x25, 0x63, 0xEB);
        public static Color AccentHover = Color.FromArgb(0x1D, 0x4E, 0xD8);
        public static Color AccentDown = Color.FromArgb(0x1E, 0x40, 0xAF);
        public static Color AccentInk = Color.FromArgb(0xFF, 0xFF, 0xFF);
        public static Color AccentSoft = Color.FromArgb(26, 0x25, 0x63, 0xEB);
        public static Color BtnSolid = Color.FromArgb(0xF1, 0xF5, 0xF9);
        public static Color BtnHover = Color.FromArgb(0xE2, 0xE8, 0xF0);
        public static Color BtnBorder = Color.FromArgb(0xCB, 0xD5, 0xE1);
        public static Color Disabled = Color.FromArgb(0xF1, 0xF5, 0xF9);
        public static Color DisabledInk = Color.FromArgb(0x94, 0xA3, 0xB8);
        public static Color DisabledOn = Color.FromArgb(0x93, 0xB4, 0xF5);
        public static Color Ok = Color.FromArgb(0x15, 0x80, 0x3D);
        public static Color OkBg = Color.FromArgb(0xDC, 0xFC, 0xE7);
        public static Color Warn = Color.FromArgb(0xB4, 0x53, 0x09);
        public static Color WarnBg = Color.FromArgb(0xFE, 0xF3, 0xC7);
        public static Color Err = Color.FromArgb(0xB9, 0x1C, 0x1C);
        public static Color ErrBg = Color.FromArgb(0xFE, 0xE2, 0xE2);
        public static Color ScrollTrack = Color.FromArgb(0xF1, 0xF5, 0xF9);
        public static Color ScrollThumb = Color.FromArgb(0xCB, 0xD5, 0xE1);
        public static Color ScrollThumbHover = Color.FromArgb(0x94, 0xA3, 0xB8);

        // ---- 兼容旧代码的别名(新控件一律用上面的新令牌) ----
        public static Color InputBorder = Color.FromArgb(0xCB, 0xD5, 0xE1);
        public static Color FieldBg = Color.FromArgb(0xF8, 0xFA, 0xFC);
        public static Color Hover = Color.FromArgb(0xE2, 0xE8, 0xF0);
        public static Color Down = Color.FromArgb(0xD8, 0xE1, 0xEC);
        public static Color BtnBg = Color.FromArgb(0xF1, 0xF5, 0xF9);
        public static Color Highlight = Color.FromArgb(0, 0xFF, 0xFF, 0xFF);
        public static Color Glow = Color.FromArgb(0, 0x1E, 0x66, 0xF5);
        public static Color PillSubtle = Color.FromArgb(14, 0x1E, 0x29, 0x3B);

        public static bool Dark = false;

        public static void Apply(bool dark)
        {
            Dark = dark;
            if (!dark)
            {
                // ---- 冷白工具台 ----
                Bg = Color.FromArgb(0xF4, 0xF6, 0xF9);
                BgTop = Bg;
                CardSolid = Color.FromArgb(0xFF, 0xFF, 0xFF);
                Card = CardSolid;
                CardBorder = Color.FromArgb(0xDC, 0xE2, 0xEC);
                FieldSolid = Color.FromArgb(0xF8, 0xFA, 0xFC);
                FieldBorder = Color.FromArgb(0xCB, 0xD5, 0xE1);
                FieldFocusBorder = Color.FromArgb(0x25, 0x63, 0xEB);
                Ink = Color.FromArgb(0x1E, 0x29, 0x3B);
                InkDim = Color.FromArgb(0x47, 0x55, 0x69);
                InkFaint = Color.FromArgb(0x5E, 0x6B, 0x80);
                Accent = Color.FromArgb(0x25, 0x63, 0xEB);
                AccentHover = Color.FromArgb(0x1D, 0x4E, 0xD8);
                AccentDown = Color.FromArgb(0x1E, 0x40, 0xAF);
                AccentInk = Color.FromArgb(0xFF, 0xFF, 0xFF);
                AccentSoft = Color.FromArgb(26, 0x25, 0x63, 0xEB);
                BtnSolid = Color.FromArgb(0xF1, 0xF5, 0xF9);
                BtnHover = Color.FromArgb(0xE2, 0xE8, 0xF0);
                BtnBorder = Color.FromArgb(0xCB, 0xD5, 0xE1);
                Disabled = Color.FromArgb(0xF1, 0xF5, 0xF9);
                DisabledInk = Color.FromArgb(0x94, 0xA3, 0xB8);
                DisabledOn = Color.FromArgb(0x93, 0xB4, 0xF5);
                Ok = Color.FromArgb(0x15, 0x80, 0x3D);
                OkBg = Color.FromArgb(0xDC, 0xFC, 0xE7);
                Warn = Color.FromArgb(0xB4, 0x53, 0x09);
                WarnBg = Color.FromArgb(0xFE, 0xF3, 0xC7);
                Err = Color.FromArgb(0xB9, 0x1C, 0x1C);
                ErrBg = Color.FromArgb(0xFE, 0xE2, 0xE2);
                ScrollTrack = Color.FromArgb(0xF1, 0xF5, 0xF9);
                ScrollThumb = Color.FromArgb(0xCB, 0xD5, 0xE1);
                ScrollThumbHover = Color.FromArgb(0x94, 0xA3, 0xB8);
                Down = Color.FromArgb(0xD8, 0xE1, 0xEC);
                PillSubtle = Color.FromArgb(14, 0x1E, 0x29, 0x3B);
            }
            else
            {
                // ---- 高对比石墨工作台 ----
                Bg = Color.FromArgb(0x11, 0x13, 0x18);
                BgTop = Bg;
                CardSolid = Color.FromArgb(0x1B, 0x1F, 0x2A);
                Card = CardSolid;
                CardBorder = Color.FromArgb(0x2A, 0x31, 0x42);
                FieldSolid = Color.FromArgb(0x12, 0x16, 0x20);
                FieldBorder = Color.FromArgb(0x2E, 0x37, 0x4B);
                FieldFocusBorder = Color.FromArgb(0x4F, 0x8C, 0xFF);
                Ink = Color.FromArgb(0xE6, 0xEA, 0xF2);
                InkDim = Color.FromArgb(0x9C, 0xA7, 0xBC);
                InkFaint = Color.FromArgb(0x80, 0x8C, 0xA5);
                Accent = Color.FromArgb(0x4F, 0x8C, 0xFF);
                AccentHover = Color.FromArgb(0x6B, 0xA0, 0xFF);
                AccentDown = Color.FromArgb(0x3B, 0x7A, 0xE6);
                AccentInk = Color.FromArgb(0x0B, 0x12, 0x20);
                AccentSoft = Color.FromArgb(38, 0x4F, 0x8C, 0xFF);
                BtnSolid = Color.FromArgb(0x23, 0x29, 0x38);
                BtnHover = Color.FromArgb(0x2C, 0x34, 0x47);
                BtnBorder = Color.FromArgb(0x35, 0x3F, 0x56);
                Disabled = Color.FromArgb(0x1E, 0x23, 0x30);
                DisabledInk = Color.FromArgb(0x5C, 0x66, 0x7D);
                DisabledOn = Color.FromArgb(0x33, 0x41, 0x5C);
                Ok = Color.FromArgb(0x34, 0xD3, 0x99);
                OkBg = Color.FromArgb(0x14, 0x30, 0x28);
                Warn = Color.FromArgb(0xFB, 0xBF, 0x24);
                WarnBg = Color.FromArgb(0x33, 0x27, 0x13);
                Err = Color.FromArgb(0xF8, 0x71, 0x71);
                ErrBg = Color.FromArgb(0x36, 0x19, 0x1D);
                ScrollTrack = Color.FromArgb(0x12, 0x16, 0x20);
                ScrollThumb = Color.FromArgb(0x35, 0x3F, 0x56);
                ScrollThumbHover = Color.FromArgb(0x4F, 0x5E, 0x7E);
                Down = Color.FromArgb(0x2D, 0x34, 0x46);
                PillSubtle = Color.FromArgb(14, 0xFF, 0xFF, 0xFF);
            }
            // 旧名 -> 新令牌
            InputBorder = FieldBorder;
            FieldBg = FieldSolid;
            Hover = BtnHover;
            BtnBg = BtnSolid;
            Highlight = Color.FromArgb(0, 0xFF, 0xFF, 0xFF);
            Glow = Color.FromArgb(0, 0, 0, 0);
        }

        /// <summary>读注册表判断系统是深色还是浅色。</summary>
        public static bool SystemIsDark()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("AppsUseLightTheme");
                        if (v is int) return ((int)v) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>mode: auto / light / dark</summary>
        public static void ApplyMode(string mode)
        {
            bool dark;
            if (string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase)) dark = true;
            else if (string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase)) dark = false;
            else dark = SystemIsDark();
            Apply(dark);
        }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0 || d > r.Width || d > r.Height) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public static class Fonts
    {
        public static readonly Font UI     = Make("Microsoft YaHei UI", 9F, FontStyle.Regular);
        public static readonly Font UIBold = Make("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        public static readonly Font Small  = Make("Microsoft YaHei UI", 8.25F, FontStyle.Regular);
        public static readonly Font Title  = Make("Microsoft YaHei UI", 15F, FontStyle.Bold);
        public static readonly Font H1     = Make("Microsoft YaHei UI", 18F, FontStyle.Bold);
        public static readonly Font Link   = Make("Microsoft YaHei UI", 8.25F, FontStyle.Underline);
        public static readonly Font Status = Make("Microsoft YaHei UI", 9.75F, FontStyle.Bold);
        public static readonly Font Mono   = PickMono();

        static Font Make(string name, float size, FontStyle style)
        {
            try { return new Font(name, size, style); }
            catch { return new Font(FontFamily.GenericSansSerif, size, style); }
        }

        static Font PickMono()
        {
            try
            {
                foreach (var f in FontFamily.Families)
                    if (string.Equals(f.Name, "Cascadia Mono", StringComparison.OrdinalIgnoreCase))
                        return new Font(f, 8.75F);
            }
            catch { }
            return Make("Consolas", 8.75F, FontStyle.Regular);
        }
    }

    // ================================================================
    //  Win11 圆角窗口 + 深色标题栏
    // ================================================================
    public static class Dwm
    {
        [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
        static extern int SetAttr(IntPtr hwnd, int attr, ref int value, int size);

        public static void RoundCorners(IntPtr hwnd)
        {
            try { int v = 2; SetAttr(hwnd, 33, ref v, 4); } catch { }   // DWMWCP_ROUND
        }

        public static void SetTitleBarDark(IntPtr hwnd, bool dark)
        {
            // 20 = Win10 20H1+/Win11; 19 = 更早的版本。两个都试, 谁认就用谁的
            try { int v = dark ? 1 : 0; SetAttr(hwnd, 20, ref v, 4); } catch { }
            try { int v2 = dark ? 1 : 0; SetAttr(hwnd, 19, ref v2, 4); } catch { }

            // 上面那个标志有些系统不认, 那就把标题栏颜色直接写死(Win11 22000+)
            // COLORREF 是 0x00BBGGRR, 不是 RGBA; 这里跟着主题底色走, 别用死黑
            try
            {
                int cap = dark ? 0x002E1E1E : 0x00F5F1EF;   // 0xBBGGRR
                SetAttr(hwnd, 35, ref cap, 4);
                int txt = dark ? 0x00F4D6CD : 0x00694F4C;
                SetAttr(hwnd, 36, ref txt, 4);
            }
            catch { }
        }
    }

    // ================================================================
    //  圆角卡片(可透明, 让窗口的渐变透上来)
    // ================================================================
    public class CardPanel : Panel
    {
        public int Radius = Theme.RCard;
        public Color Fill = Theme.Card;
        public Color Line = Theme.CardBorder;
        public bool ShowLine = true;

        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            // 卡片不给透明底: 圆角外露出来的部分直接是父级实色(窗口底), 既保住圆角,
            BackColor = Theme.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 先把整块客户端填成不透明的 BackColor 再画。
            // 双缓冲的位图初始 alpha 全是 0, GDI 画文字时看到的是「透明底」,
            // ClearType 会画出黑边甚至糊成一团(2026-10-28 实测: 未选中的页签就是这样糊的)。
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width <= 0 || r.Height <= 0) return;

            using (var path = Theme.RoundRect(r, Radius))
            {
                using (var b = new SolidBrush(Fill)) e.Graphics.FillPath(b, path);
                if (ShowLine) using (var p = new Pen(Line)) e.Graphics.DrawPath(p, path);
            }

            // 顶部 1px 高光: DSH 玻璃卡片的 inset highlight, 让卡片有厚度
            if (Theme.Highlight.A > 0 && Radius > 0 && Width > Radius * 3)
            {
                using (var p = new Pen(Theme.Highlight))
                    e.Graphics.DrawLine(p, Radius, 1, Width - Radius - 1, 1);
            }
        }
    }

    // ================================================================
    //  圆角输入框, 聚焦时边框变强调色
    // ================================================================
    public class InputBox : CardPanel
    {
        public TextBox Inner;

        public InputBox(int width)
        {
            Radius = Theme.RField;
            Fill = Theme.FieldSolid;
            Line = Theme.FieldBorder;
            Padding = Theme.Pad(8, 5, 8, 5);   // 左右 8 逻辑像素; 32 高框里垂直居中
            Width = Theme.Px(width);
            Height = Theme.Px(32);
            Margin = Theme.Pad(0, 0, 0, 10);

            Inner = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = Fonts.UI,
                BackColor = Theme.FieldSolid,
                ForeColor = Theme.Ink
            };
            Inner.GotFocus += (s, e) => { Line = Theme.FieldFocusBorder; Invalidate(); };
            Inner.LostFocus += (s, e) => { Line = Theme.FieldBorder; Invalidate(); };
            Inner.HandleCreated += (s, e) => ApplyPlaceholder();
            Controls.Add(Inner);
        }

        string placeholder = "";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        /// <summary>输入框为空时显示的占位提示(EM_SETCUEBANNER)。</summary>
        public void SetPlaceholder(string text)
        {
            placeholder = text == null ? "" : text;
            ApplyPlaceholder();
        }

        void ApplyPlaceholder()
        {
            try
            {
                if (Inner != null && Inner.IsHandleCreated)
                    SendMessage(Inner.Handle, 0x1501, (IntPtr)1, placeholder);
            }
            catch { }
        }

        /// <summary>
        /// 把打字框在垂直方向摆正。
        /// 原来给 Inner 的是 Dock = Fill, 但单行 TextBox 的高度由字体算出来
        /// (实测 22px), Dock 只能把它拉宽、拉不高: 于是在 54px 高的框里,
        /// 字上面留 12px、下面留 20px, 看着就是"字贴着上沿"。
        /// 改成自己算 (Height - PreferredHeight) / 2。
        /// </summary>
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Inner == null) return;
            int h = Inner.PreferredHeight;
            int x = Padding.Left;
            int w = Width - Padding.Horizontal;
            if (w < Theme.Px(8)) w = Theme.Px(8);
            int y = (Height - h) / 2;
            if (y < 0) y = 0;
            Inner.Bounds = new Rectangle(x, y, w, h);
        }

        public override string Text
        {
            get { return Inner == null ? "" : Inner.Text; }
            set { if (Inner != null) Inner.Text = value; }
        }

        /// <summary>内容改变时回调, 给"输入框里的字变了要顺手刷新状态"用。</summary>
        public event EventHandler TextChangedInner
        {
            add { if (Inner != null) Inner.TextChanged += value; }
            remove { if (Inner != null) Inner.TextChanged -= value; }
        }
    }

    // ================================================================
    //  下拉框: 自己画的圆角框 + 弹出列表
    //  (系统 ComboBox 在深色主题下是白底方块, 跟卡片格格不入, 所以重写了)
    //  Editable = true 时可以直接打字(扫到的 WiFi 只是候选)
    // ================================================================
    public class DropDown : Control
    {
        public class ItemList
        {
            readonly List<string> items;
            public ItemList(List<string> items) { this.items = items; }

            public int Count { get { return items.Count; } }
            public string this[int i] { get { return items[i]; } set { items[i] = value; } }

            public void Add(string s) { items.Add(s); }
            public void Add(object o) { items.Add(o == null ? "" : o.ToString()); }
            public void AddRange(object[] os)
            {
                if (os == null) return;
                foreach (var o in os) Add(o);
            }
            public void Clear() { items.Clear(); }
            public int IndexOf(string s) { return items.IndexOf(s); }
        }

        readonly List<string> items = new List<string>();
        readonly ItemList itemList;
        TextBox editor;
        bool hover, open, focused;
        int arrowW;
        PopupList pop;   // 展开在窗体里的候选列表(见 PopupList)

        public int MaxDropHeight = 240;

        public DropDown(int width)
        {
            itemList = new ItemList(items);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.CardSolid;
            Font = Fonts.UI;
            Width = Theme.Px(width);
            Height = Theme.Px(32);
            Margin = Theme.Pad(0, 0, 0, 10);
            TabStop = true;
            arrowW = Theme.Px(26);
        }

        public ItemList Items { get { return itemList; } }

        /// <summary>true = 可以直接打字(比如 WiFi 名称), false = 只能从列表里选。</summary>
        public bool Editable
        {
            get { return editor != null; }
            set
            {
                if (value && editor == null)
                {
                    editor = new TextBox
                    {
                        BorderStyle = BorderStyle.None,
                        Font = Fonts.UI,
                        BackColor = Theme.FieldBg,
                        ForeColor = Theme.Ink
                    };
                    editor.TextChanged += delegate { OnTextChanged(EventArgs.Empty); };
                    editor.LostFocus += delegate { focused = false; Invalidate(); };
                    editor.GotFocus += delegate { focused = true; Invalidate(); };
                    Controls.Add(editor);
                    Padding = Theme.Pad(11, 8, arrowW + 6, 8);
                }
                else if (!value && editor != null)
                {
                    string txt = editor.Text;
                    Controls.Remove(editor);
                    editor = null;
                    Padding = Padding.Empty;
                    Text = txt;
                }
                PerformLayout();
                Invalidate();
            }
        }

        int sel = -1;
        public int SelectedIndex
        {
            get { return sel; }
            set
            {
                int v = (value < -1 || value >= items.Count) ? -1 : value;
                if (sel == v) return;
                sel = v;
                if (editor == null) Invalidate();
                var h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public event EventHandler SelectedIndexChanged;

        public override string Text
        {
            get
            {
                if (editor != null) return editor.Text;
                return (sel >= 0 && sel < items.Count) ? items[sel] : "";
            }
            set
            {
                if (editor != null) { editor.Text = value == null ? "" : value; return; }
                int i = items.IndexOf(value == null ? "" : value);
                if (i >= 0) SelectedIndex = i;
                else Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 先把整块客户端填成不透明的 BackColor 再画。
            // 双缓冲的位图初始 alpha 全是 0, GDI 画文字时看到的是「透明底」,
            // ClearType 会画出黑边甚至糊成一团(2026-10-28 实测: 未选中的页签就是这样糊的)。
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.RoundRect(r, Theme.RField))
            {
                using (var b = new SolidBrush(Theme.FieldBg)) e.Graphics.FillPath(b, path);
                Color line = (open || focused) ? Theme.Accent
                           : (hover ? Theme.InkFaint : Theme.InputBorder);
                using (var p = new Pen(line)) e.Graphics.DrawPath(p, path);
            }

            if (editor == null)
            {
                string txt = (sel >= 0 && sel < items.Count) ? items[sel] : "";
                var tr = new Rectangle(Theme.Px(11), 0, Width - arrowW - Theme.Px(14), Height);
                TextRenderer.DrawText(e.Graphics, txt, Font, tr, Theme.Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            // 右端的小箭头
            int cx = Width - arrowW / 2 - Theme.Px(6);
            int cy = Height / 2;
            int w = Theme.Px(7), h = Theme.Px(4);
            using (var p = new Pen(hover || open ? Theme.Ink : Theme.InkDim, Math.Max(1.4f, Theme.Scale * 1.4f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                e.Graphics.DrawLines(p, new Point[] {
                    new Point(cx - w, cy - h / 2),
                    new Point(cx,     cy + h / 2),
                    new Point(cx + w, cy - h / 2)
                });
            }
        }

        /// <summary>主题换了以后调用: 刷新内嵌输入框的颜色并重绘。</summary>
        public void Restyle()
        {
            if (editor != null) { editor.BackColor = Theme.FieldBg; editor.ForeColor = Theme.Ink; }
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            // 这里**不能**开弹层。Control.WmMouseDown 处理完 OnMouseDown 之后会把
            // Capture 设回本控件(鼠标按下期间框架要抓鼠标), 而弹层在 Open() 里刚把
            // Capture 抢走 —— 于是弹层立刻收到「捕获丢失」→ OnMouseCaptureChanged
            // 判定成「点到框外」→ 当场关掉。用户看到的就是「点了完全没反应」。
            // 改成等 MouseUp（键已松开、Capture 记账结束）再开。
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (open) DropPopup();          // 再点一下同一个下拉 = 收起
            else OpenPopup();
        }

        protected override void OnGotFocus(EventArgs e) { focused = true; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { focused = false; Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys keyData) { return true; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down && items.Count > 0)
            {
                SelectedIndex = Math.Min(items.Count - 1, sel + 1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up && items.Count > 0)
            {
                SelectedIndex = sel <= 0 ? 0 : sel - 1;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter || (e.KeyCode == Keys.Down && e.Alt) || e.KeyCode == Keys.F4)
            {
                OpenPopup();
                e.Handled = true;
            }
        }

        /// <summary>
        /// 打开候选列表。
        /// 旧实现开的是独立无边框窗体: 它要 Show + Activate 才响应鼠标, 关它只能
        /// 靠 Deactivate, 但点 DropDown 自身并不会让弹层失活 —— 于是旧列表留在
        /// 屏幕上、再点就叠起来, 用起来就是「下拉卡住」。现在换成本窗体里的
        /// 子控件 PopupList: 打开时抓鼠标, 点外面/滚轮/回车/Esc 都能确定地关。
        /// </summary>
        void OpenPopup()
        {
            if (items.Count == 0) return;
            DropPopup();
            var host = FindForm();
            if (host == null) return;

            int rowH = Theme.Px(26);
            int rows = Math.Min(items.Count, 8);
            var list = new PopupList();
            list.Items = items.ToArray();
            list.Sel = sel;
            list.RowH = rowH;
            list.PageRows = rows;

            var here = host.PointToClient(PointToScreen(new Point(0, 0)));
            int h = rows * rowH + Theme.Px(8);
            int top = here.Y + Height + Theme.Px(2);
            int limit = host.ClientSize.Height - Theme.Px(4);
            if (top + h > limit)
            {
                int above = here.Y - h - Theme.Px(2);   // 翻到上面
                if (above >= Theme.Px(4)) top = above;
                else
                {
                    // 上下都放不下(窗口很小): 贴着底边, 行数减到放得下的最大值
                    int fit = (limit - (here.Y + Height) - Theme.Px(6)) / rowH;
                    if (fit < 3) fit = 3;
                    if (fit > items.Count) fit = items.Count;
                    list.PageRows = fit;
                    h = fit * rowH + Theme.Px(8);
                    top = Math.Max(Theme.Px(4), limit - h);
                }
            }
            list.Bounds = new Rectangle(here.X, top, Width, h);

            list.Committed += delegate(int i) { SelectedIndex = i; DropPopup(); };
            list.Dismissed += delegate { DropPopup(); };
            host.Controls.Add(list);
            list.BringToFront();
            pop = list;
            open = true;
            Invalidate();
            list.Open();
        }

        void DropPopup()
        {
            open = false;
            var p = pop;
            pop = null;
            if (p != null)
            {
                if (p.Parent != null) p.Parent.Controls.Remove(p);
                p.Dispose();
            }
            Invalidate();
        }
    }

    // ================================================================
    //  下拉弹出的候选列表: 本窗体里的一个子控件, 不是独立窗体
    //  独立窗体(Form)做弹层的三个坑, 表现都是「卡住」:
    //   1) 它要 Show + Activate 才吃鼠标, 而 Activate 会把本窗口的激活抢走;
    //   2) 关它只能靠 Deactivate, 可点 DropDown 自己不会让它失活, 旧弹层就
    //      赖在屏幕上, 再点就是两个叠着;
    //   3) 它不在本窗体的控件树里, 窗口移动/缩放/切主题时不会跟着走。
    //  现在用鼠标捕获(Capture)接管: 打开后所有鼠标消息都进这里, 「点在框外」
    //  就是关, 不依赖任何失去激活的时序。
    // ================================================================
    class PopupList : Control
    {
        public string[] Items = new string[0];
        public int Sel = -1;
        public int RowH = 26;
        public int PageRows = 8;

        public event Action<int> Committed;   // 选了第 i 项
        public event Action Dismissed;        // 没选, 关掉

        int hover = -1;
        int top;                              // 第一个可见行的下标
        bool closing;
        DateTime openedAt;                    // 刚打开的一小段时间内不把"捕获丢失"当点外框

        public PopupList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.FieldBg;
            Font = Fonts.UI;
            TabStop = true;
        }

        /// <summary>显示: 拿焦点 + 抓鼠标。
        /// 拿焦点才有键盘(↑↓/回车/Esc), 抓鼠标才知道"点到了框外"。</summary>
        public void Open()
        {
            if (Sel >= PageRows) top = Sel - PageRows + 1;
            if (top < 0) top = 0;
            Focus();
            openedAt = DateTime.Now;
            Invalidate();
            // 抓鼠标要推到这条鼠标消息处理完之后再做（BeginInvoke 排队到下一次消息循环）。
            // 同步抢 Capture 会被框架随后的记账抢回去, 弹层立刻自我关闭。
            BeginInvoke((Action)delegate
            {
                if (IsDisposed || closing) return;
                Capture = true;
            });
        }

        void Finish(bool commit)
        {
            if (closing) return;
            closing = true;
            Capture = false;
            if (commit) { var c = Committed; if (c != null && Sel >= 0) c(Sel); }
            else { var d = Dismissed; if (d != null) d(); }
        }

        int IndexAt(Point p)
        {
            int pad = Theme.Px(4);
            if (p.Y < pad) return -1;
            int i = top + (p.Y - pad) / RowH;
            return (i >= 0 && i < Items.Length) ? i : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.Location);
            if (i != hover) { hover = i; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = IndexAt(e.Location);
            if (i >= 0) { Sel = i; Finish(true); }
            else Finish(false);                  // 点在框外 = 关
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Items.Length <= PageRows) return;
            int t = top - Math.Sign(e.Delta);
            if (t < 0) t = 0;
            if (t > Items.Length - PageRows) t = Items.Length - PageRows;
            top = t;
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            // 抓着的鼠标没了 = 用户点到别处去了(或窗口失活)。
            // 刚打开的这一两百毫秒内不算: 那时 Capture 还在排队设置, 中间的丢失是记账噪声,
            // 把它当"点到框外"就会一点就没了。
            if (!Capture && !closing && (DateTime.Now - openedAt).TotalMilliseconds > 250) Finish(false);
        }

        protected override bool IsInputKey(Keys v) { return true; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Finish(false); return; }
            if (e.KeyCode == Keys.Enter) { e.Handled = true; Finish(true); return; }
            if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) return;
            e.Handled = true;
            int n = Items.Length;
            if (n == 0) return;
            bool down = e.KeyCode == Keys.Down;
            int i = Sel < 0 ? (down ? 0 : n - 1) : Sel + (down ? 1 : -1);
            if (i < 0) i = 0;
            if (i >= n) i = n - 1;
            Sel = i;
            if (Sel < top) top = Sel;
            if (Sel >= top + PageRows) top = Sel - PageRows + 1;
            hover = -1;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var rc = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var fill = new SolidBrush(Theme.FieldBg))
            using (var pen = new Pen(Theme.InputBorder))
            {
                g.FillRectangle(fill, rc);
                g.DrawRectangle(pen, rc);
            }

            int pad = Theme.Px(4);
            int pool = Items.Length - top;
            int shown = Math.Min(pool, (Height - pad * 2) / RowH);
            for (int k = 0; k < shown; k++)
            {
                int idx = top + k;
                var row = new Rectangle(Theme.Px(1), pad + k * RowH, Width - Theme.Px(2), RowH);
                bool isSel = idx == Sel;
                bool isHover = idx == hover;
                if (isSel || isHover)
                {
                    using (var b = new SolidBrush(isSel ? Theme.AccentSoft : Theme.Hover))
                        g.FillRectangle(b, row);
                }
                if (isSel)
                {
                    using (var b = new SolidBrush(Theme.Accent))
                        g.FillRectangle(b, new Rectangle(row.X, row.Y, Theme.Px(2), row.Height));
                }
                var tr = new Rectangle(row.X + Theme.Px(9), row.Y, row.Width - Theme.Px(18), row.Height);
                TextRenderer.DrawText(g, Items[idx], Font, tr,
                    isSel ? Theme.Accent : Theme.Ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // 还有更多项时, 右侧画一条很淡的滚动提示
            if (Items.Length > PageRows)
            {
                int trackX = Width - Theme.Px(4);
                int trackH = Height - pad * 2;
                int barH = Math.Max(Theme.Px(16), trackH * PageRows / Items.Length);
                int barY = pad + (trackH - barH) * top / Math.Max(1, Items.Length - PageRows);
                using (var b = new SolidBrush(Color.FromArgb(60, Theme.InkFaint)))
                    g.FillRectangle(b, new Rectangle(trackX, barY, Theme.Px(2), barH));
            }
        }
    }

    // ================================================================
    //  数字输入: 圆角框 + 右端加减, 也可以直接打字
    //  (系统 NumericUpDown 是灰底小方框 + 系统箭头, 深色下很跳)
    // ================================================================
    public class Stepper : Control
    {
        public int Minimum = 0;
        public int Maximum = 9999;

        int val;
        TextBox inner;
        int zoneW;
        int hoverZone;   // 0=无 1=减 2=加
        bool syncing;

        public Stepper(int width)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.CardSolid;
            Font = Fonts.UI;
            Width = Theme.Px(width);
            Height = Theme.Px(32);
            Margin = Theme.Pad(0, 0, 10, 10);
            zoneW = Theme.Px(22);

            inner = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = Fonts.UI,
                BackColor = Theme.FieldSolid,
                ForeColor = Theme.Ink,
                TextAlign = HorizontalAlignment.Center
            };
            inner.TextChanged += delegate
            {
                if (syncing) return;
                int v;
                if (int.TryParse(inner.Text.Trim(), out v)) { v = Clamp(v); if (v != val) { val = v; var h = ValueChanged; if (h != null) h(this, EventArgs.Empty); } }
            };
            inner.LostFocus += delegate { syncing = true; inner.Text = val.ToString(); syncing = false; Invalidate(); };
            inner.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; } };
            inner.MouseWheel += (s, e) =>
            {
                if (!Enabled) return;
                if (e.Delta > 0) Value = val + 1; else if (e.Delta < 0) Value = val - 1;
            };
            Controls.Add(inner);
        }

        int Clamp(int v) { return v < Minimum ? Minimum : (v > Maximum ? Maximum : v); }

        public int Value
        {
            get { return val; }
            set
            {
                int v = Clamp(value);
                if (v == val) { if (inner != null) { syncing = true; inner.Text = v.ToString(); syncing = false; } return; }
                val = v;
                if (inner != null) { syncing = true; inner.Text = v.ToString(); syncing = false; }
                Invalidate();
                var h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public event EventHandler ValueChanged;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (inner != null)
            {
                int w = Width - Theme.Px(11) - zoneW * 2 - Theme.Px(8);
                inner.SetBounds(Theme.Px(11), (Height - inner.PreferredHeight) / 2 + 2, Math.Max(Theme.Px(20), w), inner.PreferredHeight);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 先把整块客户端填成不透明的 BackColor 再画。
            // 双缓冲的位图初始 alpha 全是 0, GDI 画文字时看到的是「透明底」,
            // ClearType 会画出黑边甚至糊成一团(2026-10-28 实测: 未选中的页签就是这样糊的)。
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = Enabled ? Theme.FieldSolid : Theme.Disabled;
            Color bd = Enabled ? Theme.FieldBorder : Theme.BtnBorder;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.RoundRect(r, Theme.RField))
            {
                using (var b = new SolidBrush(bg)) e.Graphics.FillPath(b, path);
                using (var p = new Pen(bd)) e.Graphics.DrawPath(p, path);
            }

            // 右端两个按钮的分隔线
            int x0 = Width - zoneW * 2;
            using (var p = new Pen(Theme.CardBorder))
                e.Graphics.DrawLine(p, x0, Theme.Px(8), x0, Height - Theme.Px(8));
            using (var p = new Pen(Theme.CardBorder))
                e.Graphics.DrawLine(p, x0 + zoneW, Theme.Px(8), x0 + zoneW, Height - Theme.Px(8));

            if (hoverZone == 1)
            {
                using (var b = new SolidBrush(Theme.AccentSoft))
                using (var path = Theme.RoundRect(new Rectangle(x0 + 1, 2, zoneW - 2, Height - 5), Theme.RField - 3))
                    e.Graphics.FillPath(b, path);
            }
            else if (hoverZone == 2)
            {
                using (var b = new SolidBrush(Theme.AccentSoft))
                using (var path = Theme.RoundRect(new Rectangle(x0 + zoneW + 1, 2, zoneW - 1, Height - 5), Theme.RField - 3))
                    e.Graphics.FillPath(b, path);
            }

            float pen = Math.Max(1.4f, Theme.Scale * 1.4f);
            Color ink = Enabled ? Theme.InkDim : Theme.InkFaint;
            int cy = Height / 2, hw = Theme.Px(4);
            using (var p = new Pen(hoverZone == 1 ? Theme.Accent : ink, pen))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                int c1 = x0 + zoneW / 2;
                e.Graphics.DrawLine(p, c1 - hw, cy, c1 + hw, cy);
            }
            using (var p = new Pen(hoverZone == 2 ? Theme.Accent : ink, pen))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                int c2 = x0 + zoneW + zoneW / 2;
                e.Graphics.DrawLine(p, c2 - hw, cy, c2 + hw, cy);
                e.Graphics.DrawLine(p, c2, cy - hw, c2, cy + hw);
            }
        }

        int ZoneAt(Point p)
        {
            int x0 = Width - zoneW * 2;
            if (p.X < x0) return 0;
            return p.X < x0 + zoneW ? 1 : 2;
        }

        /// <summary>主题换了以后调用。</summary>
        public void Restyle()
        {
            if (inner != null)
            {
                inner.BackColor = Enabled ? Theme.FieldSolid : Theme.Disabled;
                inner.ForeColor = Enabled ? Theme.Ink : Theme.DisabledInk;
            }
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Restyle();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled) return;
            if (e.Delta > 0) Value = val + 1; else if (e.Delta < 0) Value = val - 1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int z = ZoneAt(e.Location);
            if (z != hoverZone) { hoverZone = z; Cursor = z == 0 ? Cursors.Default : Cursors.Hand; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverZone != 0) { hoverZone = 0; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int z = ZoneAt(e.Location);
            if (z == 1) Value = val - 1;
            else if (z == 2) Value = val + 1;
            else { if (inner != null) inner.Focus(); }
        }
    }

    // ================================================================
    //  圆角按钮: Primary(实心强调) / 普通(描边) / Segment(页签)
    // ================================================================
    public class Win11Button : Button
    {
        public bool Primary = false;
        public bool Segment = false;
        public bool Selected = false;
        /// <summary>危险动作（如「卸载」）：平时与普通按钮一样，只有鼠标悬停时字和描边变 Theme.Err。</summary>
        public bool DangerOnHover = false;
        public bool Secondary = false;
        public bool Subtle = false;
        bool hover, down;

        public Win11Button()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.CardSolid;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Font = Fonts.UI;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // 8 个按钮要挤进一排, 单个按钮的内边距和最小宽度都得收一点:
            // 原来 Px(16) 左右内边距 + Px(84) 最小宽, 8 个排下来 1214 设备像素, 窗口被迫变宽。
            MinimumSize = new Size(Theme.Px(68), Theme.Px(30));
            Padding = Theme.Pad(12, 0, 12, 0);
            Margin = Theme.Pad(0, 0, 8, 0);
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 先把整块客户端填成不透明的 BackColor 再画。
            // 双缓冲的位图初始 alpha 全是 0, GDI 画文字时看到的是「透明底」,
            // ClearType 会画出黑边甚至糊成一团(2026-10-28 实测: 未选中的页签就是这样糊的)。
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill, line, ink;
            if (Segment)
            {
                // 页签: 选中 = 淡强调底 + 强调字; 未选 = 透明底 + 一圈很淡的边
                // (完全不给边的话, 未选中的页签看起来就是三个字, 用户不知道能点)
                fill = Selected ? Theme.AccentSoft : (hover ? Theme.BtnBg : Color.Transparent);
                line = Selected ? Color.FromArgb(90, Theme.Accent)
                     : (hover ? Theme.InputBorder : Color.FromArgb(60, Theme.InputBorder));
                ink = Selected ? Theme.Accent : (hover ? Theme.Ink : Theme.InkDim);
            }
            else if (Primary)
            {
                fill = down ? Theme.AccentDown : (hover ? Theme.AccentHover : Theme.Accent);
                line = fill;
                ink = Theme.AccentInk;
            }
            else if (Subtle)
            {
                fill = down ? Theme.Down : (hover ? Theme.BtnHover : BackColor);
                line = Color.FromArgb(0, 0, 0, 0);
                ink = hover ? Theme.Ink : Theme.InkDim;
                if (DangerOnHover && hover) { line = Theme.Err; ink = Theme.Err; }
            }
            else
            {
                // Secondary / 默认普通按钮: 微底色 + 明确描边
                fill = down ? Theme.Down : (hover ? Theme.BtnHover : Theme.BtnSolid);
                line = hover ? Theme.Accent : Theme.BtnBorder;
                ink = Theme.Ink;
                if (DangerOnHover && hover) { line = Theme.Err; ink = Theme.Err; }
            }

            if (!Enabled)
            {
                // 实色，不用半透明。半透明填色会让 GDI 在混合底上画 ClearType 糊字（§22.7 老坑）。
                fill = Primary ? Theme.DisabledOn : Theme.Disabled;
                line = Primary ? Theme.DisabledOn : Theme.BtnBorder;
                ink = Theme.DisabledInk;
            }

            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (fill.A > 0 || line.A > 0)
            {
                using (var path = Theme.RoundRect(r, Segment ? Theme.Px(8) : Theme.RBtn))
                {
                    if (fill.A > 0) using (var b = new SolidBrush(fill)) e.Graphics.FillPath(b, path);
                    if (line.A > 0) using (var p = new Pen(line)) e.Graphics.DrawPath(p, path);
                }
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, r, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // ================================================================
    //  程序图标 / 托盘图标
    //  圆角方块底 + 白色 WiFi 弧, 换底色就是不同状态
    //  绿色 = 程序图标(跟 EXE 图标一致)
    //  蓝色 = 托盘·已连上校园网
    //  红色 = 托盘·未连上
    // ================================================================
    public static class AppIcon
    {
        public static readonly Color Green = Color.FromArgb(0x16, 0xA3, 0x4A);
        public static readonly Color Blue  = Color.FromArgb(0x00, 0x78, 0xD4);
        public static readonly Color Red   = Color.FromArgb(0xD1, 0x34, 0x38);

        // 缓存的是**像素字节**, 不是 Icon 对象。
        // 以前缓存 Icon 并让窗口和托盘共用同一个实例: HICON 只有一份, 谁先被销毁谁就把图标
        // 抽走, 于是任务栏/托盘里会出现"图标不见了"。每次用都从字节新建一个自己拥有的 Icon。
        static readonly Dictionary<int, byte[]> cache = new Dictionary<int, byte[]>();

        public static Icon Get(Color bg)
        {
            int k = bg.ToArgb();
            byte[] bytes;
            if (!cache.TryGetValue(k, out bytes))
            {
                bytes = BuildBytes(bg, 32);
                cache[k] = bytes;
            }
            return new Icon(new System.IO.MemoryStream(bytes));
        }

        static byte[] BuildBytes(Color bg, int size)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                int rad = Math.Max(2, (int)(size * 0.18));
                int d = rad * 2;
                using (var path = new GraphicsPath())
                {
                    path.AddArc(0, 0, d, d, 180, 90);
                    path.AddArc(size - d - 1, 0, d, d, 270, 90);
                    path.AddArc(size - d - 1, size - d - 1, d, d, 0, 90);
                    path.AddArc(0, size - d - 1, d, d, 90, 90);
                    path.CloseFigure();
                    using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                }

                float cx = size / 2f;
                float cy = size * 0.76f;
                using (var pen = new Pen(Color.White, Math.Max(1f, size * 0.095f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    foreach (float rr in new float[] { 0.17f, 0.31f, 0.45f })
                    {
                        float dd = size * rr * 2f;
                        g.DrawArc(pen, cx - dd / 2f, cy - dd / 2f, dd, dd, 205, 130);
                    }
                }
                float dr = size * 0.085f;
                using (var b = new SolidBrush(Color.White))
                    g.FillEllipse(b, cx - dr, cy - dr, dr * 2, dr * 2);
            }

            using (var ms = new System.IO.MemoryStream())
            {
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                byte[] png = ms.ToArray();
                return PngToIco(png, size);
            }
        }

        /// <summary>把 32x32 PNG 包成最小可用的 .ico(Vista+ 支持 PNG 压缩的图标项)。</summary>
        static byte[] PngToIco(byte[] png, int size)
        {
            using (var ms = new System.IO.MemoryStream())
            using (var w = new System.IO.BinaryWriter(ms))
            {
                w.Write((ushort)0);      // reserved
                w.Write((ushort)1);      // type = icon
                w.Write((ushort)1);      // count
                w.Write((byte)(size >= 256 ? 0 : size));
                w.Write((byte)(size >= 256 ? 0 : size));
                w.Write((byte)0);        // palette
                w.Write((byte)0);        // reserved
                w.Write((ushort)1);      // planes
                w.Write((ushort)32);     // bpp
                w.Write((uint)png.Length);
                w.Write((uint)22);       // offset
                w.Write(png);
                w.Flush();
                return ms.ToArray();
            }
        }
    }

    // ================================================================
    //  状态胶囊: Ok / Warn / Err / Neutral 四种语义色, 不透明底
    // ================================================================
    public enum BadgeKind { Ok, Warn, Err, Neutral }

    public class StatusBadge : Control
    {
        BadgeKind kind = BadgeKind.Neutral;
        public bool ShowDot = true;

        public StatusBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.CardSolid;
            Font = Fonts.UI;
            AutoSize = false;
            Size = new Size(Theme.Px(64), Theme.Px(24));
        }

        public void SetBadge(string text, BadgeKind k)
        {
            kind = k;
            Text = text == null ? "" : text;
            Size = MeasureBadge();
            Invalidate();
        }

        Size MeasureBadge()
        {
            Size sz = TextRenderer.MeasureText(Text == null ? "" : Text, Font);
            int dot = ShowDot ? Theme.Px(14) : Theme.Px(4);
            return new Size(sz.Width + dot + Theme.Px(18), Math.Max(sz.Height + Theme.Px(6), Theme.Px(24)));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Size = MeasureBadge(); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Size = MeasureBadge(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color back, fore;
            if (kind == BadgeKind.Ok) { back = Theme.OkBg; fore = Theme.Ok; }
            else if (kind == BadgeKind.Warn) { back = Theme.WarnBg; fore = Theme.Warn; }
            else if (kind == BadgeKind.Err) { back = Theme.ErrBg; fore = Theme.Err; }
            else { back = Theme.PillSubtle; fore = Theme.InkDim; }
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Theme.RoundRect(r, Theme.Px(Theme.RPill)))
            using (SolidBrush b = new SolidBrush(back))
                e.Graphics.FillPath(b, path);
            int x = Theme.Px(8);
            if (ShowDot)
            {
                int d = Theme.Px(6);
                using (SolidBrush db = new SolidBrush(kind == BadgeKind.Neutral ? Theme.InkFaint : fore))
                    e.Graphics.FillEllipse(db, x, (Height - d) / 2, d, d);
                x += d + Theme.Px(5);
            }
            TextRenderer.DrawText(e.Graphics, Text == null ? "" : Text, Font,
                new Rectangle(x, 0, Width - x - Theme.Px(4), Height), fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // ================================================================
    //  自绘垂直滚动条: 8px 宽, 轨道/滑块随主题切换, 不依赖系统滚动条
    // ================================================================
    public class CustomScrollBar : Control
    {
        public int Maximum = 0;
        public int Value = 0;
        public int LargeChange = 1;
        public event EventHandler ValueChanged;
        bool hover, dragging;
        int dragOffset;

        public CustomScrollBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.CardSolid;
            Cursor = Cursors.Hand;
        }

        int TrackTop { get { return Theme.Px(2); } }

        int ThumbHeight()
        {
            int track = Math.Max(1, Height - Theme.Px(4));
            if (Maximum <= 0) return track;
            long total = (long)Maximum + Math.Max(1, LargeChange);
            long h = (long)track * Math.Max(1, LargeChange) / Math.Max(1, total);
            int minH = Theme.Px(26);
            if (h < minH) h = minH;
            if (h > track) h = track;
            return (int)h;
        }

        int ThumbTop()
        {
            int track = Math.Max(1, Height - Theme.Px(4));
            int h = ThumbHeight();
            int span = Math.Max(1, track - h);
            int v = Math.Max(0, Math.Min(Value, Maximum));
            return TrackTop + (int)((long)span * v / Math.Max(1, Maximum));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int x = Math.Max(1, Theme.Px(1));
            int w = Math.Max(Theme.Px(4), Width - Theme.Px(2));
            int track = Math.Max(1, Height - Theme.Px(4));
            using (GraphicsPath tp = Theme.RoundRect(new Rectangle(x, TrackTop, w, track), w / 2))
            using (SolidBrush tb = new SolidBrush(Theme.ScrollTrack))
                e.Graphics.FillPath(tb, tp);
            int top = ThumbTop();
            int h = ThumbHeight();
            using (GraphicsPath path = Theme.RoundRect(new Rectangle(x, top, w, h), w / 2))
            using (SolidBrush b = new SolidBrush((hover || dragging) ? Theme.ScrollThumbHover : Theme.ScrollThumb))
                e.Graphics.FillPath(b, path);
        }

        void SetFromThumbTop(int top)
        {
            int track = Math.Max(1, Height - Theme.Px(4));
            int h = ThumbHeight();
            int span = Math.Max(1, track - h);
            int y = Math.Max(0, Math.Min(span, top - TrackTop));
            int v = Maximum <= 0 ? 0 : (int)Math.Round((double)y / span * Maximum);
            if (v != Value)
            {
                Value = v;
                Invalidate();
                EventHandler h2 = ValueChanged;
                if (h2 != null) h2(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int top = ThumbTop();
            int h = ThumbHeight();
            if (e.Y >= top && e.Y <= top + h) dragOffset = e.Y - top;
            else { dragOffset = h / 2; SetFromThumbTop(e.Y - dragOffset); }
            dragging = true;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) SetFromThumbTop(e.Y - dragOffset);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Capture = false;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Maximum <= 0) return;
            int step = Math.Max(1, LargeChange / 3);
            int v = Value + (e.Delta > 0 ? -step : step);
            if (v < 0) v = 0;
            if (v > Maximum) v = Maximum;
            if (v != Value)
            {
                Value = v;
                Invalidate();
                EventHandler h2 = ValueChanged;
                if (h2 != null) h2(this, EventArgs.Empty);
            }
        }
    }

    // ================================================================
    //  自绘勾选框: 圆角方框 + 强调色勾, 文字用 TextRenderer 垂直居中
    // ================================================================
    public class Win11CheckBox : CheckBox
    {
        public Win11CheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Font = Fonts.UI;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int box = Theme.Px(16);
            int y = (Height - box) / 2;
            Rectangle r = new Rectangle(Theme.Px(1), y, box, box);
            Color fill = Checked ? Theme.Accent : Theme.FieldSolid;
            Color border = Checked ? Theme.Accent : (Focused ? Theme.FieldFocusBorder : Theme.BtnBorder);
            if (!Enabled) { fill = Theme.Disabled; border = Theme.BtnBorder; }
            using (GraphicsPath path = Theme.RoundRect(r, Theme.Px(4)))
            {
                using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, path);
                using (Pen p = new Pen(border, Math.Max(1f, Theme.Scale))) e.Graphics.DrawPath(p, path);
            }
            if (Checked)
            {
                using (Pen p = new Pen(Enabled ? Theme.AccentInk : Theme.DisabledInk, Math.Max(1.6f, Theme.Scale * 1.6f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    int x0 = r.X + Theme.Px(3);
                    int x1 = r.X + Theme.Px(6);
                    int x2 = r.Right - Theme.Px(3);
                    int cy = r.Y + box / 2;
                    e.Graphics.DrawLines(p, new Point[]
                    {
                        new Point(x0, cy),
                        new Point(x1, cy + Theme.Px(3)),
                        new Point(x2, cy - Theme.Px(4))
                    });
                }
            }
            Color ink = Enabled ? Theme.Ink : Theme.DisabledInk;
            int tx = box + Theme.Px(10);
            TextRenderer.DrawText(e.Graphics, Text, Font,
                new Rectangle(tx, 0, Math.Max(1, Width - tx), Height), ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // ================================================================
    //  右键/更多菜单渲染器: 跟随 Theme 的深浅色, 不用系统白底黑字
    // ================================================================
    public class Win11MenuRenderer : ToolStripProfessionalRenderer
    {
        public Win11MenuRenderer() : base(new Win11MenuColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Theme.CardSolid);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (Pen p = new Pen(Theme.BtnBorder))
                e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Rectangle r = new Rectangle(4, 0, e.Item.Width - 8, e.Item.Height - 1);
            Color fill = e.Item.Selected ? Theme.BtnHover : Theme.CardSolid;
            using (SolidBrush b = new SolidBrush(fill))
                e.Graphics.FillRectangle(b, r);
            if (e.Item.Selected)
            {
                using (Pen p = new Pen(Theme.Accent, Math.Max(2f, Theme.Scale * 2f)))
                    e.Graphics.DrawLine(p, 4, 4, 4, r.Bottom - 4);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled) e.TextColor = Theme.DisabledInk;
            else if (e.Item.Selected) e.TextColor = Theme.Ink;
            else e.TextColor = Theme.InkDim;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (Pen p = new Pen(Theme.CardBorder))
                e.Graphics.DrawLine(p, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
        }
    }

    public class Win11MenuColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder { get { return Theme.BtnBorder; } }
        public override Color MenuItemBorder { get { return Theme.BtnHover; } }
        public override Color MenuItemSelected { get { return Theme.BtnHover; } }
        public override Color ToolStripDropDownBackground { get { return Theme.CardSolid; } }
        public override Color ImageMarginGradientBegin { get { return Theme.CardSolid; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.CardSolid; } }
        public override Color ImageMarginGradientEnd { get { return Theme.CardSolid; } }
    }
}
