<div align="center">

<img src="assets/logo.svg" alt="windows-silent logo" width="84" />

# Windows Silent Control (`windows-silent`)

**Zero-Hijack, Pure Background Windows Desktop Automation Plugin for Google Antigravity**

[![Version](https://img.shields.io/badge/version-1.0.0-38BDF8?style=flat-square&labelColor=0F172A)](plugin.json)
[![Node.js >= 18](https://img.shields.io/badge/node-%3E%3D18-22C55E?style=flat-square&logo=node.js&logoColor=white&labelColor=0F172A)](#quick-start)
[![Runtime Dependencies: 0](https://img.shields.io/badge/runtime%20deps-0-38BDF8?style=flat-square&labelColor=0F172A)](#how-it-works)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0EA5E9?style=flat-square&labelColor=0F172A)](#requirements)
[![MIT License](https://img.shields.io/badge/license-MIT-22C55E?style=flat-square&labelColor=0F172A)](LICENSE)

**[简体中文](README.md)** · English · [Quick Start](#quick-start) · [Comparison](#comparison) · [MCP Tools](#the-5-mcp-tools) · [How It Works](#how-it-works)

</div>

<br />

**`windows-silent`** is a background Windows desktop automation plugin (MCP + Skill) built for **Google Antigravity**. Unlike traditional desktop Computer Use agents built on `SendInput`, `SetCursorPos`, or `pyautogui` that hijack your mouse cursor and force windows to the foreground, **Windows Silent Control** operates 100% in the background so you can keep coding, typing, or browsing uninterrupted.

## Comparison

| Dimension | Traditional Computer Use (`pyautogui` / `SendInput`) | `windows-silent` |
| :--- | :---: | :---: |
| **Physical Mouse Cursor** | Hijacks cursor across screen | **0 Movement** (`SetCursorPos` & `SendInput` never called) |
| **Active Window Focus** | Steals foreground focus (`SetForegroundWindow`) | **0 Focus Theft** (operates on occluded background windows) |
| **Occluded Screenshots** | Captures whatever window is on top | **Offscreen DWM `PrintWindow`** captures covered windows cleanly |
| **Control Precision** | Pure pixel guessing | **Native UIA Control Tree + Per-Monitor DPI V2 1:1 coordinates** |
| **External Dependencies** | Requires `pip` / third-party packages | **0 External Dependencies** (Node.js + built-in Windows `.NET 4.8`) |

## Quick Start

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

## The 5 MCP Tools

| Tool | Description |
| :--- | :--- |
| `list_windows` | Enumerate visible Windows desktop windows (`hwnd`, `title`, `processName`, `pid`, `bounds`, `isMinimized`), filtering out cloaked UWP background frames. |
| `inspect_window` | Read a window's Windows UI Automation (UIA) control tree and window-relative coordinates silently in the background. |
| `act_element` | Trigger `invoke`, `set_value`, `toggle`, `select`, `expand`, `collapse`, or `scroll_into_view` silently via UIA COM patterns. |
| `silent_input` | Dispatch background `PostMessageW` clicks (`left_click`, `double_click`, `right_click`), `wheel`, Unicode `text` (`WM_CHAR`), or `key` events to leaf child `HWND`s. |
| `screenshot_window` | Capture an offscreen 1:1 PNG screenshot of an occluded background window via `PrintWindow(PW_RENDERFULLCONTENT)`. |

## How It Works

1. **Layer 1 — UIA COM Patterns (Zero-Image Fast Path)**: Inspects structured UIA controls via `inspect_window` and invokes actions directly through COM (`InvokePattern`, `ValuePattern`, `TogglePattern`, `SelectionItemPattern`) with zero screen coordinate drift.
2. **Layer 2 — `PrintWindow` + Deep Child `PostMessageW` (Custom Canvas Fallback)**: Captures 1:1 offscreen window renders and dispatches Win32 input messages directly to the deepest leaf child `HWND` at window-relative `(x, y)`.
3. **Read-Only `${PLUGIN_ROOT}` Safe**: Ships with a 24 KB native helper (`scripts/win-silent-helper.exe`) and automatically falls back to compiling `scripts/WinSilentHelper.cs` into writable `${PLUGIN_DATA}` via built-in Windows `csc.exe` if needed.

## Requirements

- **OS**: Windows 10 or Windows 11 (x64 / ARM64)
- **Runtime**: Node.js >= 18

## License

[MIT](./LICENSE)
