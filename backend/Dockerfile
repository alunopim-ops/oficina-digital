# syntax=docker/dockerfile:1
# =============================================================================
# API Oficina Digital — build em dois estágios
#  1. sdk:10.0   restaura e publica (camada de restore em cache pelos .csproj)
#  2. aspnet:10.0 só o runtime e os binários, executando como usuário sem privilégios
# =============================================================================

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/OficinaDigital.Domain/OficinaDigital.Domain.csproj                 src/OficinaDigital.Domain/
COPY src/OficinaDigital.Application/OficinaDigital.Application.csproj       src/OficinaDigital.Application/
COPY src/OficinaDigital.Infrastructure/OficinaDigital.Infrastructure.csproj src/OficinaDigital.Infrastructure/
COPY src/OficinaDigital.Api/OficinaDigital.Api.csproj                       src/OficinaDigital.Api/
RUN dotnet restore src/OficinaDigital.Api/OficinaDigital.Api.csproj

COPY src/ src/
RUN dotnet publish src/OficinaDigital.Api/OficinaDigital.Api.csproj \
        -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_NOLOGO=1

# Binários pertencem ao root e são só leitura para o processo da aplicação.
COPY --from=build --chown=root:root /app ./

# APP_UID (1654) é o usuário "app" sem privilégios das imagens oficiais do .NET (8 em diante).
USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["dotnet", "OficinaDigital.Api.dll"]
