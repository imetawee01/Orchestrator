FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY tests/Mocks/MockLlm/MockLlm.csproj tests/Mocks/MockLlm/
RUN dotnet restore tests/Mocks/MockLlm/MockLlm.csproj
COPY tests/Mocks/MockLlm/ tests/Mocks/MockLlm/
RUN dotnet publish tests/Mocks/MockLlm/MockLlm.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MockLlm.dll"]
