#!/usr/bin/env node
// windows-silent MCP Stdio Server (zero external dependencies, read-only PLUGIN_ROOT safe)
import { spawn, spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import readline from "node:readline";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const BUNDLED_EXE = path.join(__dirname, "win-silent-helper.exe");
const HELPER_CS = path.join(__dirname, "WinSilentHelper.cs");
const SERVER_INFO = { name: "windows-silent", version: "1.0.0" };

function resolveHelperExe() {
  if (fs.existsSync(BUNDLED_EXE)) return BUNDLED_EXE;
  const dataRoot = process.env.PLUGIN_DATA || path.join(os.tmpdir(), "windows-silent-data");
  fs.mkdirSync(dataRoot, { recursive: true });
  const fallbackExe = path.join(dataRoot, "win-silent-helper.exe");
  if (fs.existsSync(fallbackExe)) return fallbackExe;

  const winDir = process.env.WINDIR || "C:\\Windows";
  const fwDir = path.join(winDir, "Microsoft.NET", "Framework64", "v4.0.30319");
  const csc = path.join(fwDir, "csc.exe");
  const wpf = path.join(fwDir, "WPF");
  if (!fs.existsSync(csc) || !fs.existsSync(HELPER_CS)) {
    throw new Error(`Helper executable not found and csc.exe unavailable (${csc})`);
  }
  const res = spawnSync(
    csc,
    [
      "/nologo",
      "/optimize+",
      "/target:exe",
      "/r:System.Drawing.dll",
      "/r:System.Web.Extensions.dll",
      `/r:${path.join(wpf, "UIAutomationClient.dll")}`,
      `/r:${path.join(wpf, "UIAutomationTypes.dll")}`,
      `/r:${path.join(wpf, "WindowsBase.dll")}`,
      `/out:${fallbackExe}`,
      HELPER_CS
    ],
    { encoding: "utf8", windowsHide: true }
  );
  if (res.status !== 0) {
    throw new Error(`Failed to compile WinSilentHelper.cs: ${res.stdout || res.stderr}`);
  }
  return fallbackExe;
}

// shortcut: single serialized helper queue (1 UI op at a time), add worker pool only if parallel multi-window polling is ever needed
class SilentHelperClient {
  constructor() {
    this.proc = null;
    this.rl = null;
    this.pending = [];
  }

  ensureStarted() {
    if (this.proc && !this.proc.killed) return;
    if (process.platform !== "win32") {
      throw new Error("windows-silent only supports Windows 10/11 hosts.");
    }
    const exePath = resolveHelperExe();
    this.proc = spawn(exePath, [], {
      stdio: ["pipe", "pipe", "pipe"],
      windowsHide: true,
      env: process.env
    });
    this.proc.stdin.setDefaultEncoding("utf8");
    this.rl = readline.createInterface({
      input: this.proc.stdout,
      crlfDelay: Infinity
    });
    this.rl.on("line", (line) => {
      const item = this.pending.shift();
      if (!item) return;
      clearTimeout(item.timer);
      try {
        item.resolve(JSON.parse(line));
      } catch (err) {
        item.reject(new Error(`Invalid JSON from helper: ${err.message}`));
      }
    });
    const failAll = (reason) => {
      while (this.pending.length > 0) {
        const item = this.pending.shift();
        clearTimeout(item.timer);
        item.reject(new Error(reason));
      }
      this.proc = null;
      this.rl = null;
    };
    this.proc.on("exit", (code) => failAll(`Helper exited (code=${code})`));
    this.proc.on("error", (err) => failAll(`Helper error: ${err.message}`));
  }

  call(cmd, args = {}, timeoutMs = 20000) {
    this.ensureStarted();
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        const idx = this.pending.findIndex((p) => p.timer === timer);
        if (idx !== -1) this.pending.splice(idx, 1);
        try { this.proc?.kill(); } catch {}
        this.proc = null;
        reject(new Error(`Helper timed out after ${timeoutMs}ms on ${cmd}`));
      }, timeoutMs);
      this.pending.push({ resolve, reject, timer });
      const payload = JSON.stringify({ ...args, cmd }) + "\n";
      this.proc.stdin.write(payload, "utf8");
    });
  }

  close() {
    try { this.proc?.kill(); } catch {}
    this.proc = null;
  }
}

const helper = new SilentHelperClient();

