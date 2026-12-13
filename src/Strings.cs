using System;
using System.Globalization;

namespace NetSpeedFloat
{
    /// <summary>UI language. Only these two are supported.</summary>
    public enum UiLanguage
    {
        Chinese = 0,
        English = 1
    }

    /// <summary>
    /// Every user-visible string in both languages. Each property holds the Chinese and the
    /// English text side by side, so a missing translation is a compile error, not a runtime
    /// fallback. Technical log messages stay in English.
    /// </summary>
    internal static class Strings
    {
        private static UiLanguage _language = UiLanguage.Chinese;

        public static UiLanguage Language
        {
            get { return _language; }
        }

        public static void SetLanguage(UiLanguage language)
        {
            _language = language;
        }

        /// <summary>Chinese when the OS UI language is Chinese, English otherwise.</summary>
        public static UiLanguage SystemDefault()
        {
            try
            {
                return string.Equals(
                    CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
                    "zh",
                    StringComparison.OrdinalIgnoreCase)
                    ? UiLanguage.Chinese
                    : UiLanguage.English;
            }
            catch
            {
                return UiLanguage.Chinese;
            }
        }

        public static string Format(string pattern, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, pattern, args);
        }

        private static string L(string zh, string en)
        {
            return _language == UiLanguage.English ? en : zh;
        }

        // ---------------------------------------------------------------- menu

        public static string MenuHide { get { return L("隐藏悬浮窗（Ctrl+Alt+H）", "Hide widget (Ctrl+Alt+H)"); } }
        public static string MenuShow { get { return L("显示悬浮窗（Ctrl+Alt+H）", "Show widget (Ctrl+Alt+H)"); } }
        public static string MenuRows { get { return L("网速行设置…", "Row settings…"); } }

        public static string MenuRowsTip
        {
            get { return L("每行的网卡、别名、背景波浪与顺序；顶部整体区开关", "Adapters, alias, wave and order per row; overall block switch"); }
        }

        public static string MenuAppearance { get { return L("外观设置…", "Appearance…"); } }

        public static string MenuAppearanceTip
        {
            get { return L("背景透明度、文字透明度与整体大小", "Panel opacity, text opacity and overall size"); }
        }

        /// <summary>
        /// The language submenu title is written in the *other* language: a Chinese UI shows
        /// "language", an English UI shows "语言". The entries inside are always 中文 / English.
        /// </summary>
        public static string MenuLanguage
        {
            get { return _language == UiLanguage.Chinese ? "language" : "语言"; }
        }

        public static string LanguageMenuTip
        {
            get { return L("切换界面语言", "Switch the UI language"); }
        }

        public static string LanguageChinese { get { return "中文"; } }
        public static string LanguageEnglish { get { return "English"; } }

        public static string MenuResetSize { get { return L("恢复默认大小", "Reset size"); } }
        public static string MenuLock { get { return L("鼠标穿透（Ctrl+Alt+L 切换）", "Click-through (Ctrl+Alt+L)"); } }
        public static string MenuUnlock { get { return L("解除鼠标穿透（Ctrl+Alt+L）", "Disable click-through (Ctrl+Alt+L)"); } }
        public static string MenuTopMost { get { return L("始终置顶", "Always on top"); } }
        public static string MenuAutoStart { get { return L("开机启动", "Start with Windows"); } }
        public static string MenuResetPosition { get { return L("重置位置", "Reset position"); } }
        public static string MenuExit { get { return L("退出", "Exit"); } }

        // ---------------------------------------------------------------- tray and balloons

        public static string TrayName { get { return L("网速浮窗", "NetSpeedFloat"); } }
        public static string TrayNoAdapters { get { return L("网速浮窗：未选择网卡", "NetSpeedFloat: no adapters"); } }
        public static string TrayReadFailed { get { return L("网速浮窗：读取失败", "NetSpeedFloat: read failed"); } }

        public static string BalloonLockedTitle { get { return L("已开启鼠标穿透", "Click-through enabled"); } }

        public static string BalloonLockedText
        {
            get
            {
                return L(
                    "悬浮窗现在不响应鼠标。按 Ctrl+Alt+L，或右键托盘图标选“解除鼠标穿透”即可恢复。",
                    "The widget ignores the mouse now. Press Ctrl+Alt+L, or right-click the tray icon and choose Disable click-through.");
            }
        }

