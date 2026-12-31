FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/Shared/Shared.csproj src/Shared/
COPY src/AppointmentApi/AppointmentApi.csproj src/AppointmentApi/
RUN dotnet restore src/AppointmentApi/AppointmentApi.csproj

COPY src/Shared/ src/Shared/
COPY src/AppointmentApi/ src/AppointmentApi/
WORKDIR /src/src/AppointmentApi
RUN dotnet publish AppointmentApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "AppointmentApi.dll"]
