# Build stage: has the SDK and the source, and is thrown away.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# The project file alone first: packages are restored again only when it changes.
COPY TripleBackend/TripleBackend.csproj .
RUN dotnet restore

COPY TripleBackend/ .
RUN dotnet publish --no-restore -c Release -p:UseAppHost=false -o /app

# Final image: the runtime and the published files only. No settings, no secrets.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TripleBackend.dll"]
