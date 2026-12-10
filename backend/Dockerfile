FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/MiniBank.Domain/MiniBank.Domain.csproj src/MiniBank.Domain/
COPY src/MiniBank.Api/MiniBank.Api.csproj src/MiniBank.Api/
RUN dotnet restore src/MiniBank.Api/MiniBank.Api.csproj
COPY src/ src/
RUN dotnet publish src/MiniBank.Api -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "MiniBank.Api.dll"]
