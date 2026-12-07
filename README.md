# Windows Silent Control (`windows-silent`)

Silent background Windows desktop automation for **Google Antigravity** — **never moves your physical mouse cursor or steals active window focus**.

Unlike traditional desktop Computer Use agents built on `SendInput` / `SetCursorPos` / `pyautogui` that hijack your mouse and force target windows to the foreground, **Windows Silent Control** operates completely in the background so you can keep typing, coding, or browsing uninterrupted.

## Features

- **Zero Mouse or Focus Hijacking**: Never calls `SetCursorPos`, `SendInput`, `mouse_event`, or `SetForegroundWindow`.
- **UI Automation (UIA) Control Tree (`inspect_window`, `act_element`)**: Reads buttons, inputs, checkboxes, tabs, menus, and text directly via Windows UI Automation COM patterns (`Invoke`, `Value`, `Toggle`, `SelectionItem`, `ExpandCollapse`, `ScrollItem`).
- **Offscreen Occluded Window Screenshots (`screenshot_window`)**: Captures 1:1 High-DPI-aware PNG screenshots of background or completely covered windows via Win32 `PrintWindow(PW_RENDERFULLCONTENT)`.
- **Background Message Input (`silent_input`)**: Dispatches `PostMessageW` mouse clicks, scroll wheel events, Unicode text (`WM_CHAR`), and virtual keys directly to leaf child `HWND`s using window-relative pixel coordinates.
- **Zero External Dependencies**: Runs on Node.js + native Windows `.NET Framework 4.8` (`UIAutomationClient` & Win32 P/Invoke) built into every Windows 10 and Windows 11 machine.

## Installation

### From the Antigravity Marketplace

<a href="antigravity://customizations/marketplaces/antigravity-plugins-partners/plugins/windows-silent">
  Open in Antigravity
</a>

```bash
agy plugin install windows-silent@antigravity-plugins-partners
```

### From Local Clone

```bash
git clone https://github.com/xianyuqiezi-star/windows-silent.git
agy plugin install ./windows-silent
```

## Tools Provided

| Tool | Description |
| :--- | :--- |
| `list_windows` | Enumerate visible Windows desktop windows (`hwnd`, `title`, `processName`, `pid`, `bounds`, `isMinimized`). |
| `inspect_window` | Read a window's UI Automation control tree and window-relative coordinates silently in the background. |
| `act_element` | Trigger `invoke`, `set_value`, `toggle`, `select`, `expand`, `collapse`, or `scroll_into_view` silently via UIA patterns. |
| `silent_input` | Send background `PostMessageW` clicks (`left_click`, `double_click`, `right_click`), `wheel`, `text`, or `key` to leaf child `HWND`s. |
| `screenshot_window` | Capture an offscreen 1:1 PNG screenshot of an occluded background window via `PrintWindow`. |

## Requirements

- **OS**: Windows 10 or Windows 11 (x64 / ARM64)
- **Runtime**: Node.js >= 18

## License

[MIT](./LICENSE)
