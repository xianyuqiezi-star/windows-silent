using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;

namespace WinSilentHelper
{
    internal static class Program
    {
        // Strictly NO SetCursorPos, NO SendInput, NO mouse_event, NO SetForegroundWindow.
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr hwndParent, POINT pt, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        private const int DWMWA_CLOAKED = 14;
        private const int SW_SHOWNOACTIVATE = 4;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint CWP_SKIPINVISIBLE = 0x0001;
        private const uint CWP_SKIPDISABLED = 0x0002;
        private const uint CWP_SKIPTRANSPARENT = 0x0004;
        private const uint PW_RENDERFULLCONTENT = 0x00000002;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        private const uint WM_SETTEXT = 0x000C;
        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const uint WM_CHAR = 0x0102;
        private const uint WM_MOUSEMOVE = 0x0200;
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint WM_RBUTTONDOWN = 0x0204;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_MOUSEWHEEL = 0x020A;
        private const int MK_LBUTTON = 0x0001;
        private const int MK_RBUTTON = 0x0002;

        private static readonly Dictionary<string, Dictionary<int, AutomationElement>> ElementCache =
            new Dictionary<string, Dictionary<int, AutomationElement>>(StringComparer.OrdinalIgnoreCase);

        [MTAThread]
        public static int Main(string[] args)
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);

            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

