# --- Stage 1: Build & Publish ---
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Cached NuGet restore layer (only the .csproj files are copied)
COPY ["Directory.Build.props", "./"]
COPY ["src/UAI.ZeroVP.DTO/UAI.ZeroVP.DTO.csproj", "src/UAI.ZeroVP.DTO/"]
COPY ["src/UAI.ZeroVP.Data/UAI.ZeroVP.Data.csproj", "src/UAI.ZeroVP.Data/"]
COPY ["src/UAI.ZeroVP.API/UAI.ZeroVP.API.csproj", "src/UAI.ZeroVP.API/"]
RUN dotnet restore "src/UAI.ZeroVP.API/UAI.ZeroVP.API.csproj"

# .editorconfig sets dotnet_analyzer_diagnostic.category-Security.severity = error.
# Without it the Roslyn Security analyzers are not enforced during docker build.
# Copied after restore so that editing it does not invalidate the restore layer.
COPY [".editorconfig", "./"]

# Copy the sources and publish the API
COPY src/ src/
WORKDIR "/src/src/UAI.ZeroVP.API"
RUN dotnet publish "UAI.ZeroVP.API.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Build an ultra-light HealthCheck tool (avoids installing curl/wget in the runtime image).
# The explicit 4 s timeout stays below the 5 s healthcheck timeout in docker-compose.yml
# (the HttpClient default is 100 s).
WORKDIR /src/HealthCheck
RUN dotnet new console --framework net10.0 --no-restore && \
    echo 'using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) }; var res = await client.GetAsync(args.Length > 0 ? args[0] : "http://localhost:8080/health"); Environment.Exit(res.IsSuccessStatusCode ? 0 : 1);' > Program.cs && \
    dotnet publish -c Release -o /app/publish/healthcheck /p:UseAppHost=false

# --- Stage 2: Runtime ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080

# The folders for file logs and the task file must exist and belong to the non-root user
# (otherwise the app cannot write to them). Created before switching to USER.
RUN mkdir -p /app/logs /app/data && chown $APP_UID /app/logs /app/data

# Run as a non-root user ($APP_UID = 1654)
USER $APP_UID

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "UAI.ZeroVP.API.dll"]
