FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/CarAnalyzer.Api/CarAnalyzer.Api.csproj src/CarAnalyzer.Api/
RUN dotnet restore src/CarAnalyzer.Api/CarAnalyzer.Api.csproj
COPY src/CarAnalyzer.Api/ src/CarAnalyzer.Api/
RUN dotnet publish src/CarAnalyzer.Api/CarAnalyzer.Api.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys /app/App_Data/photos && chown -R app:app /home/app/.aspnet /app/App_Data
COPY --from=build /out .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "CarAnalyzer.Api.dll"]
