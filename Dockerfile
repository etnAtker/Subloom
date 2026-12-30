FROM --platform=$BUILDPLATFORM oven/bun:1.2.23 AS bun
FROM --platform=$BUILDPLATFORM node:22-bookworm-slim AS frontend
COPY --from=bun /usr/local/bin/bun /usr/local/bin/bun
WORKDIR /web
COPY web/package.json web/bun.lock ./
RUN bun install --frozen-lockfile
COPY web/ ./
RUN bun run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.*.props global.json ./
COPY src/ src/
ARG TARGETARCH
RUN dotnet restore src/Subloom.Host -a "$TARGETARCH"
COPY --from=frontend /web/dist/ web/dist/
ARG SUBLOOM_VERSION
ARG SourceRevisionId
RUN dotnet publish src/Subloom.Host -c Release -a "$TARGETARCH" --self-contained false \
    -o /output --no-restore -p:SkipWebBuild=true
COPY LICENSE THIRD-PARTY-NOTICES.txt /output/

# CI 用同名 BuildKit 上下文提供测试过的发布目录，跳过源码编译。
FROM scratch AS packages
ARG TARGETARCH
COPY --from=build /output/ /${TARGETARCH}/

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
ARG TARGETARCH
ENV ASPNETCORE_HTTP_PORTS=8080 DATA_DIR=/data
USER app
WORKDIR /data
WORKDIR /app
COPY --from=packages /${TARGETARCH}/ ./
ENTRYPOINT ["dotnet","Subloom.Host.dll"]
CMD ["server"]
