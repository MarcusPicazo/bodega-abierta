# App image. Build from this folder: docker build -t bodega-abierta-web .
FROM node:22-slim AS build
WORKDIR /source
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
ENV BUILD_STANDALONE=1 NEXT_TELEMETRY_DISABLED=1
RUN npm run build

FROM node:22-slim
WORKDIR /app
ENV NODE_ENV=production NEXT_TELEMETRY_DISABLED=1 HOSTNAME=0.0.0.0 PORT=3000
COPY --from=build /source/.next/standalone ./
COPY --from=build /source/.next/static ./.next/static
COPY --from=build /source/public ./public
EXPOSE 3000
USER node
CMD ["node", "server.js"]
