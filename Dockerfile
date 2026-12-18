FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /work
COPY Directory.Build.props .
COPY src/MatMonkey.Web/MatMonkey.Web.csproj src/MatMonkey.Web/
RUN dotnet restore src/MatMonkey.Web
COPY src/ src/
COPY extension/ extension/
COPY scripts/kleinanzeigen-template-manager.user.js scripts/
ARG Channel=local
ARG BuildNumber=0
ARG BuildDate
RUN set -eu; \
    date="${BuildDate:-$(date -u +%Y%m%d)}"; \
    flags="-p:Channel=$Channel -p:BuildNumber=$BuildNumber -p:BuildDate=$date"; \
    version="$(dotnet msbuild src/MatMonkey.Web $flags -getProperty:InformationalVersion)"; \
    sed -i "s/\"version\": \"0.1.0\"/\"version\": \"0.1.$BuildNumber\", \"version_name\": \"$version\"/" extension/manifest.json; \
    dotnet publish src/MatMonkey.Web --no-restore -c Release -o /publish $flags

FROM mcr.microsoft.com/dotnet/aspnet:10.0
LABEL org.opencontainers.image.source="https://github.com/Real-TTX/MatMonkey"
WORKDIR /app
COPY --from=build /publish/ ./
RUN mkdir -p /data && chown app:app /data
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "MatMonkey.Web.dll", "--DataPath=/data"]
