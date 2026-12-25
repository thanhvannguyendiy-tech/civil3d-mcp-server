# Changelog

All notable changes to this project will be documented in this file.

## [1.0.0] - 2026-12-25

### Added
- Initial open-source MIT release of `civil3d-mcp-server`.
- **36 native MCP tools** across 6 domains: connection/drawing lifecycle, AutoCAD inspection & drafting, COGO points & point groups, TIN & volume surfaces, alignments/profiles/corridors/pipe networks/feature lines, and AutoLISP/command/viewport capture power tools.
- **2 live MCP resources**: `civil3d://status` and `civil3d://summary`.
- In-process **.NET Framework 4.8 x64 Bridge** (`Civil3DMcpBridge.dll`) with Autodesk Autoloader bundle (`MCPSTATUS`, `MCPSTART`, `MCPSTOP`).
- Parameterized `build.ps1` and `build-and-install.ps1` supporting `-Civil3DVersion` and `-AcadDir` (Civil 3D 2022–2025).
- Standalone AutoLISP helper `autolisp/PickToaDo.lsp` (`PKTD` command for geodesic Northing/Easting/Elevation coordinate leader labeling).
- Offline MCP protocol test suite (`mcp-server/test-protocol.mjs`) and portable live e2e test (`mcp-server/test-mcp.mjs`).
- GitHub Actions CI workflow covering Ubuntu & Windows on Node.js 20 and 22.
