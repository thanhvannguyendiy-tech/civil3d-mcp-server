# AutoLISP Utilities

This directory contains standalone AutoLISP helpers that complement `civil3d-mcp-server` and can be loaded directly inside AutoCAD / Civil 3D or invoked through `c3d_run_lisp`.

## `PickToaDo.lsp` — Command: `PKTD`

Geodesic point coordinate leader labeling following surveying convention (`X = Northing / CAD Y`, `Y = Easting / CAD X`, `H = Elevation / CAD Z`).

### Features
- Uses `entmake` directly for `LINE` leaders and `MTEXT` labels (fast, predictable, independent of `COMMAND` echo or active object snaps).
- Safe `*error*` handler restores `OSMODE`, `CMDECHO`, and `CLAYER` on cancel or error.
- Remembers the last text height chosen by the user in the current drawing session.
- Automatically aligns the leader knee and `MTEXT` attachment point left or right relative to the picked point.

### Usage
1. Load the file in Civil 3D via `APPLOAD`, or via MCP:
   ```json
   { "filePath": "C:/path/to/civil3d-mcp-server/autolisp/PickToaDo.lsp" }
   ```
2. Run `PKTD`, confirm text height, pick a point, then pick the label placement point.
3. Repeat for multiple points or press `Enter` to exit.
