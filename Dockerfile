FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY FlagShip.Api.csproj ./
RUN dotnet restore FlagShip.Api.csproj
COPY . .
RUN dotnet publish FlagShip.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FlagShip.Api.dll"]
