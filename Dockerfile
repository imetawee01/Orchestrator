# Multi-stage build for the Employee Assistant Orchestrator API.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY EmployeeAssistant.Orchestrator.sln ./
COPY src/Orchestrator.Core/Orchestrator.Core.csproj src/Orchestrator.Core/
COPY src/Orchestrator.Infrastructure/Orchestrator.Infrastructure.csproj src/Orchestrator.Infrastructure/
COPY src/Orchestrator.Api/Orchestrator.Api.csproj src/Orchestrator.Api/
COPY src/Orchestrator.Eval/Orchestrator.Eval.csproj src/Orchestrator.Eval/
COPY tests/Orchestrator.UnitTests/Orchestrator.UnitTests.csproj tests/Orchestrator.UnitTests/
COPY tests/Orchestrator.IntegrationTests/Orchestrator.IntegrationTests.csproj tests/Orchestrator.IntegrationTests/
COPY tests/Mocks/MockLlm/MockLlm.csproj tests/Mocks/MockLlm/
COPY tests/Mocks/MockAgents/MockAgents.csproj tests/Mocks/MockAgents/

RUN dotnet restore src/Orchestrator.Api/Orchestrator.Api.csproj

COPY src/ src/
COPY config/ config/
COPY prompts/ prompts/
COPY tests/routing_eval.yaml tests/routing_eval.yaml

RUN dotnet publish src/Orchestrator.Api/Orchestrator.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
COPY --from=build /src/config ./config
COPY --from=build /src/prompts ./prompts
COPY --from=build /src/tests/routing_eval.yaml ./tests/routing_eval.yaml

ENTRYPOINT ["dotnet", "Orchestrator.Api.dll"]
