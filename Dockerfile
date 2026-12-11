# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy csproj files first for better layer caching
COPY BE/ThreeKnightStorage.Domain/ThreeKnightStorage.Domain.csproj BE/ThreeKnightStorage.Domain/
COPY BE/ThreeKnightStorage.Contracts/ThreeKnightStorage.Contracts.csproj BE/ThreeKnightStorage.Contracts/
COPY BE/ThreeKnightStorage.Application/ThreeKnightStorage.Application.csproj BE/ThreeKnightStorage.Application/
COPY BE/ThreeKnightStorage.Infrastructure/ThreeKnightStorage.Infrastructure.csproj BE/ThreeKnightStorage.Infrastructure/
COPY BE/ThreeKnightStorage/ThreeKnightStorage.csproj BE/ThreeKnightStorage/

RUN dotnet restore BE/ThreeKnightStorage/ThreeKnightStorage.csproj

# Copy the rest of the backend source code
COPY BE/ BE/

RUN dotnet publish BE/ThreeKnightStorage/ThreeKnightStorage.csproj -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

# Ensure appsettings.json exists so AddJsonFile("appsettings.json", optional: false) never crashes
# Real secrets (ConnectionStrings, JwtSettings, CorsSettings) are injected via Environment Variables
RUN [ -f appsettings.json ] || echo '{}' > appsettings.json

# Support dynamic PORT from Render/Railway/Cloud Run (defaults to 8080)
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-8080} dotnet ThreeKnightStorage.dll"]

