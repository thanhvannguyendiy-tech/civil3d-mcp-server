# Security Policy

## Local-Only Design

`civil3d-mcp-server` is designed for local workstation use:

- `Civil3DMcpBridge.dll` binds strictly to `127.0.0.1` (`IPAddress.Loopback`), not `0.0.0.0`.
- Communication between `mcp-server/server.js` and your AI assistant uses local stdio JSON-RPC.
- No telemetry, remote endpoints, or cloud relays are built into this project.

## Trust Boundary Notice

Tools such as `c3d_run_lisp` and `c3d_send_command` execute code/commands directly inside the active Autodesk Civil 3D process under the current Windows user's permissions. Only connect MCP clients you trust and inspect any third-party `.lsp` scripts before loading them.

## Reporting a Vulnerability

If you discover a security issue, please avoid posting exploit details in a public issue before a fix is available. Open a GitHub Security Advisory (via the repository's **Security** tab) with reproduction steps and affected version details.
