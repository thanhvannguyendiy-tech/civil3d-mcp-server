# Civil 3D MCP Server

[![Release](https://img.shields.io/badge/Release-v1.2.0-0ea5e9)](https://github.com/thanhvannguyendiy-tech/civil3d-mcp-server/releases/tag/v1.2.0)
[![MCP Tools](https://img.shields.io/badge/MCP%20Tools-36%20native-14b8a6)](#capabilities-36-mcp-tools--2-resources)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![CI](https://github.com/thanhvannguyendiy-tech/civil3d-mcp-server/actions/workflows/ci.yml/badge.svg)](https://github.com/thanhvannguyendiy-tech/civil3d-mcp-server/actions/workflows/ci.yml)
[![Glama MCP Server](https://glama.ai/mcp/servers/thanhvannguyendiy-tech/civil3d-mcp-server/badges/score.svg)](https://glama.ai/mcp/servers/thanhvannguyendiy-tech/civil3d-mcp-server)
[![Node.js](https://img.shields.io/badge/Node.js-20%2B-339933?logo=node.js&logoColor=white)](https://nodejs.org/)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8%20x64-512BD4)](https://dotnet.microsoft.com/)
[![Protocol](https://img.shields.io/badge/Protocol-MCP-black)](https://modelcontextprotocol.io/)

An open-source **Model Context Protocol (MCP)** server and in-process **.NET Framework 4.8 Bridge** that connects **Claude Code**, **Claude Desktop**, **Cursor**, and any MCP-compatible AI client directly to **Autodesk Civil 3D** on Windows.

It exposes **36 native Civil 3D & AutoCAD tools** and **2 live resources** — covering COGO points, point groups, TIN & volume surfaces, alignments, horizontal curves, station/offset conversion, EG/FG profiles, corridors, pipe networks, feature lines, AutoLISP execution, and viewport screenshot capture.

> *Tiếng Việt:* Máy chủ MCP mã nguồn mở kết nối trực tiếp AI agent (Claude Code, Claude Desktop, Cursor...) với **Autodesk Civil 3D** qua cầu nối .NET Framework 4.8 cục bộ (`127.0.0.1`), cung cấp **36 công cụ chuyên ngành hạ tầng** (điểm COGO, bề mặt TIN/đào đắp, tuyến, trắc dọc, corridor, mạng ống, AutoLISP) kèm tiện ích `autolisp/PickToaDo.lsp`.

---

## Why Civil 3D MCP?

Software developers already have rich MCP servers for databases, browsers, and cloud APIs — yet civil infrastructure, road, grading, and surveying engineers remain largely disconnected from AI-assisted workflows because **Autodesk Civil 3D's .NET API (`AeccDbMgd.dll`) runs exclusively in-process on the Windows UI thread inside `acad.exe`**.

`civil3d-mcp-server` bridges that gap cleanly:
- **Local-first & private:** Strictly bound to `127.0.0.1` loopback — zero external relays, telemetry, or SaaS dependencies.
- **Thread-safe inside `acad.exe`:** Marshals every MCP tool request onto the AutoCAD UI thread inside a `DocumentLock` and database `Transaction`.
- **Inspectable by vision:** `c3d_export_view_image` lets AI assistants capture the active Civil 3D viewport as PNG and verify geometry visually.
- **Graceful offline behavior:** Reports structured connection status even when Civil 3D is closed, and includes `c3d_launch` / `c3d_attach_bridge` lifecycle helpers.

---

## Architecture

![Civil 3D MCP Server Architecture](docs/architecture.svg)

---

## Live Demo Verification

The viewport image below was captured directly from **Autodesk Civil 3D 2022 Metric** via `c3d_export_view_image` after running the automated live end-to-end suite (`npm run test:e2e`), which created a 5×5 synthetic COGO survey grid (25 points), Point Group `PG_TN`, TIN Surface `EG_TuNhien`, Alignment `Tuyen_Test` with a horizontal curve (`R = 20 m`), and EG/FG profiles entirely through MCP tool calls:

![Live Civil 3D 2022 MCP Viewport Capture](docs/civil3d-live-demo.png)

*(Synthetic test coordinates only — matches [`examples/sample_survey_penzd.csv`](examples/sample_survey_penzd.csv).)*

---

## Capabilities (36 MCP Tools + 2 Resources)

### 1. Connection, Lifecycle & Drawing Management (7 tools)
| Tool | Description |
|---|---|
| `c3d_status` | Check live connection, process PIDs, active drawing, units, coordinate system, and `CMDACTIVE`. |
| `c3d_launch` | Launch Civil 3D Metric (or attach via COM `NETLOAD` if already running) and wait for the bridge. |
| `c3d_attach_bridge` | Attempt to attach `Civil3DMcpBridge.dll` to a running Civil 3D session via COM. |
| `c3d_open_drawing` | Open an existing `.dwg` file inside Civil 3D. |
| `c3d_new_drawing` | Create a new drawing (supports custom `.dwt` template). |
| `c3d_save_drawing` | Save the active drawing (or Save As to a specified path). |
| `c3d_zoom` | Zoom viewport (`extents`, `window`, `center`, or entity handle). |

### 2. Inspection & AutoCAD Drawing (8 tools)
| Tool | Description |
|---|---|
| `c3d_get_drawing_summary` | Return drawing metadata, units, extents, layers, and counts of Civil 3D objects. |
| `c3d_list_styles` | List available Civil 3D Surface, Alignment, Profile, and Point styles. |
| `c3d_list_layers` | List all layers with color, linetype, lock, freeze, and visibility states. |
| `c3d_create_or_update_layer` | Create or update layer properties and optionally set it current. |
| `c3d_query_entities` | Query model-space entities with layer/type/bounds filters. |
| `c3d_get_selection` | Inspect currently selected entities in the Civil 3D viewport. |
| `c3d_draw_entities` | Batch-draw lines, polylines, circles, arcs, text, mtext, and points. |
| `c3d_modify_entities` | Modify properties, move, erase, or update selected/handled entities. |

### 3. COGO Points & Point Groups (4 tools)
| Tool | Description |
|---|---|
| `c3d_list_cogo_points` | List COGO points with coordinates, elevation, and raw/full descriptions. |
| `c3d_create_cogo_points` | Create COGO points from JSON arrays or import CSV/TXT (`PENZD`/`PNEZD`/`ENZD`/`NEZD`). |
| `c3d_list_point_groups` | List all Point Groups and their member counts. |
| `c3d_create_point_group` | Create a Point Group filtered by raw description, point numbers, or name patterns. |

### 4. Surfaces — TIN & Earthwork Volumes (4 tools)
| Tool | Description |
|---|---|
| `c3d_list_surfaces` | List TIN, Grid, and Volume surfaces with elevation stats and cut/fill volumes. |
| `c3d_create_tin_surface` | Create a TIN surface from Point Groups, XYZ points, breaklines, or contour handles. |
| `c3d_sample_surface_elevation` | Batch-sample elevation, slope (ratio & %), and slope direction at `(X, Y)` points. |
| `c3d_create_volume_surface` | Create a TIN Volume Surface comparing Base vs Comparison and return Cut/Fill/Net volumes. |

### 5. Alignments, Profiles, Corridors, Pipe Networks & Feature Lines (10 tools)
| Tool | Description |
|---|---|
| `c3d_list_alignments` | List all alignments with station range, length, style, and linked profiles. |
| `c3d_get_alignment_geometry` | Extract horizontal tangents, circular curves (`R`/`Delta`/`T`/`E`/`L`), spirals, and optional samples. |
| `c3d_create_alignment` | Create an alignment from an existing Polyline or PI vertices with circular curve radii. |
| `c3d_station_offset_convert` | Batch-convert between `(X, Y)` and `(Station, Offset)` along an alignment. |
| `c3d_list_profiles` | List EG/FG profiles with PVIs, grades, and optional station evaluation. |
| `c3d_create_surface_profile` | Create an existing-ground (EG) Surface Profile along an alignment. |
| `c3d_create_layout_profile` | Create a design (FG) Layout Profile from PVIs with symmetric parabolic vertical curves. |
| `c3d_list_corridors` | List corridors with baselines, regions, assemblies, and corridor surfaces. |
| `c3d_list_pipe_networks` | List gravity pipe networks with pipe geometry/slope and structure rim/sump data. |
| `c3d_list_feature_lines` | List feature lines with 2D/3D lengths, elevation/grade ranges, and optional vertices. |

### 6. Power Tools: AutoLISP, Commands & Viewport Capture (3 tools)
| Tool | Description |
|---|---|
| `c3d_run_lisp` | Evaluate AutoLISP/Visual LISP expressions and/or load `.lsp` files with captured output. |
| `c3d_send_command` | Send raw AutoCAD/Civil 3D commands asynchronously to the active drawing command line. |
| `c3d_export_view_image` | Capture the current Civil 3D viewport directly as a PNG image for visual inspection. |

### MCP Resources
- `civil3d://status` — Live JSON bridge and active drawing status.
- `civil3d://summary` — Live JSON summary of the active Civil 3D drawing.

---

## Quick Start

### Prerequisites
- **Windows 10/11 (x64)** with **Autodesk Civil 3D 2022–2024 (.NET Framework 4.8)** installed *(tested live on Civil 3D 2022 Metric; 2023–2024 supported via `-Civil3DVersion`; Civil 3D 2025+ `.NET 8` port planned for v2.0)*.
- **Node.js 20+** and `npm`. *(Option B also uses `.NET Framework 4.8` `csc.exe`, preinstalled on Windows.)*

### Option A: 2-Minute Prebuilt Install (Recommended — No Compilation Needed)
1. Download **`Civil3DMcpBridge-v1.2.0-win64.zip`** from the [v1.2.0 Release page](https://github.com/thanhvannguyendiy-tech/civil3d-mcp-server/releases/tag/v1.2.0) and extract it to a permanent folder (e.g., `C:\Tools\Civil3D-MCP\`).
2. Close Civil 3D completely, then **double-click `INSTALL.bat`** (installs `Civil3DMcpBridge.bundle`, runs `npm ci --omit=dev`, and writes `READY_TO_PASTE_MCP_CONFIG.json`).
3. Open Civil 3D and type `MCPSTATUS` to confirm the bridge is listening on `127.0.0.1:18765`, then add the generated config to Claude Code, Claude Desktop, or Cursor.

### Option B: Clone, Build & Install from Source
Close Civil 3D if it is open (so the DLL is unlocked), then run:

```powershell
git clone https://github.com/thanhvannguyendiy-tech/civil3d-mcp-server.git
cd civil3d-mcp-server
powershell -ExecutionPolicy Bypass -File .\build-and-install.ps1
```

For other Civil 3D versions or custom installation directories:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-and-install.ps1 -Civil3DVersion 2024
# or
powershell -ExecutionPolicy Bypass -File .\build-and-install.ps1 -AcadDir "D:\Autodesk\AutoCAD 2024"
```

This compiles `Civil3DMcpBridge.dll`, installs the Autodesk Autoloader bundle to:
`%APPDATA%\Autodesk\ApplicationPlugins\Civil3DMcpBridge.bundle\`
and installs Node.js dependencies in `mcp-server/`.

### 2. Configure Your MCP Client

#### Claude Code
```bash
claude mcp add civil3d -- node /path/to/civil3d-mcp-server/mcp-server/server.js
```

#### Claude Desktop (`%APPDATA%\Claude\claude_desktop_config.json`)
Copy [`examples/claude_desktop_config.json`](examples/claude_desktop_config.json) and replace the path to `server.js`.

#### Cursor / Generic MCP Clients
Copy [`examples/cursor_mcp.json`](examples/cursor_mcp.json) and replace the path to `server.js`.

---

## Workflow Examples & Sample Data

- **[`docs/EXAMPLES.md`](docs/EXAMPLES.md)** — 4 ready-to-run prompt workflows with exact MCP tool chains (CSV → TIN surface, alignment → EG/FG profiles, cut/fill earthwork volumes, AutoLISP + viewport capture).
- **[`examples/sample_survey_penzd.csv`](examples/sample_survey_penzd.csv)** — 25 synthetic `PENZD` survey points for immediate testing.
- **[`examples/claude_desktop_config.json`](examples/claude_desktop_config.json)** — Claude Desktop MCP config template.
- **[`examples/cursor_mcp.json`](examples/cursor_mcp.json)** — Cursor / generic MCP config template.

---

## In-CAD Commands & AutoLISP Utilities

When Civil 3D starts, the plugin autoloads and listens on `127.0.0.1:18765`:
- `MCPSTATUS` — Display bridge status, TCP port, HUD state, and request count.
- `MCPSTART` — Start or restart the loopback TCP listener.
- `MCPSTOP` — Pause the loopback TCP listener.
- `MCPHUD` — Toggle the floating **In-CAD Activity HUD** banner over ModelSpace (auto-shown while AI/MCP works, with `4s` cooldown + emerald done flash -> auto-hide; set `CIVIL3D_MCP_HUD=false` to disable).

Included AutoLISP helper (`autolisp/PickToaDo.lsp`):
- `PKTD` — Pick survey points and place geodesic coordinate leader annotations (`X = Northing`, `Y = Easting`, `H = Elevation`) using `entmake` with safe `*error*` restoration. See [`autolisp/README.md`](autolisp/README.md).

---

## Environment Variables

| Variable | Default | Description |
|---|---|---|
| `CIVIL3D_MCP_HOST` | `127.0.0.1` | Host address of the local TCP bridge. |
| `CIVIL3D_MCP_PORT` | `18765` | TCP port used by both the .NET bridge and MCP server. |
| `CIVIL3D_MCP_HUD` | `true` | Set `false` to disable the floating In-CAD Activity HUD banner over ModelSpace. |
| `CIVIL3D_MCP_READ_ONLY` | `false` | When `true`, blocks all write/destructive tools before reaching the bridge and opens drawings read-only. |
| `CIVIL3D_MCP_EXPECTED_UNITS` | *(unset)* | Optional default unit guard applied to write calls (`Meters`, `Millimeters`, `Feet`, `Inches`, `Unitless`). |
| `CIVIL3D_MCP_EXPECTED_CRS` | *(unset)* | Optional default `CoordinateSystemCode` guard applied to write calls (e.g., `VN-2000`, `UTM84-48N`). |
| `CIVIL3D_EXE` | `C:\Program Files\Autodesk\AutoCAD 2022\acad.exe` | Path to `acad.exe` used by `c3d_launch`. |
| `CIVIL3D_AECBASE_DBX` | `C:\Program Files\Autodesk\AutoCAD 2022\AecBase.dbx` | Path to `AecBase.dbx` passed when launching Civil 3D. |

---

## Safety & Guardrails (`v1.2.0`)

Designed for production CAD/surveying drawings, `civil3d-mcp-server` enforces **two independent protection layers**:

1. **Read/Write Separation & Dry-Run Preview:**
   - Every tool exposes standard MCP `ToolAnnotations` (`readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`) so clients like Claude Code and Claude Desktop can auto-approve inspections while prompting before writes or edits.
   - Set `CIVIL3D_MCP_READ_ONLY=true` to lock a session into strict inspection mode (`c3d_open_drawing` forces read-only and all write/destructive tools abort before contacting Civil 3D).
   - Write and execution tools accept optional `dryRun: true` to validate units/CRS, estimate item count, and report XY bounds without modifying the drawing. All real mutations run inside an atomic AutoCAD `DocumentLock` + `Transaction`.
2. **Units, Coordinate System & Axis-Order Guards:**
   - **Schema layer (`zod`):** Rejects `NaN`/`Infinity` coordinates, validates `expectedUnits` enum values, and supports explicit `coordinateOrder: "EN" | "NE"`.
   - **In-process `.NET Bridge` layer (`SafetyGuards.cs`):** Blocks writes to read-only drawings, compares `expectedUnits` / `expectedCoordinateSystem` against live drawing `INSUNITS` + Civil 3D `UnitZoneSettings`, and automatically swaps surveying `(Northing, Easting)` inputs (`"NE"`) into CAD `(Easting, Northing)` before writing geometry.

---

## Roadmap

- **v1.2** — Civil 3D 2025–2026 (`.NET 8` / `dotnet build` port), plus corridor baseline/region and assembly creation tools.
- **v1.3** — Sample line groups & cross-section export utilities.
- **v1.4** — Automated Civil 3D 2023–2026 compatibility verification matrix.
- **v1.5** — Additional open-source surveying & earthwork AutoLISP helpers.

---

## Security Model

- The .NET bridge binds strictly to `IPAddress.Loopback` (`127.0.0.1`) and never exposes a network listener to external interfaces.
- No telemetry, API keys, or cloud relays are included.
- Because `c3d_run_lisp` and `c3d_send_command` can execute arbitrary AutoCAD/AutoLISP code inside your active session, only connect trusted MCP clients. See [`SECURITY.md`](SECURITY.md).

---

## Testing

### Offline MCP Protocol Suite (runs without Civil 3D, 11/11 checks)
```bash
cd mcp-server
npm install
npm test
```

### Live End-to-End Suite (requires Windows + Autodesk Civil 3D)
```bash
cd mcp-server
npm run test:e2e
```

---

## Glama MCP Directory

This server is listed on [Glama](https://glama.ai/mcp/servers/thanhvannguyendiy-tech/civil3d-mcp-server), where you can browse all 36 MCP tools and 2 resources, check the quality score, and test the server interactively with [MCP Inspector](https://glama.ai/mcp/inspector).

---

## Related Projects

- **[`autocad-mcp-server`](https://github.com/thanhvannguyendiy-tech/autocad-mcp-server)** — Pure AutoCAD companion MCP server (**18 `acad_*` tools**, zero Civil 3D dependencies, runs on plain AutoCAD / Map 3D / Architecture / Mechanical `2022–2024` on port `18766`).

---

## Contributing & Community

Contributions are warmly welcomed! See [`CONTRIBUTING.md`](CONTRIBUTING.md), [`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md), and the issue/PR templates in `.github/`.

---

## License

Released under the [MIT License](LICENSE).
