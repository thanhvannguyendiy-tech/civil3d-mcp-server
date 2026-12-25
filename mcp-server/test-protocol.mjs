import assert from "node:assert/strict";
import net from "node:net";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const SERVER_PATH = path.resolve(__dirname, "server.js");

const EXPECTED_CORE_TOOLS = [
  "c3d_status",
  "c3d_create_tin_surface",
  "c3d_create_alignment",
  "c3d_create_layout_profile",
  "c3d_run_lisp",
  "c3d_export_view_image",
];

function createMockBridgeServer() {
  const requests = [];

  const handlers = {
    ping: () => ({ ok: true, bridgeVersion: "1.0.0-mock" }),
    status: () => ({
      connected: true,
      product: "Autodesk Civil 3D (Mock)",
      bridgeVersion: "1.0.0-mock",
      openDocumentsCount: 1,
      activeDrawing: "Mock_Site.dwg",
    }),
    list_surfaces: () => ({
      count: 1,
      surfaces: [
        {
          name: "EG_Mock",
          type: "TinSurface",
          pointCount: 25,
          triangleCount: 32,
          minElevation: 10.2,
          maxElevation: 15.8,
        },
      ],
    }),
    run_lisp: (params) => ({
      expression: params.expression,
      result: "(2022 \"0\")",
      completed: true,
    }),
    get_drawing_summary: () => ({
      drawing: "Mock_Site.dwg",
      units: "Meters",
      civil3d: {
        surfaces: 1,
        alignments: 2,
        cogoPoints: 25,
      },
    }),
  };

  const tcpServer = net.createServer((socket) => {
    let buffer = "";
    socket.on("data", (chunk) => {
      buffer += chunk.toString("utf8");
      let idx = buffer.indexOf("\n");
      while (idx >= 0) {
        const line = buffer.slice(0, idx).trim();
        buffer = buffer.slice(idx + 1);
        idx = buffer.indexOf("\n");
        if (!line) continue;

        const req = JSON.parse(line);
        requests.push(req);

        let response;
        if (req.action === "list_surfaces" && req.params?.forceError) {
          response = { id: req.id, ok: false, errorType: "MockError", error: "Simulated bridge failure" };
        } else if (Object.prototype.hasOwnProperty.call(handlers, req.action)) {
          response = { id: req.id, ok: true, data: handlers[req.action](req.params || {}) };
        } else {
          response = {
            id: req.id,
            ok: false,
            errorType: "UnknownAction",
            error: `Unsupported mock action: ${req.action}`,
          };
        }
        socket.write(JSON.stringify(response) + "\n");
      }
    });
  });

  return new Promise((resolve, reject) => {
    tcpServer.on("error", reject);
    tcpServer.listen(0, "127.0.0.1", () => {
      const addr = tcpServer.address();
      resolve({ tcpServer, port: addr.port, requests });
    });
  });
}

function closeServer(server) {
  return new Promise((resolve) => server.close(() => resolve()));
}

function parseJsonToolText(result) {
  assert.ok(result?.content?.length > 0, "Expected non-empty tool content");
  return JSON.parse(result.content[0].text);
}

