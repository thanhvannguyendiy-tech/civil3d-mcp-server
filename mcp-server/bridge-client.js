import net from "node:net";
import fs from "node:fs";
import path from "node:path";
import os from "node:os";
import crypto from "node:crypto";
import { spawn, execFile } from "node:child_process";

export const BRIDGE_HOST = process.env.CIVIL3D_MCP_HOST || "127.0.0.1";
export const BRIDGE_PORT = Number.parseInt(process.env.CIVIL3D_MCP_PORT || "18765", 10);
export const ACAD_EXE =
  process.env.CIVIL3D_EXE || "C:\\Program Files\\Autodesk\\AutoCAD 2022\\acad.exe";
export const AEC_BASE_DBX =
  process.env.CIVIL3D_AECBASE_DBX || "C:\\Program Files\\Autodesk\\AutoCAD 2022\\AecBase.dbx";
export const BUNDLE_DLL = path.join(
  process.env.APPDATA || path.join(os.homedir(), "AppData", "Roaming"),
  "Autodesk",
  "ApplicationPlugins",
  "Civil3DMcpBridge.bundle",
  "Contents",
  "Civil3DMcpBridge.dll"
);

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export function isAcadRunning() {
  return new Promise((resolve) => {
    execFile(
      "tasklist",
      ["/FI", "IMAGENAME eq acad.exe", "/FO", "CSV", "/NH"],
      { windowsHide: true, timeout: 5000 },
      (err, stdout) => {
        if (err || !stdout) {
          resolve({ running: false, pids: [] });
          return;
        }
        const pids = [];
        for (const line of stdout.split(/\r?\n/)) {
          const trimmed = line.trim();
          if (trimmed.toLowerCase().startsWith('"acad.exe"')) {
            const cols = trimmed.split('","');
            if (cols.length >= 2) {
              const pid = Number.parseInt(cols[1].replace(/"/g, ""), 10);
              if (Number.isFinite(pid)) pids.push(pid);
            }
          }
        }
        resolve({ running: pids.length > 0, pids });
      }
    );
  });
}

export function sendBridgeRequest(action, params = {}, timeoutMs = 45000) {
  return new Promise((resolve, reject) => {
    const id = crypto.randomUUID();
    const payload = JSON.stringify({ id, action, params, timeoutMs }) + "\n";

    let settled = false;
    let buffer = "";

    const socket = net.createConnection({ host: BRIDGE_HOST, port: BRIDGE_PORT });
    socket.setNoDelay(true);

    const timer = setTimeout(() => {
      if (!settled) {
        settled = true;
        socket.destroy();
        reject(
          new Error(
            `Timed out waiting ${timeoutMs}ms for Civil 3D Bridge (${action}). Check whether Civil 3D has a modal dialog open or is waiting for command input.`
          )
        );
      }
    }, timeoutMs + 2000);

    const finish = (err, value) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      try {
        socket.end();
      } catch {
        // ignore
      }
      if (err) reject(err);
      else resolve(value);
    };

    socket.on("connect", () => {
      socket.write(payload, "utf8");
    });

    socket.on("data", (chunk) => {
      buffer += chunk.toString("utf8");
      const newlineIdx = buffer.indexOf("\n");
      if (newlineIdx >= 0) {
        const line = buffer.slice(0, newlineIdx).trim();
        if (!line) return;
        try {
          const resp = JSON.parse(line);
          if (resp.ok) {
            finish(null, resp.data);
          } else {
            const errMsg = resp.error || "Civil 3D bridge returned an error.";
            const errType = resp.errorType ? `[${resp.errorType}] ` : "";
            finish(new Error(errType + errMsg));
          }
        } catch (parseErr) {
          finish(new Error(`Invalid JSON from Civil 3D bridge: ${parseErr.message}`));
        }
      }
    });

    socket.on("error", (err) => {
      if (err.code === "ECONNREFUSED") {
        finish(
          new Error(
            `Cannot connect to Civil 3D Bridge at ${BRIDGE_HOST}:${BRIDGE_PORT} (ECONNREFUSED). ` +
              `Civil 3D 2022 may not be running yet (use c3d_launch) or Civil3DMcpBridge.dll is not loaded yet (run NETLOAD or MCPSTART inside Civil 3D).`
          )
        );
      } else {
        finish(new Error(`Bridge connection error (${err.code || "ERR"}): ${err.message}`));
      }
    });

    socket.on("close", () => {
      if (!settled) {
        finish(new Error("Connection to Civil 3D Bridge closed before a response was received."));
      }
    });
  });
}

export async function pingBridge(timeoutMs = 2500) {
  try {
    const data = await sendBridgeRequest("ping", {}, timeoutMs);
    return { reachable: true, data };
  } catch (err) {
    return { reachable: false, error: err.message };
  }
}

export function tryAttachNetloadViaCom() {
  return new Promise((resolve) => {
    if (!fs.existsSync(BUNDLE_DLL)) {
      resolve({ attempted: false, ok: false, error: `Bridge DLL not found at ${BUNDLE_DLL}` });
      return;
    }
    const dllLispPath = BUNDLE_DLL.replace(/\\/g, "/");
    const psScript = `
$ErrorActionPreference = 'Stop'
$app = $null
foreach ($progId in @('AutoCAD.Application.24.1', 'AutoCAD.Application.24', 'AutoCAD.Application')) {
    try { $app = [System.Runtime.InteropServices.Marshal]::GetActiveObject($progId); if ($app) { break } } catch {}
}
if (-not $app) { throw 'No active AutoCAD/Civil 3D COM instance found.' }
$doc = $app.ActiveDocument
if (-not $doc) { throw 'Civil 3D is running but has no active document yet.' }
$doc.SendCommand('(command "_.NETLOAD" "${dllLispPath}") ')
Write-Output 'SENT'
`;
    execFile(
      "powershell.exe",
      ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", psScript],
      { windowsHide: true, timeout: 12000 },
      (err, stdout, stderr) => {
        if (err) {
          resolve({
            attempted: true,
            ok: false,
            error: (stderr || err.message || "").trim(),
          });
          return;
        }
        resolve({ attempted: true, ok: stdout.includes("SENT"), output: stdout.trim() });
      }
    );
  });
}

export async function launchCivil3D({
  drawingPath = "",
  profile = "<<C3D_Metric>>",
  waitForBridge = true,
  timeoutSec = 90,
} = {}) {
  const existingPing = await pingBridge(2000);
  if (existingPing.reachable) {
    let opened = null;
    if (drawingPath) {
      opened = await sendBridgeRequest("open_drawing", { filePath: drawingPath }, 30000);
    }
    return {
      alreadyRunning: true,
      bridgeConnected: true,
      bridge: existingPing.data,
      openedDrawing: opened,
    };
  }

  const proc = await isAcadRunning();
  if (proc.running) {
    const comRes = await tryAttachNetloadViaCom();
    if (waitForBridge) {
      const deadline = Date.now() + Math.min(timeoutSec, 30) * 1000;
      while (Date.now() < deadline) {
        const p = await pingBridge(1500);
        if (p.reachable) {
          let opened = null;
          if (drawingPath) {
            opened = await sendBridgeRequest("open_drawing", { filePath: drawingPath }, 30000);
          }
          return {
            alreadyRunning: true,
            attachedViaComNetload: comRes.ok,
            bridgeConnected: true,
            bridge: p.data,
            openedDrawing: opened,
          };
        }
        await sleep(1000);
      }
    }
    return {
      alreadyRunning: true,
      pids: proc.pids,
      bridgeConnected: false,
      comNetloadAttempt: comRes,
      hint: "Civil 3D is already running (may still be starting up or waiting on Start Tab). Once a drawing is open, run MCPSTART or NETLOAD Civil3DMcpBridge.dll if needed.",
    };
  }

  if (!fs.existsSync(ACAD_EXE)) {
    throw new Error(`Civil 3D 2022 executable not found at: ${ACAD_EXE}`);
  }

  const args = [
    "/ld",
    AEC_BASE_DBX,
    "/p",
    profile,
    "/product",
    "C3D",
    "/language",
    "en-US",
  ];
  if (drawingPath) {
    const fullDwg = path.resolve(drawingPath);
    if (!fs.existsSync(fullDwg)) {
      throw new Error(`Drawing file not found: ${fullDwg}`);
    }
    args.push(fullDwg);
  }

  const child = spawn(ACAD_EXE, args, {
    detached: true,
    stdio: "ignore",
    windowsHide: false,
  });
  child.unref();

  if (!waitForBridge) {
    return {
      launched: true,
      pid: child.pid,
      profile,
      bridgeConnected: false,
      note: "Civil 3D 2022 Metric launch initiated. Call c3d_status to verify when the bridge comes online.",
    };
  }

  const deadline = Date.now() + Math.max(15, Math.min(timeoutSec, 240)) * 1000;
  while (Date.now() < deadline) {
    await sleep(1500);
    const p = await pingBridge(1500);
    if (p.reachable) {
      return {
        launched: true,
        pid: child.pid,
        profile,
        bridgeConnected: true,
        bridge: p.data,
      };
    }
  }

  return {
    launched: true,
    pid: child.pid,
    profile,
    bridgeConnected: false,
    warning: `Civil 3D was launched, but the bridge did not answer within ${timeoutSec}s. Civil 3D may still be initializing or showing a startup dialog.`,
  };
}
