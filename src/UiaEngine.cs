using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AntigravityAutoCompact
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION U;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public MOUSEINPUT mi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_CHAR = 0x0102;
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;

        public static List<IntPtr> FindRenderWidgetHosts(IntPtr parent, int screenX, int screenY)
        {
            var matched = new List<IntPtr>();
            var fallback = new List<IntPtr>();
            try
            {
                EnumChildWindows(parent, (h, l) =>
                {
                    if (!IsWindowVisible(h)) return true;
                    var sb = new StringBuilder(128);
                    GetClassName(h, sb, sb.Capacity);
                    if (sb.ToString().IndexOf("RenderWidgetHost", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        RECT r;
                        if (GetWindowRect(h, out r) && screenX >= r.Left && screenX <= r.Right && screenY >= r.Top && screenY <= r.Bottom)
                            matched.Add(h);
                        else
                            fallback.Add(h);
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            // Reverse so the deepest/topmost matching RenderWidgetHost is tried first
            matched.Reverse();
            fallback.Reverse();
            var result = new List<IntPtr>(matched);
            result.AddRange(fallback);
            if (parent != IntPtr.Zero && !result.Contains(parent))
                result.Add(parent);
            return result;
        }

        public static void PostClickAt(IntPtr targetHwnd, int screenX, int screenY)
        {
            if (targetHwnd == IntPtr.Zero) return;
            POINT pt = new POINT { X = screenX, Y = screenY };
            ScreenToClient(targetHwnd, ref pt);
            IntPtr lParam = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
            PostMessage(targetHwnd, WM_LBUTTONDOWN, (IntPtr)1, lParam);
            Thread.Sleep(20);
            PostMessage(targetHwnd, WM_LBUTTONUP, IntPtr.Zero, lParam);
        }

        public static void PostTypeUnicode(IntPtr targetHwnd, string text, int delayMs)
        {
            if (targetHwnd == IntPtr.Zero || string.IsNullOrEmpty(text)) return;
            int step = delayMs > 0 ? delayMs : 6;
            foreach (char c in text)
            {
                PostMessage(targetHwnd, WM_CHAR, (IntPtr)c, (IntPtr)1);
                Thread.Sleep(step);
            }
        }

        public static void PostKey(IntPtr targetHwnd, ushort vk, ushort scan)
        {
            if (targetHwnd == IntPtr.Zero) return;
            uint downLp = ((uint)scan << 16) | 1u;
            uint upLp = ((uint)scan << 16) | 1u | 0xC0000000u;
            PostMessage(targetHwnd, WM_KEYDOWN, (IntPtr)vk, (IntPtr)unchecked((int)downLp));
            Thread.Sleep(20);
            PostMessage(targetHwnd, WM_KEYUP, (IntPtr)vk, (IntPtr)unchecked((int)upLp));
        }

        public static bool ForceForeground(IntPtr target)
        {
            if (target == IntPtr.Zero) return false;
            if (GetForegroundWindow() == target) return true;
            uint curTid = GetCurrentThreadId();
            uint fgPid;
            IntPtr fg = GetForegroundWindow();
            uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out fgPid) : 0;
            bool attached = false;
            if (fgTid != 0 && fgTid != curTid)
                attached = AttachThreadInput(curTid, fgTid, true);
            try
            {
                if (IsIconic(target)) ShowWindow(target, 9);
                BringWindowToTop(target);
                SetForegroundWindow(target);
            }
            finally
            {
                if (attached) AttachThreadInput(curTid, fgTid, false);
            }
            return GetForegroundWindow() == target;
        }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        public static void EnableDpiAwareness()
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        public static void ClickAt(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(25);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(20);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        }

        public static void TypeUnicode(string text, int delayMs)
        {
            if (string.IsNullOrEmpty(text)) return;
            int cbSize = Marshal.SizeOf(typeof(INPUT));
            if (delayMs <= 0)
            {
                var batch = new INPUT[text.Length * 2];
                for (int i = 0; i < text.Length; i++)
                {
                    ushort scan = (ushort)text[i];
                    batch[i * 2].type = 1;
                    batch[i * 2].U.ki.wScan = scan;
                    batch[i * 2].U.ki.dwFlags = 0x0004;
                    batch[i * 2 + 1].type = 1;
                    batch[i * 2 + 1].U.ki.wScan = scan;
                    batch[i * 2 + 1].U.ki.dwFlags = 0x0004 | 0x0002;
                }
                SendInput((uint)batch.Length, batch, cbSize);
                return;
            }
            foreach (char c in text)
            {
                var inp = new INPUT[2];
                inp[0].type = 1;
                inp[0].U.ki.wScan = (ushort)c;
                inp[0].U.ki.dwFlags = 0x0004;
                inp[1].type = 1;
                inp[1].U.ki.wScan = (ushort)c;
                inp[1].U.ki.dwFlags = 0x0004 | 0x0002;
                SendInput(2, inp, cbSize);
                Thread.Sleep(delayMs);
            }
        }
    }

    internal sealed class SidebarEntry
    {
        public string Title;
        public string Project;
        public AutomationElement Element;
    }

    internal sealed class SidebarInfo
    {
        public string Title;
        public string Project;
    }

    internal static class UiaEngine
    {
        private static readonly Regex CidUrlRegex = new Regex(@"/c/([0-9a-fA-F\-]{36})(?:[?#]|$)", RegexOptions.Compiled);
        private static readonly Regex ProjectSuffixRegex = new Regex(@",\s*(这台电脑|這台電腦|This computer|Local).*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ProjectOptsRegex = new Regex(@"^(项目选项|專案選項|Project options)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex StandaloneSecRegex = new Regex(@"^(对话|對話|Conversations|Other conversations|其他对话|其他對話)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InputNameRegex = new Regex(@"消息输入框|訊息輸入框|Message|Ask anything|Chat input", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InputSendBtnRegex = new Regex(@"发送|傳送|Send|提交|Submit|队列|佇列|Queue|排队|排隊", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InputSendExcludeRegex = new Regex(@"立即|马上|馬上|强制|強制|立刻|now|immediately|模型|model|取消|cancel|停止|stop|语音|語音|voice|上下文|context|权限|權限|permission", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ForceBtnRegex = new Regex(@"立即发送|立即傳送|马上发送|馬上傳送|强制发送|強制傳送|立刻发送|立刻傳送|立即提交|Send now|Send immediately|^发送$|^傳送$|^Send$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ExplicitForceBtnRegex = new Regex(@"立即发送|立即傳送|马上发送|馬上傳送|强制发送|強制傳送|立刻发送|立刻傳送|立即提交|Send now|Send immediately", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex QueuedBannerRegex = new Regex(@"排队消息|排隊訊息|Queued", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SlashSplitRegex = new Regex(@"^(/\S+)\s+(.+)$", RegexOptions.Compiled);

        private static Process FindAntigravityProcess()
        {
            foreach (var p in Process.GetProcessesByName("Antigravity"))
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero) return p;
                }
                catch { }
            }
            return null;
        }

        public static Dictionary<string, SidebarInfo> GetSidebarInfoMap()
        {
            var map = new Dictionary<string, SidebarInfo>(StringComparer.OrdinalIgnoreCase);
            Process proc = FindAntigravityProcess();
            if (proc == null) return map;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(proc.MainWindowHandle);
                var links = GetSidebarLinks(root);
                foreach (var kv in links)
                    map[kv.Key] = new SidebarInfo { Title = kv.Value.Title, Project = kv.Value.Project };
            }
            catch { }
            return map;
        }

        private static Dictionary<string, SidebarEntry> GetSidebarLinks(AutomationElement root)
        {
            var result = new Dictionary<string, SidebarEntry>(StringComparer.OrdinalIgnoreCase);
            var orCond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
            var cr = new CacheRequest();
            cr.Add(AutomationElement.ControlTypeProperty);
            cr.Add(AutomationElement.NameProperty);
            cr.Add(ValuePattern.Pattern);
            cr.Add(ValuePattern.ValueProperty);
            cr.TreeScope = TreeScope.Element;

            var items = new List<AutomationElement>();
            using (cr.Activate())
            {
                AutomationElementCollection found = root.FindAll(TreeScope.Descendants, orCond);
                foreach (AutomationElement el in found) items.Add(el);
            }

            string curProject = "";
            for (int i = 0; i < items.Count; i++)
            {
                AutomationElement el = items[i];
                try
                {
                    ControlType ct = el.Cached.ControlType;
                    string name = (el.Cached.Name ?? "").Trim();
                    if (ct == ControlType.Button)
                    {
                        if (StandaloneSecRegex.IsMatch(name))
                        {
                            curProject = "";
                            continue;
                        }
                        // A project header button is immediately followed by "项目选项" / "Project options" button
                        if (i + 1 < items.Count && items[i + 1].Cached.ControlType == ControlType.Button)
                        {
                            string nextName = (items[i + 1].Cached.Name ?? "").Trim();
                            if (ProjectOptsRegex.IsMatch(nextName) && name.Length > 0)
                            {
                                curProject = ProjectSuffixRegex.Replace(name, "").Trim();
                                continue;
                            }
                        }
                        continue;
                    }

                    object pat;
                    if (!el.TryGetCachedPattern(ValuePattern.Pattern, out pat)) continue;
                    string val = ((ValuePattern)pat).Cached.Value;
                    if (string.IsNullOrEmpty(val)) continue;
                    Match m = CidUrlRegex.Match(val);
                    if (!m.Success) continue;
                    string id = m.Groups[1].Value.ToLowerInvariant();
                    result[id] = new SidebarEntry
                    {
                        Title = name,
                        Project = curProject,
                        Element = el
                    };
                }
                catch { }
            }
            return result;
        }

        private static string GetActiveConversationId(AutomationElement root)
        {
            try
            {
                var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
                var cr = new CacheRequest();
                cr.Add(ValuePattern.Pattern);
                cr.Add(ValuePattern.ValueProperty);
                cr.TreeScope = TreeScope.Element;
                using (cr.Activate())
                {
                    AutomationElementCollection docs = root.FindAll(TreeScope.Descendants, cond);
                    foreach (AutomationElement d in docs)
                    {
                        try
                        {
                            object pat;
                            if (!d.TryGetCachedPattern(ValuePattern.Pattern, out pat)) continue;
                            string val = ((ValuePattern)pat).Cached.Value;
                            if (string.IsNullOrEmpty(val)) continue;
                            Match m = CidUrlRegex.Match(val);
                            if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return null;
        }

        private static bool ActivateLink(AutomationElement el, bool forceClick, Rect winRect)
        {
            try
            {
                object sp;
                if (el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out sp))
                {
                    ((ScrollItemPattern)sp).ScrollIntoView();
                    Thread.Sleep(90);
                }
            }
            catch { }

            if (!forceClick)
            {
                try
                {
                    object ip;
                    if (el.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                    {
                        ((InvokePattern)ip).Invoke();
                        return true;
                    }
                }
                catch { }
            }

            try
            {
                Rect rect = el.Current.BoundingRectangle;
                bool inWindow = !rect.IsEmpty && rect.Width > 0 && rect.Height > 0 &&
                    rect.Y >= winRect.Top && rect.Bottom <= winRect.Bottom;
                if (inWindow)
                {
                    Native.ClickAt((int)(rect.X + rect.Width / 2.0), (int)(rect.Y + rect.Height / 2.0));
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool FocusAndEnterLink(AutomationElement el)
        {
            try
            {
                el.SetFocus();
                Thread.Sleep(80);
                SendKeys.SendWait("{ENTER}");
                return true;
            }
            catch { return false; }
        }

        private static bool WaitForActiveCid(AutomationElement root, string targetCid, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (string.Equals(GetActiveConversationId(root), targetCid, StringComparison.OrdinalIgnoreCase))
                    return true;
                Thread.Sleep(40);
            }
            return string.Equals(GetActiveConversationId(root), targetCid, StringComparison.OrdinalIgnoreCase);
        }

        private static bool SwitchToConversation(AutomationElement root, string targetCid, AutomationElement cachedEl, int maxWaitMs)
        {
            Rect winRect = Rect.Empty;
            try { winRect = root.Current.BoundingRectangle; } catch { }

            // Attempt 1: InvokePattern on cached or fresh element
            AutomationElement el = cachedEl;
            if (el == null)
            {
                var fresh = GetSidebarLinks(root);
                SidebarEntry entry;
                if (fresh.TryGetValue(targetCid, out entry)) el = entry.Element;
            }
            if (el != null)
            {
                if (ActivateLink(el, false, winRect) && WaitForActiveCid(root, targetCid, maxWaitMs))
                    return true;
            }

            // Attempt 2: Fresh element -> SetFocus() (auto-scrolls offscreen links into view) + Enter
            var fresh2 = GetSidebarLinks(root);
            SidebarEntry entry2;
            if (fresh2.TryGetValue(targetCid, out entry2))
            {
                if (FocusAndEnterLink(entry2.Element) && WaitForActiveCid(root, targetCid, maxWaitMs + 150))
                    return true;

                // Attempt 3: Direct mouse click if now inside visible window bounds
                if (ActivateLink(entry2.Element, true, winRect) && WaitForActiveCid(root, targetCid, maxWaitMs + 150))
                    return true;
            }
            return false;
        }

        private static AutomationElement WaitForChatInput(AutomationElement root, int timeoutMs)
        {
            var cbCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    using (cr.Activate())
                    {
                        AutomationElementCollection combos = root.FindAll(TreeScope.Descendants, cbCond);
                        foreach (AutomationElement cb in combos)
                        {
                            string cn = cb.Cached.Name ?? "";
                            if (!InputNameRegex.IsMatch(cn)) continue;
                            Rect r = cb.Cached.BoundingRectangle;
                            if (!r.IsEmpty && r.Width > 50 && r.Height > 10)
                                return cb;
                        }
                    }
                }
                catch { }
                Thread.Sleep(35);
            }
            return null;
        }

        private static bool IsAncestorOfInput(AutomationElement candidate, List<AutomationElement> inputAncestors)
        {
            if (candidate == null || inputAncestors == null) return false;
            foreach (var anc in inputAncestors)
            {
                try
                {
                    if (Automation.Compare(candidate, anc)) return true;
                }
                catch { }
            }
            return false;
        }

        private static List<AutomationElement> CollectAncestors(AutomationElement el, AutomationElement stopAt)
        {
            var list = new List<AutomationElement>();
            if (el == null) return list;
            try
            {
                var walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = el;
                for (int i = 0; i < 24 && cur != null; i++)
                {
                    list.Add(cur);
                    if (stopAt != null && Automation.Compare(cur, stopAt)) break;
                    cur = walker.GetParent(cur);
                }
            }
            catch { }
            return list;
        }

        private static AutomationElement FindForceSendButtonViaQueueContainer(
            AutomationElement root, AutomationElement inputEl, Rect inputRect,
            out Rect btnRect, out string btnLabel)
        {
            btnRect = Rect.Empty;
            btnLabel = "";
            var txtCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;

            var banners = new List<AutomationElement>();
            try
            {
                using (cr.Activate())
                {
                    AutomationElementCollection txts = root.FindAll(TreeScope.Descendants, txtCond);
                    foreach (AutomationElement t in txts)
                    {
                        string tn = t.Cached.Name ?? "";
                        if (!QueuedBannerRegex.IsMatch(tn)) continue;
                        Rect r = t.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        // Ignore queued text in unrelated columns or below the chat input
                        if (r.Bottom > inputRect.Y + 6) continue;
                        if (r.Right < inputRect.X - 40 || r.X > inputRect.Right + 60) continue;
                        banners.Add(t);
                    }
                }
            }
            catch { }

            if (banners.Count == 0) return null;

            List<AutomationElement> inputAncestors = CollectAncestors(inputEl, root);
            var walker = TreeWalker.ControlViewWalker;

            foreach (AutomationElement banner in banners)
            {
                try
                {
                    AutomationElement container = banner;
                    for (int depth = 1; depth <= 6; depth++)
                    {
                        container = walker.GetParent(container);
                        if (container == null) break;
                        if (Automation.Compare(container, root)) break;
                        // Stop as soon as we reach an ancestor that also contains the chat input box
                        if (IsAncestorOfInput(container, inputAncestors)) break;

                        Rect cRect = container.Current.BoundingRectangle;
                        if (!cRect.IsEmpty && cRect.Bottom > inputRect.Y + 12) break;

                        AutomationElement best = null;
                        Rect bestRect = Rect.Empty;
                        string bestName = "";
                        bool bestExplicit = false;

                        using (cr.Activate())
                        {
                            AutomationElementCollection btns = container.FindAll(TreeScope.Descendants, btnCond);
                            foreach (AutomationElement b in btns)
                            {
                                string bn = (b.Cached.Name ?? "").Trim();
                                if (!ForceBtnRegex.IsMatch(bn)) continue;
                                Rect r = b.Cached.BoundingRectangle;
                                if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                                if (r.Bottom > inputRect.Y + 6) continue;
                                bool isExplicit = ExplicitForceBtnRegex.IsMatch(bn);
                                if (best == null ||
                                    (isExplicit && !bestExplicit) ||
                                    (isExplicit == bestExplicit && r.Y > bestRect.Y))
                                {
                                    best = b;
                                    bestRect = r;
                                    bestName = bn;
                                    bestExplicit = isExplicit;
                                }
                            }
                        }

                        if (best != null)
                        {
                            btnRect = bestRect;
                            btnLabel = bestName.Replace("|", "/") + "[tree:L" + depth + "]@dy=" + (int)(inputRect.Y - bestRect.Y);
                            return best;
                        }
                    }
                }
                catch { }
            }

            return null;
        }

        private static AutomationElement FindForceSendButton(
            AutomationElement root, AutomationElement inputEl, Rect inputRect,
            out Rect btnRect, out string btnLabel)
        {
            // Strategy 1 (Primary): Structural UIA tree lookup anchored on the queued-message banner container
            AutomationElement treeBtn = FindForceSendButtonViaQueueContainer(root, inputEl, inputRect, out btnRect, out btnLabel);
            if (treeBtn != null) return treeBtn;

            // Strategy 2 (Fallback): Tightened geometric lookup strictly above inputRect within chat column
            btnRect = Rect.Empty;
            btnLabel = "";
            AutomationElement best = null;
            Rect bestRect = Rect.Empty;
            string bestName = "";
            bool bestExplicit = false;
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    AutomationElementCollection btns = root.FindAll(TreeScope.Descendants, btnCond);
                    foreach (AutomationElement b in btns)
                    {
                        string bn = (b.Cached.Name ?? "").Trim();
                        if (!ForceBtnRegex.IsMatch(bn)) continue;
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < inputRect.Y - 620 || r.Bottom > inputRect.Y + 6) continue;
                        if (r.X < inputRect.X - 40 || r.Right > inputRect.Right + 60) continue;
                        bool isExplicit = ExplicitForceBtnRegex.IsMatch(bn);
                        if (best == null ||
                            (isExplicit && !bestExplicit) ||
                            (isExplicit == bestExplicit && r.Y > bestRect.Y))
                        {
                            best = b;
                            bestRect = r;
                            bestName = bn;
                            bestExplicit = isExplicit;
                        }
                    }
                }
            }
            catch { }
            btnRect = bestRect;
            if (best != null)
                btnLabel = bestName.Replace("|", "/") + "[geo]@dy=" + (int)(inputRect.Y - bestRect.Y);
            return best;
        }

        private static bool HasQueuedBanner(AutomationElement root, Rect inputRect)
        {
            var txtCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    AutomationElementCollection txts = root.FindAll(TreeScope.Descendants, txtCond);
                    foreach (AutomationElement t in txts)
                    {
                        string tn = t.Cached.Name ?? "";
                        if (!QueuedBannerRegex.IsMatch(tn)) continue;
                        Rect r = t.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < inputRect.Y - 620 || r.Bottom > inputRect.Y + 6) continue;
                        if (r.X < inputRect.X - 40 || r.Right > inputRect.Right + 60) continue;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static string DumpNearbyButtons(AutomationElement root, Rect inputRect)
        {
            var list = new List<string>();
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.TreeScope = TreeScope.Element;
            try
            {
                using (cr.Activate())
                {
                    AutomationElementCollection btns = root.FindAll(TreeScope.Descendants, btnCond);
                    foreach (AutomationElement b in btns)
                    {
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < inputRect.Y - 620 || r.Bottom > inputRect.Y + 6) continue;
                        if (r.X < inputRect.X - 40 || r.Right > inputRect.Right + 60) continue;
                        string bn = (b.Cached.Name ?? "").Replace("|", "/").Trim();
                        if (bn.Length == 0) bn = "(unnamed)";
                        list.Add(bn + "@dy=" + (int)(inputRect.Y - r.Y));
                        if (list.Count >= 8) break;
                    }
                }
            }
            catch { }
            return string.Join(",", list.ToArray());
        }

        public static bool HasDraftInActiveConversation(string targetCidLower)
        {
            if (string.IsNullOrEmpty(targetCidLower)) return false;
            Process proc = FindAntigravityProcess();
            if (proc == null) return false;
            try
            {
                IntPtr hwnd = proc.MainWindowHandle;
                if (Native.IsIconic(hwnd)) return false;
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                string activeCid = GetActiveConversationId(root);
                if (!string.Equals(activeCid, targetCidLower, StringComparison.OrdinalIgnoreCase))
                    return false;
                AutomationElement inputEl = WaitForChatInput(root, 150);
                if (inputEl == null) return false;
                return IsInputNonEmpty(inputEl);
            }
            catch { return false; }
        }

        public static string RunCompactOnSta(string cidLower, string text, bool forceSend, bool restoreView, string transcriptPath)
        {
            string result = "ERR:UNKNOWN";
            Exception caught = null;
            var t = new Thread(() =>
            {
                try
                {
                    result = RunCompact(cidLower, text, forceSend, restoreView, transcriptPath);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(25000);
            if (caught != null) return "ERR:" + caught.Message;
            return result;
        }

        private static long GetFileLengthSafe(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return -1;
                return new System.IO.FileInfo(path).Length;
            }
            catch { return -1; }
        }

        private static string GetInputTextSafe(AutomationElement inputEl)
        {
            if (inputEl == null) return "";
            try
            {
                object tp;
                if (inputEl.TryGetCurrentPattern(TextPattern.Pattern, out tp))
                {
                    string t = ((TextPattern)tp).DocumentRange.GetText(200);
                    if (t != null)
                    {
                        string trimmed = t.Trim();
                        string name = "";
                        try { name = (inputEl.Current.Name ?? "").Trim(); } catch { }
                        if (!string.IsNullOrEmpty(trimmed) &&
                            !string.Equals(trimmed, name, StringComparison.OrdinalIgnoreCase) &&
                            !InputNameRegex.IsMatch(trimmed))
                            return t;
                    }
                }
            }
            catch { }
            try
            {
                object vp;
                if (inputEl.TryGetCurrentPattern(ValuePattern.Pattern, out vp))
                {
                    string v = ((ValuePattern)vp).Current.Value;
                    if (!string.IsNullOrEmpty(v) && v.Trim().Length > 0)
                        return v;
                }
            }
            catch { }
            return "";
        }

        private static bool IsInputNonEmpty(AutomationElement inputEl)
        {
            return GetInputTextSafe(inputEl).Trim().Length > 0;
        }

        private static AutomationElement FindInputCardContainer(AutomationElement inputEl, AutomationElement root, Rect inputRect)
        {
            if (inputEl == null) return null;
            try
            {
                var walker = TreeWalker.ControlViewWalker;
                AutomationElement cur = inputEl;
                AutomationElement bestCard = null;
                for (int i = 0; i < 5 && cur != null; i++)
                {
                    cur = walker.GetParent(cur);
                    if (cur == null) break;
                    if (root != null && Automation.Compare(cur, root)) break;
                    Rect r = cur.Current.BoundingRectangle;
                    if (r.IsEmpty) continue;
                    // Stop if we walked up too high (into queued bar or message list)
                    if (r.Y < inputRect.Y - 40) break;
                    if (r.Bottom >= inputRect.Bottom + 20)
                        bestCard = cur;
                }
                return bestCard;
            }
            catch { return null; }
        }

        private static bool TryClickInputSendButton(AutomationElement root, AutomationElement inputEl, Rect inputRect, bool bgMode, IntPtr bgHwnd, out string clickedName)
        {
            clickedName = "";
            AutomationElement best = null;
            Rect bestRect = Rect.Empty;
            string bestName = "";
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(AutomationElement.IsEnabledProperty);
            cr.TreeScope = TreeScope.Element;

            AutomationElement searchRoot = FindInputCardContainer(inputEl, root, inputRect) ?? root;
            try
            {
                using (cr.Activate())
                {
                    AutomationElementCollection btns = searchRoot.FindAll(TreeScope.Descendants, btnCond);
                    foreach (AutomationElement b in btns)
                    {
                        if (!b.Cached.IsEnabled) continue;
                        string bn = (b.Cached.Name ?? "").Trim();
                        if (bn.Length == 0) continue;
                        if (!InputSendBtnRegex.IsMatch(bn)) continue;
                        if (InputSendExcludeRegex.IsMatch(bn)) continue;
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        // Strictly in or below the chat input box (never in the queued-message bar above)
                        if (r.Y < inputRect.Y - 6 || r.Y > inputRect.Bottom + 95) continue;
                        if (r.X < inputRect.X - 20 || r.Right > inputRect.Right + 80) continue;
                        // Prefer the rightmost button in the input footer
                        if (best == null || r.Right > bestRect.Right)
                        {
                            best = b;
                            bestRect = r;
                            bestName = bn;
                        }
                    }
                }
            }
            catch { }
            if (best == null) return false;
            clickedName = bestName.Replace("|", "/");
            int cx = (int)(bestRect.X + bestRect.Width / 2.0);
            int cy = (int)(bestRect.Y + bestRect.Height / 2.0);
            if (bgMode)
            {
                try
                {
                    object ip;
                    if (best.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                        ((InvokePattern)ip).Invoke();
                }
                catch { }
                Thread.Sleep(180);
                if (IsInputNonEmpty(inputEl))
                {
                    Native.PostClickAt(bgHwnd, cx, cy);
                    Thread.Sleep(160);
                }
            }
            else
            {
                Native.ClickAt(cx, cy);
                Thread.Sleep(160);
                if (IsInputNonEmpty(inputEl))
                {
                    try
                    {
                        object ip;
                        if (best.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                            ((InvokePattern)ip).Invoke();
                    }
                    catch { }
                }
            }
            return true;
        }

        private static string DumpInputFooterButtons(AutomationElement root, AutomationElement inputEl, Rect inputRect)
        {
            var list = new List<string>();
            var btnCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(AutomationElement.IsEnabledProperty);
            cr.TreeScope = TreeScope.Element;
            AutomationElement searchRoot = FindInputCardContainer(inputEl, root, inputRect) ?? root;
            try
            {
                using (cr.Activate())
                {
                    AutomationElementCollection btns = searchRoot.FindAll(TreeScope.Descendants, btnCond);
                    foreach (AutomationElement b in btns)
                    {
                        Rect r = b.Cached.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0 || r.Height <= 0) continue;
                        if (r.Y < inputRect.Y - 6 || r.Y > inputRect.Bottom + 95) continue;
                        if (r.X < inputRect.X - 20 || r.Right > inputRect.Right + 80) continue;
                        string bn = (b.Cached.Name ?? "").Replace("|", "/").Trim();
                        if (bn.Length == 0) bn = "(unnamed)";
                        if (bn.Length > 24) bn = bn.Substring(0, 24);
                        list.Add(bn + (b.Cached.IsEnabled ? "" : "[dis]"));
                        if (list.Count >= 8) break;
                    }
                }
            }
            catch { }
            return string.Join(",", list.ToArray());
        }

        private static bool HasForceSendButton(AutomationElement root, AutomationElement inputEl, Rect inputRect)
        {
            Rect dummy;
            string dummyLabel;
            return FindForceSendButton(root, inputEl, inputRect, out dummy, out dummyLabel) != null;
        }

        private static bool TryClickForceSendOnce(AutomationElement root, AutomationElement inputEl, Rect inputRect, bool bgMode, IntPtr bgHwnd, out string clickedLabel)
        {
            clickedLabel = "";
            Rect r1;
            string l1;
            AutomationElement b1 = FindForceSendButton(root, inputEl, inputRect, out r1, out l1);
            if (b1 == null) return false;
            clickedLabel = l1;

            if (bgMode)
            {
                try
                {
                    object ip1;
                    if (b1.TryGetCurrentPattern(InvokePattern.Pattern, out ip1))
                        ((InvokePattern)ip1).Invoke();
                }
                catch { }
                Thread.Sleep(250);

                Rect r2;
                string l2;
                AutomationElement b2 = FindForceSendButton(root, inputEl, inputRect, out r2, out l2);
                if (b2 == null) return true;

                Native.PostClickAt(bgHwnd, (int)(r2.X + r2.Width / 2.0), (int)(r2.Y + r2.Height / 2.0));
                Thread.Sleep(220);

                Rect r3;
                string l3;
                AutomationElement b3 = FindForceSendButton(root, inputEl, inputRect, out r3, out l3);
                if (b3 != null)
                {
                    try
                    {
                        object ip3;
                        if (b3.TryGetCurrentPattern(InvokePattern.Pattern, out ip3))
                            ((InvokePattern)ip3).Invoke();
                    }
                    catch { }
                    Thread.Sleep(150);
                }
                return true;
            }

            // 1st click: real mouse click (Chromium/React occasionally ignores UIA InvokePattern on queued-bar buttons)
            Native.ClickAt((int)(r1.X + r1.Width / 2.0), (int)(r1.Y + r1.Height / 2.0));
            Thread.Sleep(250);

            // Re-query fresh coordinates in case the queued bar was still animating or 1st click was dropped
            Rect r2f;
            string l2f;
            AutomationElement b2f = FindForceSendButton(root, inputEl, inputRect, out r2f, out l2f);
            if (b2f == null) return true;

            // 2nd click at freshly read settled coordinates
            Native.ClickAt((int)(r2f.X + r2f.Width / 2.0), (int)(r2f.Y + r2f.Height / 2.0));
            Thread.Sleep(220);

            // Final fallback: UIA InvokePattern if button still remains
            Rect r3f;
            string l3f;
            AutomationElement b3f = FindForceSendButton(root, inputEl, inputRect, out r3f, out l3f);
            if (b3f != null)
            {
                try
                {
                    object ip;
                    if (b3f.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                        ((InvokePattern)ip).Invoke();
                }
                catch { }
                Thread.Sleep(150);
            }
            return true;
        }

        private static string RunCompact(string cidLower, string text, bool forceSend, bool restoreView, string transcriptPath)
        {
            Process proc = FindAntigravityProcess();
            if (proc == null) return "ERR:WINDOW_NOT_FOUND";

            var totalSw = Stopwatch.StartNew();
            IntPtr hwnd = proc.MainWindowHandle;
            IntPtr prevHwnd = Native.GetForegroundWindow();
            Native.POINT prevPt;
            Native.GetCursorPos(out prevPt);
            bool wasMinimized = Native.IsIconic(hwnd);

            if (wasMinimized)
            {
                Native.ShowWindow(hwnd, 9);
                Thread.Sleep(200);
            }
            Native.ForceForeground(hwnd);
            Thread.Sleep(100);

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            var links = GetSidebarLinks(root);
            SidebarEntry targetEntry;
            if (!links.TryGetValue(cidLower, out targetEntry))
                return "SKIP:NOT_IN_SIDEBAR";

            string origCid = GetActiveConversationId(root);
            AutomationElement origEl = null;
            SidebarEntry origEntry;
            if (!string.IsNullOrEmpty(origCid) && links.TryGetValue(origCid, out origEntry))
                origEl = origEntry.Element;
            bool switched = !string.Equals(origCid, cidLower, StringComparison.OrdinalIgnoreCase);

            const int switchTimeout = 500;
            const int charDelayMs   = 0;
            const int slashWaitMs   = 220;
            const int enterWaitMs   = 160;
            const int forcePollMs   = 1500;

            if (switched)
            {
                if (!SwitchToConversation(root, cidLower, targetEntry.Element, switchTimeout))
                    return "SKIP:SWITCH_FAILED";
                Thread.Sleep(180);
            }

            AutomationElement inputEl = WaitForChatInput(root, 800);
            if (inputEl == null) return "ERR:INPUT_NOT_FOUND";

            // Protect user's unsent draft: if input box already has text, skip this round without touching it
            if (IsInputNonEmpty(inputEl))
            {
                if (restoreView)
                {
                    if (switched && !string.IsNullOrEmpty(origCid))
                    {
                        Native.ForceForeground(hwnd);
                        Thread.Sleep(50);
                        SwitchToConversation(root, origCid, null, 750);
                    }
                    if (wasMinimized)
                        Native.ShowWindow(hwnd, 6);
                    Native.SetCursorPos(prevPt.X, prevPt.Y);
                    if (prevHwnd != IntPtr.Zero && prevHwnd != hwnd)
                        Native.ForceForeground(prevHwnd);
                }
                return "SKIP:DRAFT_PRESENT|ms=" + totalSw.ElapsedMilliseconds;
            }

            long lenBefore = GetFileLengthSafe(transcriptPath);

            Rect ir = inputEl.Current.BoundingRectangle;
            if (Native.GetForegroundWindow() != hwnd)
            {
                Native.ForceForeground(hwnd);
                Thread.Sleep(80);
            }
            try { inputEl.SetFocus(); } catch { }
            int clickX = (int)(ir.X + Math.Min(ir.Width / 2.0, 120.0));
            int clickY = (int)(ir.Y + ir.Height / 2.0);
            Native.ClickAt(clickX, clickY);
            Thread.Sleep(60);

            if (Native.GetForegroundWindow() != hwnd)
            {
                Native.ForceForeground(hwnd);
                Thread.Sleep(80);
                try { inputEl.SetFocus(); } catch { }
                Native.ClickAt(clickX, clickY);
                Thread.Sleep(60);
            }
            IntPtr curFg = Native.GetForegroundWindow();
            bool bgMode = (curFg != hwnd);
            IntPtr bgHwnd = IntPtr.Zero;

            string oldClip = null;
            if (!bgMode)
            {
                try
                {
                    if (Clipboard.ContainsText()) oldClip = Clipboard.GetText();
                }
                catch { }
            }

            string slashCmd = (text ?? "/compact").Trim();
            string suffixText = "";
            Match sm = SlashSplitRegex.Match(slashCmd);
            if (sm.Success)
            {
                slashCmd = sm.Groups[1].Value;
                suffixText = sm.Groups[2].Value;
            }

            bool sawTyped = false;
            if (bgMode)
            {
                // Zero-focus background fallback (works even when RDP is minimized/idle and fg==0):
                // post click + WM_CHAR + Enter directly to Electron's Chrome_RenderWidgetHostHWND.
                var rwhList = Native.FindRenderWidgetHosts(hwnd, clickX, clickY);
                foreach (IntPtr candHwnd in rwhList)
                {
                    try { inputEl.SetFocus(); } catch { }
                    Thread.Sleep(50);
                    Native.PostClickAt(candHwnd, clickX, clickY);
                    Thread.Sleep(70);
                    Native.PostTypeUnicode(candHwnd, slashCmd, 8);
                    Thread.Sleep(slashWaitMs);
                    if (IsInputNonEmpty(inputEl))
                    {
                        bgHwnd = candHwnd;
                        sawTyped = true;
                        break;
                    }
                }
                if (!sawTyped)
                {
                    if (restoreView)
                    {
                        if (switched && !string.IsNullOrEmpty(origCid))
                            SwitchToConversation(root, origCid, null, 750);
                        if (wasMinimized) Native.ShowWindow(hwnd, 6);
                        Native.SetCursorPos(prevPt.X, prevPt.Y);
                        if (prevHwnd != IntPtr.Zero && prevHwnd != hwnd)
                            Native.ForceForeground(prevHwnd);
                    }
                    return "WARN:UNVERIFIED_NOFOCUS|fg=" + (curFg == IntPtr.Zero ? "0" : "other") + "|bg=fail|ms=" + totalSw.ElapsedMilliseconds;
                }
                Native.PostKey(bgHwnd, 0x0D, 0x1C); // VK_RETURN to select slash command
                Thread.Sleep(enterWaitMs);

                if (suffixText.Length > 0)
                {
                    Native.PostTypeUnicode(bgHwnd, suffixText, 4);
                    Thread.Sleep(140);
                }
            }
            else
            {
                SendKeys.SendWait("^a");
                Thread.Sleep(25);
                SendKeys.SendWait("{BACKSPACE}");
                Thread.Sleep(30);
                Native.TypeUnicode(slashCmd, charDelayMs);
                Thread.Sleep(slashWaitMs);
                sawTyped = IsInputNonEmpty(inputEl);
                if (!sawTyped)
                {
                    // Retry focus + typing once if the first batch was dropped
                    Native.ForceForeground(hwnd);
                    Thread.Sleep(50);
                    try { inputEl.SetFocus(); } catch { }
                    Native.ClickAt(clickX, clickY);
                    Thread.Sleep(50);
                    Native.TypeUnicode(slashCmd, charDelayMs);
                    Thread.Sleep(slashWaitMs);
                    sawTyped = IsInputNonEmpty(inputEl);
                }
                SendKeys.SendWait("{ENTER}");
                Thread.Sleep(enterWaitMs);

                if (suffixText.Length > 0)
                {
                    try { Clipboard.SetText(suffixText); } catch { }
                    Thread.Sleep(45);
                    SendKeys.SendWait("^v");
                    Thread.Sleep(140);
                }
            }

            // Submit via the chat input's own Send/Queue button so Enter never turns into a literal newline;
            // fall back to Enter only if the button cannot be found.
            try
            {
                Rect freshIr0 = inputEl.Current.BoundingRectangle;
                if (!freshIr0.IsEmpty && freshIr0.Width > 50) ir = freshIr0;
            }
            catch { }

            string submitMode = "none";
            string clickedSendName;
            if (TryClickInputSendButton(root, inputEl, ir, bgMode, bgHwnd, out clickedSendName))
            {
                submitMode = "btn(" + clickedSendName + ")";
                Thread.Sleep(enterWaitMs);
            }
            else if (suffixText.Length > 0 || slashCmd.StartsWith("/"))
            {
                submitMode = bgMode ? "bg_enter" : "enter";
                if (bgMode) Native.PostKey(bgHwnd, 0x0D, 0x1C);
                else SendKeys.SendWait("{ENTER}");
                Thread.Sleep(enterWaitMs);
            }

            // Closed-loop check 1: if input box still has text, retry Send button once;
            // only fall back to a single Enter if no newline was inserted.
            if (IsInputNonEmpty(inputEl))
            {
                try
                {
                    Rect freshIr1 = inputEl.Current.BoundingRectangle;
                    if (!freshIr1.IsEmpty && freshIr1.Width > 50) ir = freshIr1;
                }
                catch { }
                string retryBtn;
                if (TryClickInputSendButton(root, inputEl, ir, bgMode, bgHwnd, out retryBtn))
                {
                    submitMode += "+btn(" + retryBtn + ")";
                    Thread.Sleep(200);
                }
                else
                {
                    string rem = GetInputTextSafe(inputEl);
                    if (rem.IndexOf('\n') < 0 && rem.IndexOf('\r') < 0)
                    {
                        submitMode += bgMode ? "+bg_enter" : "+enter";
                        if (bgMode) Native.PostKey(bgHwnd, 0x0D, 0x1C);
                        else SendKeys.SendWait("{ENTER}");
                        Thread.Sleep(200);
                    }
                }
            }

            if (!bgMode)
            {
                try
                {
                    if (oldClip != null) Clipboard.SetText(oldClip);
                }
                catch { }
            }

            // Closed-loop UI check: click queued force-send if it appears, then verify UI cleared
            bool forceClicked = false;
            string forceLabel = "";
            if (forceSend)
            {
                try
                {
                    Rect freshIr = inputEl.Current.BoundingRectangle;
                    if (!freshIr.IsEmpty && freshIr.Width > 50) ir = freshIr;
                }
                catch { }

                var pollSw = Stopwatch.StartNew();
                while (pollSw.ElapsedMilliseconds < forcePollMs)
                {
                    string lbl;
                    if (TryClickForceSendOnce(root, inputEl, ir, bgMode, bgHwnd, out lbl))
                    {
                        forceClicked = true;
                        forceLabel = lbl;
                        Thread.Sleep(220);
                        break;
                    }
                    Thread.Sleep(70);
                }

                // If no force-send button was seen, double-check whether the queued banner is actually visible
                if (!forceClicked && HasQueuedBanner(root, ir))
                {
                    string lbl;
                    if (TryClickForceSendOnce(root, inputEl, ir, bgMode, bgHwnd, out lbl))
                    {
                        forceClicked = true;
                        forceLabel = lbl;
                        Thread.Sleep(220);
                    }
                }
            }

            string remainInputText = GetInputTextSafe(inputEl);
            bool inputStillHasText = remainInputText.Trim().Length > 0;
            bool queueBtnThere = forceSend && HasForceSendButton(root, inputEl, ir);
            bool queueBannerThere = forceSend && !queueBtnThere && HasQueuedBanner(root, ir);
            bool queueStillThere = queueBtnThere || queueBannerThere;

            string resultTag;
            if (inputStillHasText || queueStillThere)
            {
                resultTag = forceClicked ? "WARN:UNVERIFIED_FORCE" : (queueBannerThere ? "WARN:UNVERIFIED_QUEUE" : "WARN:UNVERIFIED");
                if (!string.IsNullOrEmpty(forceLabel))
                    resultTag += "(" + forceLabel + ")";
                if (bgMode) resultTag += "|bg=1";
                if (inputStillHasText)
                {
                    string safeIn = remainInputText.Replace("\r", "\\r").Replace("\n", "\\n").Replace("|", "/").Trim();
                    if (safeIn.Length > 40) safeIn = safeIn.Substring(0, 40) + "...";
                    resultTag += "|sub=" + submitMode + "|in=" + safeIn + "|fbtns=" + DumpInputFooterButtons(root, inputEl, ir);
                }
                if (queueStillThere)
                    resultTag += "|qbtns=" + DumpNearbyButtons(root, ir);
            }
            else
            {
                // Ground-truth closed-loop check: verify transcript.jsonl actually grew so
                // dropped inputs (e.g. disconnected RDP or stolen focus) never report false OK:SENT.
                bool transcriptVerified = (lenBefore < 0);
                if (!transcriptVerified)
                {
                    var growSw = Stopwatch.StartNew();
                    while (growSw.ElapsedMilliseconds < 3000)
                    {
                        if (GetFileLengthSafe(transcriptPath) > lenBefore)
                        {
                            transcriptVerified = true;
                            break;
                        }
                        Thread.Sleep(150);
                    }
                }

                if (transcriptVerified)
                {
                    resultTag = forceClicked ? ("OK:FORCE_SENT" + (!string.IsNullOrEmpty(forceLabel) ? "(" + forceLabel + ")" : "")) : "OK:SENT";
                    if (bgMode) resultTag += "|bg=1";
                }
                else
                {
                    resultTag = "WARN:UNVERIFIED_NO_GROWTH|typed=" + (sawTyped ? "1" : "0") +
                        "|sub=" + submitMode +
                        "|fg=" + (Native.GetForegroundWindow() == hwnd ? "1" : "0") +
                        (bgMode ? "|bg=1" : "");
                }
            }

            if (restoreView)
            {
                if (switched)
                {
                    // Ensure Antigravity is foreground before switching back to the original conversation,
                    // even if the user was not focused on Antigravity or clicked another app mid-compact.
                    Native.ForceForeground(hwnd);
                    Thread.Sleep(60);

                    bool restored = false;
                    if (!string.IsNullOrEmpty(origCid))
                    {
                        // Pass null so SwitchToConversation always queries a fresh non-stale sidebar element
                        restored = SwitchToConversation(root, origCid, null, 850);
                        if (!restored)
                        {
                            Thread.Sleep(150);
                            Native.ForceForeground(hwnd);
                            restored = SwitchToConversation(root, origCid, null, 850);
                        }
                    }
                    if (!restored && Native.GetForegroundWindow() == hwnd)
                    {
                        SendKeys.SendWait("%{LEFT}");
                        Thread.Sleep(200);
                        if (!string.IsNullOrEmpty(origCid) &&
                            string.Equals(GetActiveConversationId(root), origCid, StringComparison.OrdinalIgnoreCase))
                        {
                            restored = true;
                        }
                    }
                    if (restored)
                    {
                        resultTag += "|restored=yes";
                    }
                    else
                    {
                        string cur = GetActiveConversationId(root) ?? "none";
                        string oShort = string.IsNullOrEmpty(origCid) ? "none" : origCid.Substring(0, Math.Min(8, origCid.Length));
                        string cShort = cur.Substring(0, Math.Min(8, cur.Length));
                        resultTag += "|restored=no(orig=" + oShort + ",cur=" + cShort + ")";
                    }
                }
                if (wasMinimized)
                    Native.ShowWindow(hwnd, 6); // SW_MINIMIZE
                Native.SetCursorPos(prevPt.X, prevPt.Y);
                if (prevHwnd != IntPtr.Zero && prevHwnd != hwnd)
                    Native.ForceForeground(prevHwnd);
            }

            resultTag += "|ms=" + totalSw.ElapsedMilliseconds;
            return resultTag;
        }
    }
}