const TOOLS = [
  {
    name: "list_windows",
    description:
      "List visible Windows desktop applications silently without changing focus. Returns hwnd (hex), title, processName, pid, className, isMinimized, and screen bounds.",
    inputSchema: {
      type: "object",
      properties: {
        query: {
          type: "string",
          description: "Optional case-insensitive substring matching window title, processName, or className."
        },
        includeUntitled: {
          type: "boolean",
          description: "Include visible windows with empty titles (default false)."
        }
      }
    }
  },
  {
    name: "inspect_window",
    description:
      "Read a window's Windows UI Automation (UIA) control tree silently in the background (0 mouse movement, 0 focus theft). Returns element index, controlType, name, automationId, current value, supported silent patterns, and window-relative coordinates.",
    inputSchema: {
      type: "object",
      properties: {
        hwnd: { type: "string", description: "Target window handle from list_windows (e.g. '0x1234AB')." },
        windowTitle: { type: "string", description: "Fallback substring match on window title or processName if hwnd is omitted." },
        filter: { type: "string", description: "Optional case-insensitive filter on control name, automationId, controlType, or value." },
        interactiveOnly: { type: "boolean", description: "Only return controls with actionable UIA patterns (default false)." },
        maxDepth: { type: "integer", description: "Max UIA traversal depth (1-14, default 6)." },
        maxElements: { type: "integer", description: "Max controls returned (10-400, default 180)." },
        restoreMinimized: { type: "boolean", description: "If minimized, restore silently at bottom of Z-order without activating (default true)." }
      }
    }
  },
  {
    name: "act_element",
    description:
      "Interact with a UIA control silently in the background via COM patterns (Invoke, SetValue, Toggle, Select, Expand/Collapse, ScrollIntoView) — never moves the user's mouse or steals active focus.",
    inputSchema: {
      type: "object",
      properties: {
        hwnd: { type: "string", description: "Target window handle (e.g. '0x1234AB')." },
        windowTitle: { type: "string", description: "Fallback window title/process substring if hwnd is omitted." },
        elementIndex: { type: "integer", description: "1-based index returned by the most recent inspect_window call on this hwnd." },
        automationId: { type: "string", description: "Match control by exact AutomationId when elementIndex is omitted." },
        name: { type: "string", description: "Match control by case-insensitive name substring when elementIndex is omitted." },
        controlType: { type: "string", description: "Optional ControlType filter (e.g. 'Button', 'Edit', 'MenuItem', 'CheckBox')." },
        action: {
          type: "string",
          enum: ["invoke", "set_value", "toggle", "select", "expand", "collapse", "scroll_into_view"],
          description: "Silent UIA pattern action to run (default 'invoke')."
        },
        text: { type: "string", description: "Text value to set when action='set_value'." },
        restoreMinimized: { type: "boolean", description: "Restore minimized window silently at bottom Z-order if needed (default true)." }
      },
      required: ["action"]
    }
  },
  {
    name: "silent_input",
    description:
      "Send background Win32 messages (PostMessageW) directly to the deepest child HWND at window-relative (x, y) without moving the physical cursor or stealing window focus. Use as fallback for custom-drawn controls without UIA patterns.",
    inputSchema: {
      type: "object",
      properties: {
        hwnd: { type: "string", description: "Target window handle (e.g. '0x1234AB')." },
        windowTitle: { type: "string", description: "Fallback window title/process substring if hwnd is omitted." },
        kind: {
          type: "string",
          enum: ["left_click", "double_click", "right_click", "wheel", "text", "key"],
          description: "Background message input type."
        },
        x: { type: "integer", description: "X pixel offset relative to target window's top-left (matches screenshot_window 1:1)." },
        y: { type: "integer", description: "Y pixel offset relative to target window's top-left (matches screenshot_window 1:1)." },
        text: { type: "string", description: "Unicode string to send via WM_CHAR when kind='text'." },
        key: { type: "string", description: "Key name when kind='key' (Enter, Escape, Tab, Space, Backspace, Delete, Up/Down/Left/Right, F1-F12, A-Z, 0-9)." },
        delta: { type: "integer", description: "Wheel delta when kind='wheel' (default -120 = scroll down, 120 = scroll up)." },
        restoreMinimized: { type: "boolean", description: "Restore minimized window silently at bottom Z-order if needed (default true)." }
      },
      required: ["kind"]
    }
  },
  {
    name: "screenshot_window",
    description:
      "Capture an offscreen 1:1 PNG screenshot of a desktop window via PrintWindow(PW_RENDERFULLCONTENT) even when occluded behind other windows — never brings window to foreground. Saves PNG to disk and returns its path and dimensions.",
    inputSchema: {
      type: "object",
      properties: {
        hwnd: { type: "string", description: "Target window handle (e.g. '0x1234AB')." },
        windowTitle: { type: "string", description: "Fallback window title/process substring if hwnd is omitted." },
        outputPath: { type: "string", description: "Optional absolute file path for the saved PNG." },
        restoreMinimized: { type: "boolean", description: "If minimized, restore silently at Z-order bottom without activating before capture (default true)." }
      }
    }
  }
];

