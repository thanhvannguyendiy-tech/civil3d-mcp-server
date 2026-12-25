# Contributing

Thank you for your interest in contributing to **civil3d-mcp-server**!

## Development Setup

1. Fork and clone the repository.
2. Install Node.js dependencies and run the offline protocol test suite:
   ```bash
   cd mcp-server
   npm install
   npm test
   ```
3. (Optional, Windows + Civil 3D) Build the .NET bridge:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\bridge-dotnet\build.ps1 -Civil3DVersion 2022
   ```

## Guidelines

- Keep changes focused and well-scoped.
- Ensure `node --check server.js && node --check bridge-client.js` and `npm test` pass before opening a pull request.
- When adding a new MCP tool:
  1. Implement the corresponding handler in `bridge-dotnet/`.
  2. Register the tool schema with `zod` in `mcp-server/server.js`.
  3. Add coverage in `mcp-server/test-protocol.mjs`.
  4. Document the tool in `README.md`.
- Never commit `.dwg` files, compiled `.dll`/`.pdb` binaries, `node_modules/`, or machine-specific paths/credentials.
