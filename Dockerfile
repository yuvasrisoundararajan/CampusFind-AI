FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY cloud-backend/CampusFindCloud.csproj cloud-backend/
RUN dotnet restore cloud-backend/CampusFindCloud.csproj

COPY cloud-backend/ cloud-backend/
WORKDIR /src/cloud-backend

RUN dotnet publish CampusFindCloud.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app

COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000

ENTRYPOINT ["dotnet", "CampusFindCloud.dll"]