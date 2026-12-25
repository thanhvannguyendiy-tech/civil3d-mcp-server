# Workflow Examples

Ready-to-use natural-language prompts for **Claude Code**, **Claude Desktop**, or **Cursor** connected to `civil3d-mcp-server`, showing the exact MCP tool chains executed inside Autodesk Civil 3D.

All examples use synthetic survey coordinates from [`examples/sample_survey_penzd.csv`](../examples/sample_survey_penzd.csv).

---

## Workflow 1 — Import Survey CSV, Build TIN Surface & Sample Elevations

**Prompt:**
> Check if Civil 3D is connected (launch it in Metric mode if not), open a new drawing, import `examples/sample_survey_penzd.csv` as `PENZD` COGO points, create a Point Group named `PG_EG` matching raw description `TN*`, build a TIN surface named `EG_Site` from `PG_EG`, and sample elevations and slopes at `(25, 30)`, `(60, 50)`, and `(95, 70)`.

**Expected MCP Tool Chain:**
1. `c3d_status` → verifies bridge health (or calls `c3d_launch` with `profile: "<<C3D_Metric>>"`).
2. `c3d_new_drawing` → creates a clean Metric drawing.
3. `c3d_create_cogo_points` → imports the 25 synthetic `PENZD` points (`TN`).
4. `c3d_create_point_group` → creates `PG_EG` with `includeRawDescriptions: "TN*"`.
5. `c3d_create_tin_surface` → builds `EG_Site` from `pointGroupNames: ["PG_EG"]`.
6. `c3d_sample_surface_elevation` → returns interpolated elevation, slope ratio, slope `%`, and slope direction at each queried point.

---

## Workflow 2 — Horizontal Alignment, EG Profile & FG Layout Profile

**Prompt:**
> On the active drawing with surface `EG_Site`, create an alignment named `Road_Centerline` starting at station `0+000` with PIs `(15, 20)`, `(60, 20, radius: 20)`, and `(100, 80)`. Extract the horizontal curve geometry, convert `(35, 25)` to station/offset, create the existing-ground profile `EG_Road`, and add a design layout profile `FG_Road` with a 25 m symmetric parabolic vertical curve at the midpoint.

**Expected MCP Tool Chain:**
1. `c3d_create_alignment` → builds `Road_Centerline` with tangents and `R = 20 m` circular curve.
2. `c3d_get_alignment_geometry` → returns tangents, curve `R / Delta / T / E / L`, and sampled stations.
3. `c3d_station_offset_convert` → converts XY coordinates to `(station, offset)` and vice versa.
4. `c3d_create_surface_profile` → samples `EG_Site` along `Road_Centerline` into `EG_Road`.
5. `c3d_create_layout_profile` → creates `FG_Road` from PVIs with `curveLength: 25`.
6. `c3d_list_profiles` → verifies grades and sampled elevations at start, mid, and end stations.

---

## Workflow 3 — Earthwork Cut/Fill Volume Comparison

**Prompt:**
> Compare our existing ground surface `EG_Site` against the proposed grading surface `FG_Pad` by creating a TIN Volume Surface named `VOL_CutFill`, then summarize the cut, fill, and net earthwork volumes in cubic meters.

**Expected MCP Tool Chain:**
1. `c3d_list_surfaces` → confirms both `EG_Site` and `FG_Pad` exist.
2. `c3d_create_volume_surface` → computes `VOL_CutFill` (`baseSurfaceName: "EG_Site"`, `comparisonSurfaceName: "FG_Pad"`) and returns Cut, Fill, and Net volumes.

---

## Workflow 4 — AutoLISP Automation & Viewport Visual QA

**Prompt:**
> Load `autolisp/PickToaDo.lsp`, evaluate `(list (+ 2000 22) (getvar "CLAYER"))` to verify the active layer, zoom extents, and capture a 1280×720 PNG screenshot of the Civil 3D viewport so I can inspect the drawing visually.

**Expected MCP Tool Chain:**
1. `c3d_run_lisp` → loads `PickToaDo.lsp` (making `PKTD` available) and safely evaluates the LISP expression, returning the result.
2. `c3d_zoom` → executes `mode: "extents"`.
3. `c3d_export_view_image` → exports a `1280×720` PNG image of the live Civil 3D viewport.
