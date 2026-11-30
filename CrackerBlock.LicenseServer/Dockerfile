# Multi-stage build (works on both linux/arm64 t4g.micro and linux/amd64 t3.micro)
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY src/CrackerBlock.LicenseServer/CrackerBlock.LicenseServer.csproj src/CrackerBlock.LicenseServer/
RUN dotnet restore src/CrackerBlock.LicenseServer/CrackerBlock.LicenseServer.csproj

COPY src/CrackerBlock.LicenseServer/ src/CrackerBlock.LicenseServer/
RUN dotnet publish src/CrackerBlock.LicenseServer/CrackerBlock.LicenseServer.csproj \
    -c Release -o /app/publish --no-restore

# Use Debian-slim runtime for full glibc compatibility with SQLitePCLRaw.bundle_e_sqlcipher (x64 & arm64)
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

RUN groupadd -r appuser && useradd -r -g appuser -u 1001 appuser \
    && mkdir -p /app/data \
    && chown -R appuser:appuser /app

COPY --from=build /app/publish .

USER appuser
ENV DOTNET_EnableDiagnostics=0
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 5000
EXPOSE 5051

ENTRYPOINT ["dotnet", "CrackerBlock.LicenseServer.dll"]