        public static string BalloonUnlockedTitle { get { return L("已解除鼠标穿透", "Click-through disabled"); } }

        public static string BalloonUnlockedText
        {
            get { return L("现在可以拖动、拉伸和右键设置浮窗。", "You can drag, resize and right-click the widget again."); }
        }

        public static string MessageBoxTitle { get { return L("网速浮窗", "NetSpeedFloat"); } }
        public static string AutoStartFailed { get { return L("无法修改开机启动：", "Cannot change autostart:"); } }

        // ---------------------------------------------------------------- widget content

        public static string TotalPrefix { get { return L("总", "Total"); } }
        public static string ReadFailed { get { return L("读取失败", "Read failed"); } }

        // ---------------------------------------------------------------- row labels

        public static string AllAdapters { get { return L("全部网卡", "All adapters"); } }
        public static string NoAdapters { get { return L("未选择网卡", "No adapters"); } }
        public static string UnknownAdapter { get { return L("未知网卡", "Unknown adapter"); } }
        public static string AdapterCount { get { return L("{0} 张网卡", "{0} adapters"); } }
        public static string NoneSelected { get { return L("未选择", "None"); } }
        public static string ListSeparator { get { return L("、", ", "); } }
        public static string RemovedAdapter { get { return L("（已移除）{0}", "(removed) {0}"); } }
        public static string AutoPrefix { get { return L("（自动）{0}", "(auto) {0}"); } }
        public static string Yes { get { return L("是", "Yes"); } }
        public static string No { get { return L("否", "No"); } }

        // ---------------------------------------------------------------- row settings dialog

        public static string RowsTitle { get { return L("网速行设置", "Row settings"); } }
        public static string RowsListHint { get { return L("行（从上到下即显示顺序）", "Rows (top to bottom is the display order)"); } }
        public static string ColumnAlias { get { return L("别名", "Alias"); } }
        public static string ColumnAdapters { get { return L("网卡", "Adapters"); } }
        public static string ColumnGraph { get { return L("趋势图", "Graph"); } }
        public static string AddRow { get { return L("添加行", "Add row"); } }
        public static string DeleteRow { get { return L("删除行", "Delete row"); } }
        public static string MoveUp { get { return L("上移", "Move up"); } }
        public static string MoveDown { get { return L("下移", "Move down"); } }
        public static string AliasCaption { get { return L("别名（留空则自动命名）", "Alias (empty = automatic)"); } }

        public static string AutoAllAdapters
        {
            get { return L("自动包含全部网卡（含以后新增）", "Include all adapters (incl. new)"); }
        }

        public static string ShowRowGraph { get { return L("显示这一行的背景波浪", "Show this row's background wave"); } }

        public static string RowsHint
        {
            get { return L("最多 {0} 行；别名留空则自动命名。", "Up to {0} rows; an empty alias is named automatically."); }
        }

        public static string ShowOverallGraph
        {
            get { return L("顶部显示整体速度（总速 + 背景波浪）", "Show overall speed on top (total + background wave)"); }
        }

        public static string TooManyRows { get { return L("最多只能添加 {0} 行。", "You can add at most {0} rows."); } }

        // ---------------------------------------------------------------- appearance dialog

        public static string AppearanceTitle { get { return L("外观设置", "Appearance"); } }
        public static string AppearanceHeading { get { return L("浮窗外观", "Widget appearance"); } }
        public static string PanelOpacity { get { return L("界面不透明度", "Panel opacity"); } }
        public static string TextOpacity { get { return L("文字不透明度", "Text opacity"); } }
        public static string OverallSize { get { return L("整体大小", "Overall size"); } }

        public static string AppearanceHint
        {
            get
            {
                return L(
                    "两个透明度互不影响：0% 为完全透明，100% 为不透明。" + Environment.NewLine +
                    "数字背后的衬底跟着界面不透明度一起变淡；文字颜色按悬浮窗背后的明暗自动切换（浅色背景用深色字）。",
                    "The two opacities are independent: 0% is invisible, 100% is opaque." + Environment.NewLine +
                    "The plate behind the numbers fades with the panel, and the text colour follows the backdrop (dark text on light backgrounds).");
            }
        }

        public static string ResetDefaults { get { return L("恢复默认", "Reset"); } }

        // ---------------------------------------------------------------- shared dialog buttons

        public static string Cancel { get { return L("取消", "Cancel"); } }
        public static string OK { get { return L("确定", "OK"); } }
    }
}
