# One build stage for both .NET services, then one small image each.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props ./
COPY src/Cardflow.Core/Cardflow.Core.csproj src/Cardflow.Core/
COPY src/Cardflow.Data/Cardflow.Data.csproj src/Cardflow.Data/
COPY src/Cardflow.Api/Cardflow.Api.csproj src/Cardflow.Api/
COPY src/Cardflow.Worker/Cardflow.Worker.csproj src/Cardflow.Worker/
RUN dotnet restore src/Cardflow.Api && dotnet restore src/Cardflow.Worker
COPY src/ src/
RUN dotnet publish src/Cardflow.Api -c Release --no-restore -o /out/api \
 && dotnet publish src/Cardflow.Worker -c Release --no-restore -o /out/worker

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS api
WORKDIR /app
COPY --from=build /out/api .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Cardflow.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS worker
WORKDIR /app
COPY --from=build /out/worker .
USER $APP_UID
EXPOSE 8081
ENTRYPOINT ["dotnet", "Cardflow.Worker.dll"]
