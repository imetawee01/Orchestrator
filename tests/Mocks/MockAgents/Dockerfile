FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY tests/Mocks/MockAgents/MockAgents.csproj tests/Mocks/MockAgents/
RUN dotnet restore tests/Mocks/MockAgents/MockAgents.csproj
COPY tests/Mocks/MockAgents/ tests/Mocks/MockAgents/
RUN dotnet publish tests/Mocks/MockAgents/MockAgents.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MockAgents.dll"]
