---
name: windows-silent
description: Silent background automation of Windows desktop applications without moving the user's physical mouse cursor or stealing active window focus. Use whenever the user asks to inspect, screenshot, click, type into, or automate local Windows desktop GUI software silently in the background.
---

# Windows Silent Control (`windows-silent` MCP)

Automates Windows desktop applications **100% silently in the background**:
- **Never** calls `SetCursorPos`, `SendInput`, `mouse_event`, or `SetForegroundWindow`.
- Uses **Windows UI Automation (UIA)** patterns (`Invoke`, `Value`, `Toggle`, `SelectionItem`, `ExpandCollapse`, `ScrollItem`), **Win32 `PostMessageW`** to leaf child `HWND`s, and **`PrintWindow(PW_RENDERFULLCONTENT)`** offscreen DWM capture.

## Recommended Workflow

1. **Find Target Window (`list_windows`)**
   - Call `list_windows` (optionally with `query`) to get the target window's `hwnd`, `title`, `processName`, `bounds`, and `isMinimized`.
2. **Inspect Controls First (`inspect_window`) — Zero Images**
   - Call `inspect_window(hwnd)` to read the UIA control tree (`elementIndex`, `controlType`, `name`, `automationId`, `value`, window-relative `rect`, and supported `patterns`).
   - Prefer `act_element` (`action: "invoke" | "set_value" | "toggle" | "select" | "expand" | "collapse"`) whenever a UIA control exists. It operates directly via COM without touching screen coordinates or focus.
3. **Visual Fallback for Custom/Canvas UI (`screenshot_window` + `silent_input`)**
   - When an app uses custom-drawn UI (DirectUI, Qt/Canvas, games, Skia) not exposed in UIA:
     1. Call `screenshot_window(hwnd)` to capture a 1:1 background PNG via `PrintWindow`.
     2. Read the returned PNG file path with `read_file` (or delegate to a subagent if the session exceeds 150k tokens).
     3. Call `silent_input(hwnd, kind, x, y)` using pixel `(x, y)` measured directly from the top-left `(0, 0)` of that window screenshot.

## Known Limits & Tips

- **Chromium / Electron / WPF / Win32 / WinForms**: UIA `inspect_window` + `act_element` works reliably even when the window is completely behind other windows.
- **Custom DirectUI / Chromium Canvas**: Some hardware-accelerated custom canvases ignore synthetic Win32 `PostMessageW` mouse clicks (`WM_LBUTTONDOWN`) when unfocused; prefer UIA `act_element` whenever available.
- **Minimized Windows**: Windows suspends surface rendering while minimized (`IsIconic`). `screenshot_window` and `inspect_window` automatically restore minimized windows **without activation at Z-order bottom** (`SW_SHOWNOACTIVATE` + `HWND_BOTTOM`) unless `restoreMinimized: false` is passed.
