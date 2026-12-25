import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const SERVER_PATH = path.resolve(__dirname, "server.js");
const SCREENSHOT_PATH = path.join(os.tmpdir(), "civil3d_mcp_live_verify.png");

function parseToolResult(res) {
  const txt = res?.content?.[0]?.text || "";
  let parsed = null;
  try {
    parsed = JSON.parse(txt);
  } catch {
    parsed = txt;
  }
  if (res?.isError) {
    throw new Error(`Tool returned isError=true: ${txt}`);
  }
  return parsed;
}

async function run() {
  const transport = new StdioClientTransport({
    command: process.execPath,
    args: [SERVER_PATH],
    env: { ...process.env },
    stderr: "pipe",
  });

  if (transport.stderr) {
    transport.stderr.on("data", (d) => process.stderr.write("[server stderr] " + d.toString()));
  }

  const client = new Client({ name: "civil3d-e2e-verifier", version: "1.0.0" });
  await client.connect(transport);

  try {
    console.log("1) Listing MCP tools & resources...");
    const toolsRes = await client.listTools();
    const resourcesRes = await client.listResources();
    console.log(`   Tools: ${toolsRes.tools.length}, Resources: ${resourcesRes.resources.length}`);
    if (toolsRes.tools.length < 30) {
      throw new Error(`Expected >= 30 tools, got ${toolsRes.tools.length}`);
    }

    console.log("2) Checking initial c3d_status...");
    const st0 = parseToolResult(await client.callTool({ name: "c3d_status", arguments: {} }));
    console.log(`   Initial connected=${st0.connected}, acadRunning=${st0.acadRunning}`);

    if (!st0.connected) {
      console.log("3) Launching Civil 3D 2022 Metric via c3d_launch (waiting up to 150s)...");
      const launchRes = parseToolResult(
        await client.callTool({
          name: "c3d_launch",
          arguments: { profile: "<<C3D_Metric>>", waitForBridge: true, timeoutSec: 150 },
        })
      );
      console.log("   Launch result:", JSON.stringify(launchRes));
      if (!launchRes.bridgeConnected) {
        throw new Error("Civil 3D bridge did not connect after launch.");
      }
    } else {
      console.log("3) Civil 3D bridge already connected!");
    }

    // Wait briefly until an active document exists, or create a fresh Metric drawing
    let st1 = parseToolResult(await client.callTool({ name: "c3d_status", arguments: {} }));
    console.log(
      `4) Connected status: product=${st1.product}, acadVersion=${st1.acadVersion}, openDocs=${st1.openDocumentsCount}`
    );

    console.log("5) Creating fresh Civil 3D Metric drawing via c3d_new_drawing...");
    const newDoc = parseToolResult(await client.callTool({ name: "c3d_new_drawing", arguments: {} }));
    console.log("   New drawing:", JSON.stringify(newDoc));

    console.log("6) Listing styles...");
    const styles = parseToolResult(await client.callTool({ name: "c3d_list_styles", arguments: {} }));
    console.log(
      `   Styles found: surface=${styles.surfaceStyles.length}, alignment=${styles.alignmentStyles.length}, profile=${styles.profileStyles.length}`
    );

    console.log("7) Creating layer & drawing entities...");
    const layer = parseToolResult(
      await client.callTool({
        name: "c3d_create_or_update_layer",
        arguments: { name: "MCP-VERIFY", colorIndex: 4, setCurrent: true },
      })
    );
    const drawn = parseToolResult(
      await client.callTool({
        name: "c3d_draw_entities",
        arguments: {
          defaultLayer: "MCP-VERIFY",
          entities: [
            {
              type: "polyline",
              closed: true,
              points: [
                [0, 0],
                [120, 0],
                [120, 100],
                [0, 100],
              ],
            },
            {
              type: "mtext",
              position: [5, 106, 0],
              content: "CIVIL 3D 2022 MCP LIVE TEST",
              height: 4.0,
            },
          ],
        },
      })
    );
    console.log(`   Layer=${layer.name}, Drawn=${drawn.createdCount} entities`);

    console.log("8) Creating 25 COGO Points (5x5 survey grid)...");
    const pts = [];
    for (let ix = 0; ix < 5; ix++) {
      for (let iy = 0; iy < 5; iy++) {
        const x = 10 + ix * 25;
        const y = 10 + iy * 20;
        const z = Number((10.0 + 0.03 * x + 0.02 * y + Math.sin(ix) * 0.8).toFixed(3));
        pts.push({ x, y, z, rawDescription: "TN" });
      }
    }
    const cogoRes = parseToolResult(
      await client.callTool({ name: "c3d_create_cogo_points", arguments: { points: pts } })
    );
    console.log(`   COGO points created=${cogoRes.createdCount}`);
    if (cogoRes.createdCount !== 25) {
      throw new Error(`Expected 25 COGO points, got ${cogoRes.createdCount}`);
    }

    console.log("9) Creating Point Group PG_TN...");
    const pgRes = parseToolResult(
      await client.callTool({
        name: "c3d_create_point_group",
        arguments: { name: "PG_TN", includeRawDescriptions: "TN*" },
      })
    );
    console.log(`   PointGroup=${pgRes.name}, pointsCount=${pgRes.pointsCount}`);

    console.log("10) Creating TIN Surface EG_TuNhien from PG_TN...");
    const surfRes = parseToolResult(
      await client.callTool({
        name: "c3d_create_tin_surface",
        arguments: { name: "EG_TuNhien", pointGroupNames: ["PG_TN"] },
      })
    );
    console.log(
      `   Surface=${surfRes.name}, points=${surfRes.pointCount}, triangles=${surfRes.triangleCount}, minZ=${surfRes.minElevation}, maxZ=${surfRes.maxElevation}`
    );

    console.log("11) Sampling surface elevations & slopes...");
    const sampleRes = parseToolResult(
      await client.callTool({
        name: "c3d_sample_surface_elevation",
        arguments: {
          surfaceName: "EG_TuNhien",
          points: [
            { x: 25, y: 30, label: "P1" },
            { x: 60, y: 50, label: "P2" },
            { x: 95, y: 70, label: "P3" },
          ],
        },
      })
    );
    console.log(
      `   Sampled=${sampleRes.onSurfaceCount}/${sampleRes.totalQueried}, P2 elev=${sampleRes.samples[1].elevation}`
    );

    console.log("12) Creating Alignment Tuyen_Test with horizontal curve R=20m...");
    const alignRes = parseToolResult(
      await client.callTool({
        name: "c3d_create_alignment",
        arguments: {
          name: "Tuyen_Test",
          startingStation: 0,
          points: [
            { x: 15, y: 20 },
            { x: 60, y: 20, radius: 20 },
            { x: 100, y: 80 },
          ],
        },
      })
    );
    console.log(
      `   Alignment=${alignRes.name}, len=${alignRes.length?.toFixed(3)}, entities=${alignRes.entityCount}, warnings=${JSON.stringify(alignRes.warnings)}`
    );

    console.log("13) Reading alignment geometry & station/offset conversion...");
    const geomRes = parseToolResult(
      await client.callTool({
        name: "c3d_get_alignment_geometry",
        arguments: { alignmentName: "Tuyen_Test", sampleInterval: 25 },
      })
    );
    const soRes = parseToolResult(
      await client.callTool({
        name: "c3d_station_offset_convert",
        arguments: {
          alignmentName: "Tuyen_Test",
          xyPoints: [{ x: 35, y: 25, label: "CheckLeft5m" }],
          stationOffsets: [{ station: 20, offset: -5, label: "Sta20Left5" }],
        },
      })
    );
    console.log(
      `   Entities=${geomRes.entityCount}, Samples=${geomRes.samples?.length}, XY->SO=${JSON.stringify(soRes.xyToStationOffset[0])}`
    );

    console.log("14) Creating Surface Profile (EG) and Layout Profile (FG with vertical curve)...");
    const egProf = parseToolResult(
      await client.callTool({
        name: "c3d_create_surface_profile",
        arguments: {
          name: "EG_Tuyen_Test",
          alignmentName: "Tuyen_Test",
          surfaceName: "EG_TuNhien",
        },
      })
    );
    const endSta = Number(alignRes.endingStation.toFixed(3));
    const midSta = Number((endSta * 0.5).toFixed(3));
    const fgProf = parseToolResult(
      await client.callTool({
        name: "c3d_create_layout_profile",
        arguments: {
          name: "FG_Tuyen_Test",
          alignmentName: "Tuyen_Test",
          pvis: [
            { station: 0, elevation: 12.0 },
            { station: midSta, elevation: 14.5, curveLength: 25 },
            { station: endSta, elevation: 13.0 },
          ],
        },
      })
    );
    const profList = parseToolResult(
      await client.callTool({
        name: "c3d_list_profiles",
        arguments: { alignmentName: "Tuyen_Test", sampleStations: [0, midSta, endSta] },
      })
    );
    console.log(
      `   EG=${egProf.name} (${egProf.pviCount} PVIs), FG=${fgProf.name} (${fgProf.pviCount} PVIs, warnings=${JSON.stringify(fgProf.warnings)}), listed=${profList.count}`
    );

    console.log("15) Testing AutoLISP execution via c3d_run_lisp...");
    const lispRes = parseToolResult(
      await client.callTool({
        name: "c3d_run_lisp",
        arguments: { expression: '(list (+ 2000 22) (getvar "CLAYER"))' },
      })
    );
    console.log("   LISP result:", JSON.stringify(lispRes));

    console.log("16) Zooming extents and capturing viewport PNG screenshot...");
    const zoomRes = parseToolResult(
      await client.callTool({ name: "c3d_zoom", arguments: { mode: "extents" } })
    );
    fs.mkdirSync(path.dirname(SCREENSHOT_PATH), { recursive: true });
    const imgRes = parseToolResult(
      await client.callTool({
        name: "c3d_export_view_image",
        arguments: { outputPath: SCREENSHOT_PATH, width: 1280, height: 720 },
      })
    );
    console.log("   Zoom:", JSON.stringify(zoomRes));
    console.log("   Screenshot:", JSON.stringify(imgRes));

    console.log("17) Reading MCP resource civil3d://summary...");
    const summaryRes = await client.readResource({ uri: "civil3d://summary" });
    const summary = JSON.parse(summaryRes.contents[0].text);
    console.log("   Summary Civil3D:", JSON.stringify(summary.civil3d));

    console.log("\n=== ALL 17 LIVE CIVIL 3D 2022 MCP TESTS PASSED! ===");
  } finally {
    await client.close();
  }
}

run().catch((err) => {
  console.error("\nTEST FAILED:", err);
  process.exit(1);
});