            string line;
            while ((line = Console.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0) continue;

                object response;
                try
                {
                    var req = serializer.Deserialize<Dictionary<string, object>>(line);
                    string cmd = GetStr(req, "cmd");
                    response = Dispatch(cmd, req);
                }
                catch (Exception ex)
                {
                    response = new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "error", ex.Message }
                    };
                }

                Console.WriteLine(serializer.Serialize(response));
                Console.Out.Flush();
            }
            return 0;
        }

        private static object Dispatch(string cmd, Dictionary<string, object> req)
        {
            switch (cmd)
            {
                case "list_windows":
                    return HandleListWindows(req);
                case "inspect_window":
                    return HandleInspectWindow(req);
                case "act_element":
                    return HandleActElement(req);
                case "silent_input":
                    return HandleSilentInput(req);
                case "screenshot_window":
                    return HandleScreenshotWindow(req);
                default:
                    throw new ArgumentException("Unknown command: " + cmd);
            }
        }

        private static string FormatHwnd(IntPtr hwnd)
        {
            return "0x" + hwnd.ToInt64().ToString("X");
        }

        private static string GetWinTitle(IntPtr hwnd)
        {
            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 2);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private static string GetWinClass(IntPtr hwnd)
        {
            var sb = new StringBuilder(256);
            GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private static string GetProcName(uint pid)
        {
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName;
                }
            }
            catch
            {
                return "";
            }
        }

        private static bool IsCloaked(IntPtr hwnd)
        {
            int cloaked = 0;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0)
            {
                return cloaked != 0;
            }
            return false;
        }

        private static IntPtr ResolveTargetWindow(Dictionary<string, object> req, out string resolvedTitle)
        {
            string rawHwnd = GetStr(req, "hwnd");
            string titleQuery = GetStr(req, "windowTitle");
            if (!string.IsNullOrEmpty(rawHwnd))
            {
                long val;
                string cleaned = rawHwnd.Trim();
                if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    val = long.Parse(cleaned.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }
                else
                {
                    val = long.Parse(cleaned, CultureInfo.InvariantCulture);
                }
                IntPtr ptr = new IntPtr(val);
                if (!IsWindow(ptr))
                {
                    throw new InvalidOperationException("Window handle is no longer valid: " + rawHwnd);
                }
                resolvedTitle = GetWinTitle(ptr);
                return ptr;
            }

            if (!string.IsNullOrEmpty(titleQuery))
            {
                IntPtr found = IntPtr.Zero;
                string foundTitle = "";
                string q = titleQuery.ToLowerInvariant();
                EnumWindows((hWnd, lParam) =>
                {
                    if (!IsWindowVisible(hWnd) || IsCloaked(hWnd)) return true;
                    string t = GetWinTitle(hWnd);
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    string proc = GetProcName(pid);
                    if ((t.Length > 0 && t.ToLowerInvariant().Contains(q)) ||
                        (proc.Length > 0 && proc.ToLowerInvariant().Contains(q)))
                    {
                        found = hWnd;
                        foundTitle = t;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);

                if (found != IntPtr.Zero)
                {
                    resolvedTitle = foundTitle;
                    return found;
                }
                throw new InvalidOperationException("No visible window matched windowTitle/process: " + titleQuery);
            }

            throw new ArgumentException("Pass either 'hwnd' (e.g. '0x1234AB') or 'windowTitle'.");
        }

        private static bool RestoreMinimizedAtBottom(IntPtr hwnd, bool allowRestore)
        {
            if (!IsIconic(hwnd) || !allowRestore) return false;
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            Thread.Sleep(140);
            return true;
        }

        private static object HandleListWindows(Dictionary<string, object> req)
        {
            string query = GetStr(req, "query").ToLowerInvariant();
            bool includeUntitled = GetBool(req, "includeUntitled", false);
            var windows = new List<Dictionary<string, object>>();

            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd) || IsCloaked(hWnd)) return true;
                string title = GetWinTitle(hWnd);
                if (string.IsNullOrWhiteSpace(title) && !includeUntitled) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string proc = GetProcName(pid);
                string cls = GetWinClass(hWnd);

                if (query.Length > 0)
                {
                    bool match = (title != null && title.ToLowerInvariant().Contains(query)) ||
                                 (proc != null && proc.ToLowerInvariant().Contains(query)) ||
                                 (cls != null && cls.ToLowerInvariant().Contains(query));
                    if (!match) return true;
                }

                RECT r;
                GetWindowRect(hWnd, out r);
                windows.Add(new Dictionary<string, object>
                {
                    { "hwnd", FormatHwnd(hWnd) },
                    { "title", title },
                    { "processName", proc },
                    { "pid", (int)pid },
                    { "className", cls },
                    { "isMinimized", IsIconic(hWnd) },
                    { "bounds", new Dictionary<string, int>
                        {
                            { "x", r.Left },
                            { "y", r.Top },
                            { "width", Math.Max(0, r.Right - r.Left) },
                            { "height", Math.Max(0, r.Bottom - r.Top) }
                        }
                    }
                });
                return true;
            }, IntPtr.Zero);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "count", windows.Count },
                { "windows", windows }
            };
        }

        private static object HandleInspectWindow(Dictionary<string, object> req)
        {
            string title;
            IntPtr hwnd = ResolveTargetWindow(req, out title);
            bool restored = RestoreMinimizedAtBottom(hwnd, GetBool(req, "restoreMinimized", true));
            int maxDepth = Clamp(GetInt(req, "maxDepth", 6), 1, 14);
            int maxElements = Clamp(GetInt(req, "maxElements", 180), 10, 400);
            bool interactiveOnly = GetBool(req, "interactiveOnly", false);
            string filter = GetStr(req, "filter").ToLowerInvariant();

            RECT winRect;
            GetWindowRect(hwnd, out winRect);

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            string hwndKey = FormatHwnd(hwnd);
            var cacheForWin = new Dictionary<int, AutomationElement>();
            ElementCache[hwndKey] = cacheForWin;

            var items = new List<Dictionary<string, object>>();
            int nextIndex = 1;

            WalkUia(root, 0, maxDepth, maxElements, interactiveOnly, filter, winRect, items, cacheForWin, ref nextIndex);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "hwnd", hwndKey },
                { "title", title },
                { "restoredSilently", restored },
                { "windowSize", new Dictionary<string, int>
                    {
                        { "width", Math.Max(0, winRect.Right - winRect.Left) },
                        { "height", Math.Max(0, winRect.Bottom - winRect.Top) }
                    }
                },
                { "count", items.Count },
                { "elements", items }
            };
        }

        private static void WalkUia(
            AutomationElement el,
            int depth,
            int maxDepth,
            int maxElements,
            bool interactiveOnly,
            string filter,
            RECT winRect,
            List<Dictionary<string, object>> items,
            Dictionary<int, AutomationElement> cache,
            ref int nextIndex)
        {
            if (el == null || items.Count >= maxElements || depth > maxDepth) return;

            if (depth > 0)
            {
                try
                {
                    var cur = el.Current;
                    string ctrlType = cur.ControlType != null
                        ? cur.ControlType.ProgrammaticName.Replace("ControlType.", "")
                        : "Unknown";
                    string name = cur.Name ?? "";
                    string autoId = cur.AutomationId ?? "";
                    var patterns = new List<string>();
                    string valText = null;

                    object patObj;
                    if (el.TryGetCurrentPattern(InvokePattern.Pattern, out patObj)) patterns.Add("invoke");
                    if (el.TryGetCurrentPattern(ValuePattern.Pattern, out patObj))
                    {
                        patterns.Add("value");
                        try
                        {
                            string rawVal = ((ValuePattern)patObj).Current.Value ?? "";
                            valText = rawVal.Length > 120 ? rawVal.Substring(0, 120) + "..." : rawVal;
                        }
                        catch { }
                    }
                    if (el.TryGetCurrentPattern(TogglePattern.Pattern, out patObj))
                    {
                        try { patterns.Add("toggle:" + ((TogglePattern)patObj).Current.ToggleState.ToString().ToLowerInvariant()); }
                        catch { patterns.Add("toggle"); }
                    }
                    if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out patObj))
                    {
                        try { patterns.Add(((SelectionItemPattern)patObj).Current.IsSelected ? "select:selected" : "select"); }
                        catch { patterns.Add("select"); }
                    }
                    if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out patObj)) patterns.Add("expand");
                    if (el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out patObj)) patterns.Add("scroll_into_view");

                    bool isMeaningful = patterns.Count > 0 || !string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(autoId);
                    if (interactiveOnly && patterns.Count == 0) isMeaningful = false;

                    if (isMeaningful && filter.Length > 0)
                    {
                        bool match = name.ToLowerInvariant().Contains(filter) ||
                                     autoId.ToLowerInvariant().Contains(filter) ||
                                     ctrlType.ToLowerInvariant().Contains(filter) ||
                                     (valText != null && valText.ToLowerInvariant().Contains(filter));
                        if (!match) isMeaningful = false;
                    }

                    if (isMeaningful)
                    {
                        var r = cur.BoundingRectangle;
                        Dictionary<string, int> relRect = null;
                        if (!r.IsEmpty && !double.IsInfinity(r.Left) && !double.IsInfinity(r.Width))
                        {
                            int rx = (int)Math.Round(r.Left) - winRect.Left;
                            int ry = (int)Math.Round(r.Top) - winRect.Top;
                            int rw = Math.Max(0, (int)Math.Round(r.Width));
                            int rh = Math.Max(0, (int)Math.Round(r.Height));
                            relRect = new Dictionary<string, int>
                            {
                                { "x", rx },
                                { "y", ry },
                                { "w", rw },
                                { "h", rh },
                                { "cx", rx + rw / 2 },
                                { "cy", ry + rh / 2 }
                            };
                        }

                        int idx = nextIndex++;
                        cache[idx] = el;

                        var entry = new Dictionary<string, object>
                        {
                            { "index", idx },
                            { "depth", depth },
                            { "controlType", ctrlType },
                            { "name", name }
                        };
                        if (!string.IsNullOrEmpty(autoId)) entry["automationId"] = autoId;
                        if (valText != null) entry["value"] = valText;
                        if (patterns.Count > 0) entry["patterns"] = patterns;
                        if (relRect != null) entry["rect"] = relRect;
                        if (!cur.IsEnabled) entry["disabled"] = true;

                        items.Add(entry);
                    }
                }
                catch
                {
                    // Element vanished mid-traversal; ignore safely.
                }
            }

            if (depth >= maxDepth || items.Count >= maxElements) return;

            AutomationElement child = null;
            try { child = TreeWalker.ControlViewWalker.GetFirstChild(el); } catch { }
            while (child != null && items.Count < maxElements)
            {
                WalkUia(child, depth + 1, maxDepth, maxElements, interactiveOnly, filter, winRect, items, cache, ref nextIndex);
                try { child = TreeWalker.ControlViewWalker.GetNextSibling(child); }
                catch { break; }
            }
        }

        private static AutomationElement FindElement(IntPtr hwnd, Dictionary<string, object> req)
        {
            string hwndKey = FormatHwnd(hwnd);
            int idx = GetInt(req, "elementIndex", 0);
            if (idx > 0)
            {
                Dictionary<int, AutomationElement> cache;
                AutomationElement cached;
                if (ElementCache.TryGetValue(hwndKey, out cache) && cache.TryGetValue(idx, out cached))
                {
                    return cached;
                }
                throw new InvalidOperationException("elementIndex " + idx + " is not cached for " + hwndKey + "; call inspect_window first or match by name/automationId.");
            }

            string autoId = GetStr(req, "automationId");
            string name = GetStr(req, "name");
            string ctrlType = GetStr(req, "controlType").ToLowerInvariant();
            if (string.IsNullOrEmpty(autoId) && string.IsNullOrEmpty(name) && string.IsNullOrEmpty(ctrlType))
            {
                throw new ArgumentException("Provide elementIndex, automationId, name, or controlType to locate the target control.");
            }

            AutomationElement root = AutomationElement.FromHandle(hwnd);
            return SearchElementRecursive(root, 0, 12, autoId, name.ToLowerInvariant(), ctrlType);
        }

        private static AutomationElement SearchElementRecursive(
            AutomationElement el,
            int depth,
            int maxDepth,
            string autoId,
            string nameLower,
            string ctrlTypeLower)
        {
            if (el == null || depth > maxDepth) return null;
            if (depth > 0)
            {
                try
                {
                    var cur = el.Current;
                    bool ok = true;
                    if (!string.IsNullOrEmpty(autoId) && !string.Equals(cur.AutomationId ?? "", autoId, StringComparison.Ordinal))
                        ok = false;
                    if (ok && !string.IsNullOrEmpty(nameLower) && !(cur.Name ?? "").ToLowerInvariant().Contains(nameLower))
                        ok = false;
                    if (ok && !string.IsNullOrEmpty(ctrlTypeLower))
                    {
                        string ct = cur.ControlType != null ? cur.ControlType.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant() : "";
                        if (ct != ctrlTypeLower) ok = false;
                    }
                    if (ok) return el;
                }
                catch { }
            }

            if (depth >= maxDepth) return null;
            AutomationElement child = null;
            try { child = TreeWalker.ControlViewWalker.GetFirstChild(el); } catch { }
            while (child != null)
            {
                var hit = SearchElementRecursive(child, depth + 1, maxDepth, autoId, nameLower, ctrlTypeLower);
                if (hit != null) return hit;
                try { child = TreeWalker.ControlViewWalker.GetNextSibling(child); }
                catch { break; }
            }
            return null;
        }

        private static object HandleActElement(Dictionary<string, object> req)
        {
            string title;
            IntPtr hwnd = ResolveTargetWindow(req, out title);
            RestoreMinimizedAtBottom(hwnd, GetBool(req, "restoreMinimized", true));
            string action = GetStr(req, "action").ToLowerInvariant();
            if (string.IsNullOrEmpty(action)) action = "invoke";

            AutomationElement el = FindElement(hwnd, req);
            if (el == null)
            {
                throw new InvalidOperationException("Target UIA control was not found in window " + FormatHwnd(hwnd));
            }

            string elName = "";
            try { elName = el.Current.Name ?? ""; } catch { }
            string methodUsed = "";
            object pat;

            switch (action)
            {
                case "invoke":
                    if (el.TryGetCurrentPattern(InvokePattern.Pattern, out pat))
                    {
                        ((InvokePattern)pat).Invoke();
                        methodUsed = "UIA.InvokePattern";
                    }
                    else if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat))
                    {
                        ((SelectionItemPattern)pat).Select();
                        methodUsed = "UIA.SelectionItemPattern";
                    }
                    else if (el.TryGetCurrentPattern(TogglePattern.Pattern, out pat))
                    {
                        ((TogglePattern)pat).Toggle();
                        methodUsed = "UIA.TogglePattern";
                    }
                    else
                    {
                        var r = el.Current.BoundingRectangle;
                        if (r.IsEmpty || double.IsInfinity(r.Left))
                            throw new InvalidOperationException("Control does not support InvokePattern and has no bounding rectangle.");
                        RECT wr;
                        GetWindowRect(hwnd, out wr);
                        int cx = (int)Math.Round(r.Left + r.Width / 2.0) - wr.Left;
                        int cy = (int)Math.Round(r.Top + r.Height / 2.0) - wr.Top;
                        PostSilentClick(hwnd, cx, cy, "left_click");
                        methodUsed = "PostMessage.FallbackClick";
                    }
                    break;

                case "set_value":
                    string text = GetStr(req, "text");
                    if (el.TryGetCurrentPattern(ValuePattern.Pattern, out pat) && !((ValuePattern)pat).Current.IsReadOnly)
                    {
                        ((ValuePattern)pat).SetValue(text);
                        methodUsed = "UIA.ValuePattern";
                    }
                    else
                    {
                        IntPtr targetHwnd = IntPtr.Zero;
                        try
                        {
                            int nh = el.Current.NativeWindowHandle;
                            if (nh != 0) targetHwnd = new IntPtr(nh);
                        }
                        catch { }

                        if (targetHwnd == IntPtr.Zero)
                        {
                            var r = el.Current.BoundingRectangle;
                            if (!r.IsEmpty && !double.IsInfinity(r.Left))
                            {
                                targetHwnd = FindDeepestChildAtScreen(hwnd, (int)Math.Round(r.Left + r.Width / 2.0), (int)Math.Round(r.Top + r.Height / 2.0));
                            }
                            else
                            {
                                targetHwnd = hwnd;
                            }
                        }

                        IntPtr res;
                        SendMessageTimeoutW(targetHwnd, WM_SETTEXT, IntPtr.Zero, text, SMTO_ABORTIFHUNG, 1500, out res);
                        methodUsed = "Win32.WM_SETTEXT";
                    }
                    break;

                case "toggle":
                    if (!el.TryGetCurrentPattern(TogglePattern.Pattern, out pat))
                        throw new InvalidOperationException("Element does not support TogglePattern.");
                    ((TogglePattern)pat).Toggle();
                    methodUsed = "UIA.TogglePattern";
                    break;

                case "select":
                    if (!el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pat))
                        throw new InvalidOperationException("Element does not support SelectionItemPattern.");
                    ((SelectionItemPattern)pat).Select();
                    methodUsed = "UIA.SelectionItemPattern";
                    break;

                case "expand":
                    if (!el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat))
                        throw new InvalidOperationException("Element does not support ExpandCollapsePattern.");
                    ((ExpandCollapsePattern)pat).Expand();
                    methodUsed = "UIA.ExpandCollapsePattern.Expand";
                    break;

                case "collapse":
                    if (!el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pat))
                        throw new InvalidOperationException("Element does not support ExpandCollapsePattern.");
                    ((ExpandCollapsePattern)pat).Collapse();
                    methodUsed = "UIA.ExpandCollapsePattern.Collapse";
                    break;

                case "scroll_into_view":
                    if (!el.TryGetCurrentPattern(ScrollItemPattern.Pattern, out pat))
                        throw new InvalidOperationException("Element does not support ScrollItemPattern.");
                    ((ScrollItemPattern)pat).ScrollIntoView();
                    methodUsed = "UIA.ScrollItemPattern";
                    break;

                default:
                    throw new ArgumentException("Unsupported action: " + action);
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "hwnd", FormatHwnd(hwnd) },
                { "elementName", elName },
                { "action", action },
                { "method", methodUsed }
            };
        }

        private static IntPtr MakeLParam(int lo, int hi)
        {
            int packed = ((hi & 0xFFFF) << 16) | (lo & 0xFFFF);
            return new IntPtr(packed);
        }

        private static IntPtr FindDeepestChildAtScreen(IntPtr rootHwnd, int screenX, int screenY)
        {
            IntPtr cur = rootHwnd;
            for (int i = 0; i < 16; i++)
            {
                POINT pt = new POINT { X = screenX, Y = screenY };
                ScreenToClient(cur, ref pt);
                IntPtr child = ChildWindowFromPointEx(cur, pt, CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT);
                if (child == IntPtr.Zero || child == cur) break;
                cur = child;
            }
            return cur;
        }

        private static IntPtr PostSilentClick(IntPtr rootHwnd, int winRelX, int winRelY, string kind)
        {
            RECT wr;
            GetWindowRect(rootHwnd, out wr);
            int sx = wr.Left + winRelX;
            int sy = wr.Top + winRelY;
            IntPtr leaf = FindDeepestChildAtScreen(rootHwnd, sx, sy);
            POINT clientPt = new POINT { X = sx, Y = sy };
            ScreenToClient(leaf, ref clientPt);
            IntPtr lParam = MakeLParam(clientPt.X, clientPt.Y);

            PostMessageW(leaf, WM_MOUSEMOVE, IntPtr.Zero, lParam);
            if (kind == "right_click")
            {
                PostMessageW(leaf, WM_RBUTTONDOWN, new IntPtr(MK_RBUTTON), lParam);
                Thread.Sleep(15);
                PostMessageW(leaf, WM_RBUTTONUP, IntPtr.Zero, lParam);
            }
            else if (kind == "double_click")
            {
                PostMessageW(leaf, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(leaf, WM_LBUTTONUP, IntPtr.Zero, lParam);
                Thread.Sleep(15);
                PostMessageW(leaf, WM_LBUTTONDBLCLK, new IntPtr(MK_LBUTTON), lParam);
                PostMessageW(leaf, WM_LBUTTONUP, IntPtr.Zero, lParam);
            }
            else
            {
                PostMessageW(leaf, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), lParam);
                Thread.Sleep(15);
                PostMessageW(leaf, WM_LBUTTONUP, IntPtr.Zero, lParam);
            }
            return leaf;
        }

        private static object HandleSilentInput(Dictionary<string, object> req)
        {
            string title;
            IntPtr hwnd = ResolveTargetWindow(req, out title);
            RestoreMinimizedAtBottom(hwnd, GetBool(req, "restoreMinimized", true));
            string kind = GetStr(req, "kind").ToLowerInvariant();

            RECT wr;
            GetWindowRect(hwnd, out wr);
            bool hasCoords = req.ContainsKey("x") && req.ContainsKey("y") && req["x"] != null && req["y"] != null;
            int x = GetInt(req, "x", 0);
            int y = GetInt(req, "y", 0);
            IntPtr target = hasCoords ? FindDeepestChildAtScreen(hwnd, wr.Left + x, wr.Top + y) : hwnd;

            switch (kind)
            {
                case "left_click":
                case "right_click":
                case "double_click":
                    if (!hasCoords) throw new ArgumentException("x and y (window-relative) are required for click actions.");
                    target = PostSilentClick(hwnd, x, y, kind);
                    break;

                case "wheel":
                    int delta = GetInt(req, "delta", -120);
                    int sx = wr.Left + (hasCoords ? x : Math.Max(10, (wr.Right - wr.Left) / 2));
                    int sy = wr.Top + (hasCoords ? y : Math.Max(10, (wr.Bottom - wr.Top) / 2));
                    target = FindDeepestChildAtScreen(hwnd, sx, sy);
                    IntPtr wParam = MakeLParam(0, delta);
                    IntPtr lParam = MakeLParam(sx, sy);
                    PostMessageW(target, WM_MOUSEWHEEL, wParam, lParam);
                    break;

                case "text":
                    string text = GetStr(req, "text");
                    foreach (char ch in text)
                    {
                        PostMessageW(target, WM_CHAR, new IntPtr((int)ch), IntPtr.Zero);
                    }
                    break;

                case "key":
                    int vk = ParseVirtualKey(GetStr(req, "key"));
                    PostMessageW(target, WM_KEYDOWN, new IntPtr(vk), new IntPtr(0x00010001));
                    Thread.Sleep(10);
                    PostMessageW(target, WM_KEYUP, new IntPtr(vk), unchecked((IntPtr)0xC0010001));
                    break;

                default:
                    throw new ArgumentException("Unsupported kind: " + kind + " (expected left_click, double_click, right_click, wheel, text, key).");
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "hwnd", FormatHwnd(hwnd) },
                { "targetChildHwnd", FormatHwnd(target) },
                { "kind", kind }
            };
        }

        private static int ParseVirtualKey(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName)) throw new ArgumentException("key is required when kind='key'.");
            string k = keyName.Trim().ToLowerInvariant();
            switch (k)
            {
                case "enter":
                case "return": return 0x0D;
                case "esc":
                case "escape": return 0x1B;
                case "tab": return 0x09;
                case "space": return 0x20;
                case "back":
                case "backspace": return 0x08;
                case "del":
                case "delete": return 0x2E;
                case "up": return 0x26;
                case "down": return 0x28;
                case "left": return 0x25;
                case "right": return 0x27;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup": return 0x21;
                case "pagedown": return 0x22;
            }
            if (k.Length == 1)
            {
                char c = char.ToUpperInvariant(k[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return (int)c;
            }
            if (k.StartsWith("f") && k.Length <= 3)
            {
                int fn;
                if (int.TryParse(k.Substring(1), out fn) && fn >= 1 && fn <= 12) return 0x70 + (fn - 1);
            }
            throw new ArgumentException("Unrecognized key name: " + keyName);
        }

        private static object HandleScreenshotWindow(Dictionary<string, object> req)
        {
            string title;
            IntPtr hwnd = ResolveTargetWindow(req, out title);
            bool restored = RestoreMinimizedAtBottom(hwnd, GetBool(req, "restoreMinimized", true));

            RECT r;
            GetWindowRect(hwnd, out r);
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0)
            {
                throw new InvalidOperationException("Window has zero dimensions (" + w + "x" + h + "); ensure it is not minimized.");
            }

            string outPath = GetStr(req, "outputPath");
            if (string.IsNullOrWhiteSpace(outPath))
            {
                string pData = Environment.GetEnvironmentVariable("PLUGIN_DATA"); string shotDir = !string.IsNullOrWhiteSpace(pData) ? Path.Combine(pData, "shots") : Path.Combine(Path.GetTempPath(), "windows-silent-shots");
                Directory.CreateDirectory(shotDir);
                CleanupOldShots(shotDir);
                outPath = Path.Combine(shotDir, string.Format("win-{0}-{1}.png", hwnd.ToInt64().ToString("X"), DateTime.Now.ToString("HHmmss-fff")));
            }
            else
            {
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            }

            bool renderedOk = false;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        renderedOk = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                        if (!renderedOk)
                        {
                            renderedOk = PrintWindow(hwnd, hdc, 0);
                        }
                    }
                    finally
                    {
                        g.ReleaseHdc(hdc);
                    }
                }
                bmp.Save(outPath, ImageFormat.Png);
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "hwnd", FormatHwnd(hwnd) },
                { "title", title },
                { "path", outPath },
                { "width", w },
                { "height", h },
                { "renderedOffscreen", renderedOk },
                { "restoredSilently", restored }
            };
        }

        private static void CleanupOldShots(string dir)
        {
            try
            {
                var cutoff = DateTime.UtcNow.AddHours(-2);
                foreach (var f in Directory.GetFiles(dir, "win-*.png"))
                {
                    if (File.GetLastWriteTimeUtc(f) < cutoff)
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
            }
            catch { }
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return "";
        }

        private static int GetInt(Dictionary<string, object> d, string key, int defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                int parsed;
                if (int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out parsed)) return parsed;
            }
            return defVal;
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                if (v is bool) return (bool)v;
                bool parsed;
                if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out parsed)) return parsed;
            }
            return defVal;
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}

