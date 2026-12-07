<div align="center">

<img src="assets/logo.svg" alt="windows-silent logo" width="84" />

# Windows Silent Control (`windows-silent`)

**面向 Google Antigravity 的零抢占、纯后台静默 Windows 桌面控制插件**

[![Version](https://img.shields.io/badge/version-1.0.0-38BDF8?style=flat-square&labelColor=0F172A)](plugin.json)
[![Node.js >= 18](https://img.shields.io/badge/node-%3E%3D18-22C55E?style=flat-square&logo=node.js&logoColor=white&labelColor=0F172A)](#快速开始)
[![零第三方依赖](https://img.shields.io/badge/runtime%20deps-0-38BDF8?style=flat-square&labelColor=0F172A)](#工作原理)
[![支持系统](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0EA5E9?style=flat-square&labelColor=0F172A)](#环境要求)
[![MIT 协议](https://img.shields.io/badge/license-MIT-22C55E?style=flat-square&labelColor=0F172A)](LICENSE)

简体中文 · **[English Documentation](README.en.md)** · [快速开始](#快速开始) · [核心对比](#与传统桌面方案对比) · [5 个 MCP 工具](#5-个-mcp-工具) · [工作原理](#工作原理)

</div>

<br />

**`windows-silent`** 是一款专为 **Google Antigravity** 打造的 Windows 桌面端静默自动化插件（MCP + Skill）。不同于基于 `pyautogui`、`SendInput` 或 `SetCursorPos` 的传统 Computer Use 方案——它**绝不移动你的物理鼠标光标、绝不调用 `SetForegroundWindow` 抢占你正在打字的前台窗口焦点**，让你在一边写代码、聊天或看网页的同时，由智能体在后台静默操控其他 Windows 桌面软件。

## 与传统桌面方案对比

| 维度 | 传统 Computer Use (`pyautogui` / `SendInput`) | `windows-silent`（本插件） |
| :--- | :---: | :---: |
| **物理鼠标光标** | 强行瞬移抢鼠标，用户无法同时操作电脑 | **0 触碰**（全程禁用 `SetCursorPos` / `SendInput`） |
| **前台窗口焦点** | 必须把目标软件切到最顶层激活，打断打字 | **0 焦点抢占**（目标窗口被完全遮挡也能后台操作） |
| **后台遮挡截图** | 截全屏只能拍到最顶层遮挡物 | **`PrintWindow` DWM 离屏渲染**，被盖在底层也能拍出完整画面 |
| **控件定位精度** | 纯靠视觉猜像素坐标，易受缩放影响 | **原生 UIA 控件树直调 + Per-Monitor DPI V2 1:1 像素对齐** |
| **第三方依赖包** | 需额外安装 Python / `pip` / 视觉依赖 | **0 外部依赖**（纯 Node.js + Windows 系统自带 `.NET 4.8`） |

## 快速开始

### 方式一：从 Antigravity 插件市场安装

<a href="antigravity://customizations/marketplaces/antigravity-plugins-partners/plugins/windows-silent">
  在 Antigravity 中打开 Windows Silent Control
</a>

```bash
agy plugin install windows-silent@antigravity-plugins-partners
```

### 方式二：从 GitHub 源码本地安装

```bash
git clone https://github.com/xianyuqiezi-star/windows-silent.git
agy plugin install ./windows-silent
```

安装后无需额外配置，直接在 Antigravity 聊天框用自然语言对话即可触发：
- *“列出我当前打开的所有桌面窗口”*
- *“在后台静默查看指定软件的界面控件树，不要切窗口”*
- *“对后台窗口静默截一张图并点击里面的确定按钮，不要动我的鼠标”*

## 5 个 MCP 工具

| 工具名称 | 功能说明 |
| :--- | :--- |
| `list_windows` | 静默枚举当前可见的 Windows 桌面窗口（返回 `hwnd`、窗口标题、进程名、`pid`、坐标尺寸与最小化状态，自动过滤 UWP 挂起幽灵窗口）。 |
| `inspect_window` | 在后台静默读取目标窗口的 **Windows UI Automation (UIA)** 控件树，返回控件序号、类型、名称、`automationId`、当前值、可用静默动作及窗口相对坐标。 |
| `act_element` | 通过 UIA COM 模式在后台静默执行点击（`invoke`）、输入赋值（`set_value`）、勾选（`toggle`）、选择（`select`）、展开/折叠（`expand`/`collapse`）或滚动（`scroll_into_view`）。 |
| `silent_input` | 针对无 UIA 节点的自绘/Canvas 界面，自动递归定位坐标下最深层子窗口句柄（Leaf `HWND`），通过 `PostMessageW` 静默发送左/右/双击、滚轮、Unicode 文本（`WM_CHAR`）与按键消息。 |
| `screenshot_window` | 调用 Win32 `PrintWindow(PW_RENDERFULLCONTENT)` 对后台/被遮挡窗口进行 1:1 离屏截图并保存 PNG（若窗口处于最小化状态，自动在 Z 轴最底层 `HWND_BOTTOM` 无激活恢复渲染，不弹窗不抢焦点）。 |

## 工作原理

1. **第一层：UIA COM 无焦点模式（首选，零截图开销）**  
   优先通过 `inspect_window` 获取结构化控件树，并用 `act_element` 直接触发 `InvokePattern` / `ValuePattern` / `TogglePattern` / `SelectionItemPattern`，毫秒级响应且不受窗口位置影响。
2. **第二层：`PrintWindow` 离屏截图 + `PostMessageW` 子句柄消息投递（自绘界面兜底）**  
   遇到未暴露 UIA 树的三方自绘控件时，用 `screenshot_window` 离屏抓取窗口 1:1 图像，再以截图左上角 `(0, 0)` 为基准坐标调用 `silent_input` 向最深层子窗口投递后台消息。
3. **只读安装目录安全设计**  
   预编译 24 KB 原生辅助程序 `scripts/win-silent-helper.exe`（若源码克隆缺失二进制，首次启动会自动调用系统自带 `csc.exe` 编译至可写目录 `${PLUGIN_DATA}`），截图默认写入 `${PLUGIN_DATA}/shots` 并自动清理过期缓存。

## 环境要求

- **操作系统**：Windows 10 或 Windows 11（x64 / ARM64）
- **运行环境**：Node.js >= 18

## 开源协议

基于 [MIT License](./LICENSE) 开源。
