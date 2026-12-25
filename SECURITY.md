# Security Policy

## Local-Only Design

`civil3d-mcp-server` is designed for local workstation use:

- `Civil3DMcpBridge.dll` binds strictly to `127.0.0.1` (`IPAddress.Loopback`), not `0.0.0.0`.
- Communication between `mcp-server/server.js` and your AI assistant uses local stdio JSON-RPC.
- No telemetry, remote endpoints, or cloud relays are built into this project.

## Trust Boundary Notice

Tools such as `c3d_run_lisp` and `c3d_send_command` execute code/commands directly inside the active Autodesk Civil 3D process under the current Windows user's permissions. Only connect MCP clients you trust and inspect any third-party `.lsp` scripts before loading them.

## Production Drawing Guardrails (`v1.2.0`)

- **MCP `ToolAnnotations`:** Every tool declares `readOnlyHint` and `destructiveHint` so hosts can gate mutating operations with user confirmation.
- **Read-Only Mode:** Set `CIVIL3D_MCP_READ_ONLY=true` to reject all write/destructive tools in the Node.js MCP layer before any request reaches the TCP bridge (and force `c3d_open_drawing` to open read-only).
- **Dry-Run & Read-Only Drawing Guard:** Pass `dryRun: true` to preview item count and XY bounds without writing. In the `.NET` bridge, `SafetyGuards.cs` refuses non-Save-As writes on read-only drawings.
- **Units, CRS & Axis-Order Validation:** Use `expectedUnits`, `expectedCoordinateSystem`, and `coordinateOrder: "EN" | "NE"` (or env defaults `CIVIL3D_MCP_EXPECTED_UNITS` / `CIVIL3D_MCP_EXPECTED_CRS`) to abort writes if the active drawing does not match your coordinate expectations.

## Reporting a Vulnerability

If you discover a security issue, please avoid posting exploit details in a public issue before a fix is available. Open a GitHub Security Advisory (via the repository's **Security** tab) with reproduction steps and affected version details.
