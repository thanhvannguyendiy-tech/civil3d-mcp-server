FROM node:22-slim

WORKDIR /app/mcp-server

COPY mcp-server/package.json mcp-server/package-lock.json ./
RUN npm ci --omit=dev

COPY mcp-server/server.js mcp-server/bridge-client.js ./

ENV CIVIL3D_MCP_HOST=127.0.0.1
ENV CIVIL3D_MCP_PORT=18765

ENTRYPOINT ["node", "server.js"]
