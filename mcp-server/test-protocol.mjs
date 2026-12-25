import assert from "node:assert/strict";
import fs from "node:fs";
import net from "node:net";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const SERVER_PATH = path.resolve(__dirname, "server.js");
const EXAMPLES_DIR = path.resolve(__dirname, "..", "examples");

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
    create_cogo_points: (params) => ({
      createdCount: Array.isArray(params.points) ? params.points.length : 0,
      source: params.csvPath || "json",
      echoDryRun: Boolean(params.dryRun),
      echoUnits: params.expectedUnits || null,
      echoCrs: params.expectedCoordinateSystem || null,
      echoOrder: params.coordinateOrder || "EN",
    }),
    draw_entities: (params) => ({
      createdCount: Array.isArray(params.entities) ? params.entities.length : 0,
      echoDryRun: Boolean(params.dryRun),
      echoUnits: params.expectedUnits || null,
      echoCrs: params.expectedCoordinateSystem || null,
      echoOrder: params.coordinateOrder || "EN",
    }),
    create_alignment: (params) => ({
      name: params.name,
      startingStation: params.startingStation ?? 0,
      piCount: Array.isArray(params.points) ? params.points.length : 0,
      warnings: [],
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

    // Test 7: Validate schema completeness across all 36 tools & round-trip COGO/Alignment calls
    for (const tool of toolsRes.tools) {
      assert.ok(
        typeof tool.description === "string" && tool.description.trim().length > 10,
        `Tool ${tool.name} must have a meaningful description`
      );
      assert.ok(
        tool.inputSchema && tool.inputSchema.type === "object",
        `Tool ${tool.name} must expose a valid object inputSchema`
      );
    }
    const cogoRes = await client.callTool({
      name: "c3d_create_cogo_points",
      arguments: {
        points: [
          { x: 10, y: 10, z: 10.5, rawDescription: "TN" },
          { x: 35, y: 10, z: 11.923, rawDescription: "TN" },
        ],
      },
    });
    assert.ok(!cogoRes.isError, "c3d_create_cogo_points should succeed");
    assert.equal(parseJsonToolText(cogoRes).createdCount, 2);

    const alignRes = await client.callTool({
      name: "c3d_create_alignment",
      arguments: {
        name: "Road_Centerline",
        startingStation: 0,
        points: [
          { x: 15, y: 20 },
          { x: 60, y: 20, radius: 20 },
          { x: 100, y: 80 },
        ],
      },
    });
    assert.ok(!alignRes.isError, "c3d_create_alignment should succeed");
    const alignData = parseJsonToolText(alignRes);
    assert.equal(alignData.name, "Road_Centerline");
    assert.equal(alignData.piCount, 3);
    console.log("[PASS] Test 7: Validated all 36 tool schemas & COGO/Alignment round-trips");

    // Test 8: Validate bundled sample survey CSV and MCP client config examples
    const csvLines = fs
      .readFileSync(path.join(EXAMPLES_DIR, "sample_survey_penzd.csv"), "utf8")
      .trim()
      .split(/\r?\n/);
    assert.equal(csvLines.length, 25, `Expected 25 PENZD rows, got ${csvLines.length}`);
    for (const [idx, line] of csvLines.entries()) {
      const cols = line.split(",");
      assert.equal(cols.length, 5, `Row ${idx + 1} must have 5 PENZD columns`);
      assert.ok(Number.isFinite(Number(cols[0])), `Row ${idx + 1} point number must be numeric`);
      assert.ok(Number.isFinite(Number(cols[1])), `Row ${idx + 1} easting must be numeric`);
      assert.ok(Number.isFinite(Number(cols[2])), `Row ${idx + 1} northing must be numeric`);
      assert.ok(Number.isFinite(Number(cols[3])), `Row ${idx + 1} elevation must be numeric`);
      assert.ok(cols[4].trim().length > 0, `Row ${idx + 1} description must be non-empty`);
    }
    for (const cfgFile of ["claude_desktop_config.json", "cursor_mcp.json"]) {
      const cfg = JSON.parse(fs.readFileSync(path.join(EXAMPLES_DIR, cfgFile), "utf8"));
      assert.ok(cfg?.mcpServers?.civil3d, `${cfgFile} must define mcpServers.civil3d`);
      assert.equal(cfg.mcpServers.civil3d.command, "node", `${cfgFile} command must be node`);
    }
    console.log("[PASS] Test 8: Validated sample_survey_penzd.csv (25 rows) & client JSON examples");

    // Test 9: Verify MCP ToolAnnotations across all 36 tools
    const toolByName = new Map(toolsRes.tools.map((t) => [t.name, t]));
    for (const tool of toolsRes.tools) {
      assert.ok(tool.annotations, `Tool ${tool.name} must define MCP annotations`);
      assert.equal(
        typeof tool.annotations.readOnlyHint,
        "boolean",
        `Tool ${tool.name} annotations.readOnlyHint must be boolean`
      );
      assert.equal(
        typeof tool.annotations.destructiveHint,
        "boolean",
        `Tool ${tool.name} annotations.destructiveHint must be boolean`
      );
    }
    for (const roName of [
      "c3d_status",
      "c3d_list_surfaces",
      "c3d_query_entities",
      "c3d_sample_surface_elevation",
      "c3d_list_alignments",
    ]) {
      assert.equal(toolByName.get(roName).annotations.readOnlyHint, true, `${roName} must be readOnlyHint=true`);
      assert.equal(toolByName.get(roName).annotations.destructiveHint, false, `${roName} must be destructiveHint=false`);
    }
    for (const writeName of ["c3d_create_cogo_points", "c3d_create_alignment", "c3d_draw_entities"]) {
      assert.equal(toolByName.get(writeName).annotations.readOnlyHint, false, `${writeName} must be readOnlyHint=false`);
    }
    for (const destName of ["c3d_modify_entities", "c3d_run_lisp", "c3d_send_command"]) {
      assert.equal(toolByName.get(destName).annotations.destructiveHint, true, `${destName} must be destructiveHint=true`);
    }
    console.log("[PASS] Test 9: Verified MCP ToolAnnotations across all 36 tools");

    // Test 10: Verify Layer 2 safety params forwarding & invalid enum rejection
    const guardCogo = await client.callTool({
      name: "c3d_create_cogo_points",
      arguments: {
        points: [{ x: 2324500.5, y: 582100.2, z: 12.3, rawDescription: "TN" }],
        dryRun: true,
        expectedUnits: "Meters",
        expectedCoordinateSystem: "VN-2000",
        coordinateOrder: "NE",
      },
    });
    assert.ok(!guardCogo.isError, "c3d_create_cogo_points with safety params should succeed");
    const guardCogoData = parseJsonToolText(guardCogo);
    assert.equal(guardCogoData.echoDryRun, true);
    assert.equal(guardCogoData.echoUnits, "Meters");
    assert.equal(guardCogoData.echoCrs, "VN-2000");
    assert.equal(guardCogoData.echoOrder, "NE");

    const guardDraw = await client.callTool({
      name: "c3d_draw_entities",
      arguments: {
        entities: [{ type: "line", start: [0, 0, 0], end: [10, 5, 0] }],
        dryRun: true,
        expectedUnits: "Meters",
        coordinateOrder: "NE",
      },
    });
    assert.ok(!guardDraw.isError, "c3d_draw_entities with safety params should succeed");
    assert.equal(parseJsonToolText(guardDraw).echoDryRun, true);

    const badUnits = await client.callTool({
      name: "c3d_create_cogo_points",
      arguments: {
        points: [{ x: 1, y: 2, z: 3 }],
        expectedUnits: "LightYears",
      },
    });
    assert.equal(badUnits.isError, true, "Invalid expectedUnits enum must be rejected by Zod");

    const badCoord = await client.callTool({
      name: "c3d_create_cogo_points",
      arguments: {
        points: [{ x: 1e309, y: 2, z: 3 }],
      },
    });
    assert.equal(badCoord.isError, true, "Non-finite coordinates must be rejected by Zod");
    console.log("[PASS] Test 10: Verified dryRun/units/CRS/NE forwarding & invalid-param rejection");

    // Test 11: Verify CIVIL3D_MCP_READ_ONLY=true blocks write/destructive calls before touching bridge
    const roTransport = new StdioClientTransport({
      command: process.execPath,
      args: [SERVER_PATH],
      env: {
        ...process.env,
        CIVIL3D_MCP_HOST: "127.0.0.1",
        CIVIL3D_MCP_PORT: String(port),
        CIVIL3D_MCP_READ_ONLY: "true",
        CIVIL3D_MCP_EXPECTED_UNITS: "Meters",
      },
      stderr: "pipe",
    });
    const roClient = new Client({ name: "civil3d-mcp-readonly-test", version: "1.2.0" });
    await roClient.connect(roTransport);
    try {
      const roStatus = parseJsonToolText(await roClient.callTool({ name: "c3d_status", arguments: {} }));
      assert.equal(roStatus.readOnlyMode, true);
      assert.equal(roStatus.defaultExpectedUnits, "Meters");

      const roRead = await roClient.callTool({ name: "c3d_list_surfaces", arguments: {} });
      assert.ok(!roRead.isError, "Read tool must still work in CIVIL3D_MCP_READ_ONLY mode");

      const bridgeCountBefore = requests.length;
      for (const blockedTool of [
        { name: "c3d_draw_entities", arguments: { entities: [{ type: "point", position: [0, 0, 0] }] } },
        { name: "c3d_modify_entities", arguments: { handles: ["1A"], delete: true } },
        { name: "c3d_run_lisp", arguments: { expression: '(+ 1 1)' } },
      ]) {
        const res = await roClient.callTool(blockedTool);
        assert.equal(res.isError, true, `${blockedTool.name} must be blocked in read-only mode`);
        assert.match(res.content[0].text, /CIVIL3D_MCP_READ_ONLY/);
      }
      assert.equal(
        requests.length,
        bridgeCountBefore,
        "Blocked write/destructive calls must NOT reach the TCP bridge"
      );
      console.log("[PASS] Test 11: Verified CIVIL3D_MCP_READ_ONLY=true isolates reads and blocks writes");
    } finally {
      await roClient.close();
    }

    // Test 6: Graceful offline behavior after closing mock bridge
    await closeServer(tcpServer);
    mockClosed = true;

    const offlineStatusRes = await client.callTool({ name: "c3d_status", arguments: {} });
    assert.ok(!offlineStatusRes.isError, "c3d_status must return graceful JSON when bridge is offline");
    const offlineStatus = parseJsonToolText(offlineStatusRes);
    assert.equal(offlineStatus.connected, false);
    assert.equal(offlineStatus.endpoint, `127.0.0.1:${port}`);
    console.log("[PASS] Test 6: Verified graceful offline c3d_status ({ connected: false })");

    console.log("\nALL 11 PROTOCOL TESTS PASSED!");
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
