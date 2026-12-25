## Summary
Brief description of what this PR changes.

## Type of Change
- [ ] Bug fix
- [ ] New MCP tool / Civil 3D bridge handler
- [ ] Documentation / examples
- [ ] AutoLISP utility
- [ ] Refactor / tests

## Checklist
- [ ] `node --check server.js && node --check bridge-client.js` passes
- [ ] `npm test` passes inside `mcp-server/`
- [ ] (If C# bridge changed) Compiled `Civil3DMcpBridge.dll` cleanly via `bridge-dotnet/build.ps1`
- [ ] Updated `README.md` if tools, parameters, or setup changed
- [ ] No `.dwg`, compiled `.dll`/`.pdb`, `node_modules/`, credentials, or machine-specific paths committed
