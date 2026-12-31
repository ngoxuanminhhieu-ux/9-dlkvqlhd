FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/Shared/Shared.csproj src/Shared/
COPY src/QueueWorker/QueueWorker.csproj src/QueueWorker/
RUN dotnet restore src/QueueWorker/QueueWorker.csproj

COPY src/Shared/ src/Shared/
COPY src/QueueWorker/ src/QueueWorker/
WORKDIR /src/src/QueueWorker
RUN dotnet publish QueueWorker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "QueueWorker.dll"]
