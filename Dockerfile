# API image. Build from the repository root: docker build -t bodega-abierta-api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/BodegaAbierta.Domain/*.csproj src/BodegaAbierta.Domain/
COPY src/BodegaAbierta.Application/*.csproj src/BodegaAbierta.Application/
COPY src/BodegaAbierta.Infrastructure/*.csproj src/BodegaAbierta.Infrastructure/
COPY src/BodegaAbierta.Api/*.csproj src/BodegaAbierta.Api/
RUN dotnet restore src/BodegaAbierta.Api
COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/BodegaAbierta.Api --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "BodegaAbierta.Api.dll"]