async function runTests() {
  // Test 1: Start mock loopback TCP bridge on OS-assigned ephemeral port
  const { tcpServer, port, requests } = await createMockBridgeServer();
  console.log(`[PASS] Test 1: Mock Civil 3D TCP bridge listening on 127.0.0.1:${port}`);

  const transport = new StdioClientTransport({
    command: process.execPath,
    args: [SERVER_PATH],
    env: {
      ...process.env,
      CIVIL3D_MCP_HOST: "127.0.0.1",
      CIVIL3D_MCP_PORT: String(port),
    },
    stderr: "pipe",
  });

  const client = new Client({ name: "civil3d-mcp-protocol-test", version: "1.0.0" });
  let mockClosed = false;

  try {
    // Test 2: Connect MCP client over stdio
    await client.connect(transport);
    console.log("[PASS] Test 2: Connected to server.js via StdioClientTransport");

    // Test 3: Verify tool inventory (36 tools including core tools)
    const toolsRes = await client.listTools();
    const toolNames = new Set(toolsRes.tools.map((t) => t.name));
    assert.equal(toolsRes.tools.length, 36, `Expected 36 MCP tools, got ${toolsRes.tools.length}`);
    for (const expected of EXPECTED_CORE_TOOLS) {
      assert.ok(toolNames.has(expected), `Missing expected core tool: ${expected}`);
    }
    console.log(`[PASS] Test 3: Verified ${toolsRes.tools.length} tools including all core Civil 3D tools`);

    // Test 4: Verify MCP resources
    const resourcesRes = await client.listResources();
    const resourceUris = new Set(resourcesRes.resources.map((r) => r.uri));
    assert.ok(resourceUris.has("civil3d://status"), "Missing resource civil3d://status");
    assert.ok(resourceUris.has("civil3d://summary"), "Missing resource civil3d://summary");
    console.log(`[PASS] Test 4: Verified resources (${[...resourceUris].join(", ")})`);

    // Test 5: Round-trip tool calls, resource read, and bridge error propagation
    const statusRes = await client.callTool({ name: "c3d_status", arguments: {} });
    assert.ok(!statusRes.isError, "c3d_status should succeed when mock bridge is online");
    const statusData = parseJsonToolText(statusRes);
    assert.equal(statusData.connected, true);
    assert.equal(statusData.activeDrawing, "Mock_Site.dwg");
    assert.equal(statusData.endpoint, `127.0.0.1:${port}`);

    const surfacesRes = await client.callTool({ name: "c3d_list_surfaces", arguments: {} });
    assert.ok(!surfacesRes.isError, "c3d_list_surfaces should succeed");
    const surfacesData = parseJsonToolText(surfacesRes);
    assert.equal(surfacesData.count, 1);
    assert.equal(surfacesData.surfaces[0].name, "EG_Mock");

    const lispRes = await client.callTool({
      name: "c3d_run_lisp",
      arguments: { expression: '(list (+ 2000 22) (getvar "CLAYER"))' },
    });
    assert.ok(!lispRes.isError, "c3d_run_lisp should succeed");
    const lispData = parseJsonToolText(lispRes);
    assert.equal(lispData.completed, true);
    assert.equal(lispData.result, '(2022 "0")');

    const summaryRes = await client.readResource({ uri: "civil3d://summary" });
    const summaryData = JSON.parse(summaryRes.contents[0].text);
    assert.equal(summaryData.drawing, "Mock_Site.dwg");
    assert.equal(summaryData.civil3d.alignments, 2);

    // Error propagation check (ok: false from bridge -> isError: true in MCP response)
    const errRes = await client.callTool({ name: "c3d_send_command", arguments: { command: "_REGENALL" } });
    assert.equal(errRes.isError, true, "Bridge ok=false must map to MCP isError=true");
    const errData = parseJsonToolText(errRes);
    assert.equal(errData.ok, false);
    assert.match(errData.error, /UnknownAction/);

    assert.ok(requests.length >= 5, `Expected at least 5 TCP bridge requests, saw ${requests.length}`);
    console.log(`[PASS] Test 5: Verified JSON round-trips, resource read, and error propagation (${requests.length} bridge calls)`);

    // Test 6: Graceful offline behavior after closing mock bridge
    await closeServer(tcpServer);
    mockClosed = true;

    const offlineStatusRes = await client.callTool({ name: "c3d_status", arguments: {} });
    assert.ok(!offlineStatusRes.isError, "c3d_status must return graceful JSON when bridge is offline");
    const offlineStatus = parseJsonToolText(offlineStatusRes);
    assert.equal(offlineStatus.connected, false);
    assert.equal(offlineStatus.endpoint, `127.0.0.1:${port}`);
    console.log("[PASS] Test 6: Verified graceful offline c3d_status ({ connected: false })");

    console.log("\nALL 6 PROTOCOL TESTS PASSED!");
  } finally {
    await client.close();
    if (!mockClosed) {
      await closeServer(tcpServer);
    }
  }
}

runTests().catch((err) => {
  console.error("\n[FAIL] Protocol test suite failed:", err);
  process.exit(1);
});
