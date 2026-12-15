FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ModbusSimulator/ModbusSimulator.csproj src/ModbusSimulator/
RUN dotnet restore src/ModbusSimulator/ModbusSimulator.csproj
COPY src/ModbusSimulator/ src/ModbusSimulator/
RUN dotnet publish src/ModbusSimulator/ModbusSimulator.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV SIM_PORT=5020
EXPOSE 5020
ENTRYPOINT ["dotnet", "ModbusSimulator.dll"]
