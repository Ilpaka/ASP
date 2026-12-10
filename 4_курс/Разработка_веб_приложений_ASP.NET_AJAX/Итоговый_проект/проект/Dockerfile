FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Kanban.csproj src/
RUN dotnet restore src/Kanban.csproj
COPY . .
RUN dotnet publish src/Kanban.csproj --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
RUN install -d -o app -g app /data
USER app
ENV StoragePath=/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kanban.dll"]