async function executeTool(name, args) {
  const res = await helper.call(name, args || {});
  if (!res || res.ok === false) {
    return {
      isError: true,
      content: [{ type: "text", text: `Error: ${res?.error || "Unknown helper failure"}` }]
    };
  }
  return {
    content: [{ type: "text", text: JSON.stringify(res, null, 2) }]
  };
}

function startMcpStdio() {
  let useContentLength = null;
  let buffer = Buffer.alloc(0);

  const sendMessage = (msg) => {
    const json = JSON.stringify(msg);
    if (useContentLength) {
      const byteLen = Buffer.byteLength(json, "utf8");
      process.stdout.write(`Content-Length: ${byteLen}\r\n\r\n${json}`);
    } else {
      process.stdout.write(`${json}\n`);
    }
  };

  const handleRequest = async (msg) => {
    if (!msg || typeof msg !== "object") return;
    const { id, method, params } = msg;
    const isNotification = id === undefined || id === null;

    try {
      if (method === "initialize") {
        const clientProto = params?.protocolVersion || "2024-11-05";
        sendMessage({
          jsonrpc: "2.0",
          id,
          result: {
            protocolVersion: clientProto,
            capabilities: { tools: {} },
            serverInfo: SERVER_INFO
          }
        });
        return;
      }
      if (isNotification) return;

      if (method === "ping") {
        sendMessage({ jsonrpc: "2.0", id, result: {} });
        return;
      }
      if (method === "tools/list") {
        sendMessage({ jsonrpc: "2.0", id, result: { tools: TOOLS } });
        return;
      }
      if (method === "resources/list") {
        sendMessage({ jsonrpc: "2.0", id, result: { resources: [] } });
        return;
      }
      if (method === "prompts/list") {
        sendMessage({ jsonrpc: "2.0", id, result: { prompts: [] } });
        return;
      }
      if (method === "tools/call") {
        const toolName = params?.name;
        const toolArgs = params?.arguments || {};
        if (!TOOLS.some((t) => t.name === toolName)) {
          sendMessage({
            jsonrpc: "2.0",
            id,
            error: { code: -32602, message: `Unknown tool: ${toolName}` }
          });
          return;
        }
        const result = await executeTool(toolName, toolArgs);
        sendMessage({ jsonrpc: "2.0", id, result });
        return;
      }

      sendMessage({
        jsonrpc: "2.0",
        id,
        error: { code: -32601, message: `Method not found: ${method}` }
      });
    } catch (err) {
      if (!isNotification) {
        sendMessage({
          jsonrpc: "2.0",
          id,
          error: { code: -32603, message: err instanceof Error ? err.message : String(err) }
        });
      }
    }
  };

  const drainBuffer = () => {
    while (buffer.length > 0) {
      if (useContentLength === null) {
        const preview = buffer.subarray(0, Math.min(buffer.length, 32)).toString("utf8").trimStart();
        if (!preview) return;
        useContentLength = /^content-length:/i.test(preview);
      }

      if (useContentLength) {
        const headerEnd = buffer.indexOf("\r\n\r\n");
        if (headerEnd === -1) return;
        const headerStr = buffer.subarray(0, headerEnd).toString("utf8");
        const match = headerStr.match(/content-length:\s*(\d+)/i);
        if (!match) {
          buffer = buffer.subarray(headerEnd + 4);
          continue;
        }
        const bodyLen = parseInt(match[1], 10);
        const totalLen = headerEnd + 4 + bodyLen;
        if (buffer.length < totalLen) return;
        const rawJson = buffer.subarray(headerEnd + 4, totalLen).toString("utf8");
        buffer = buffer.subarray(totalLen);
        try { void handleRequest(JSON.parse(rawJson)); } catch {}
      } else {
        const nlIdx = buffer.indexOf(0x0a);
        if (nlIdx === -1) return;
        const rawLine = buffer.subarray(0, nlIdx).toString("utf8").trim();
        buffer = buffer.subarray(nlIdx + 1);
        if (!rawLine) continue;
        try { void handleRequest(JSON.parse(rawLine)); } catch {}
      }
    }
  };

  process.stdin.on("data", (chunk) => {
    buffer = Buffer.concat([buffer, chunk]);
    drainBuffer();
  });

  const cleanExit = () => {
    helper.close();
    process.exit(0);
  };
  process.stdin.on("end", cleanExit);
  process.on("SIGINT", cleanExit);
  process.on("SIGTERM", cleanExit);
  if (process.platform === "win32") process.on("SIGBREAK", cleanExit);
}

async function runCli() {
  const toolName = process.argv[3];
  const rawArgs = process.argv[4] || "{}";
  try {
    const res = await executeTool(toolName, JSON.parse(rawArgs));
    process.stdout.write(res.content[0].text + "\n");
    process.exitCode = res.isError ? 1 : 0;
  } finally {
    helper.close();
  }
}

if (process.argv[2] === "--cli") {
  void runCli();
} else {
  startMcpStdio();
}
