FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ModbusDashboard/ModbusDashboard.csproj src/ModbusDashboard/
RUN dotnet restore src/ModbusDashboard/ModbusDashboard.csproj
COPY src/ModbusDashboard/ src/ModbusDashboard/
RUN dotnet publish src/ModbusDashboard/ModbusDashboard.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ModbusDashboard.dll"]
