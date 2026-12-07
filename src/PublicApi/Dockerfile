#See https://aka.ms/containerfastmode to understand how Visual Studio uses this Dockerfile to build your images for faster debugging.
#
# RUN JUST THIS CONTAINER FROM ROOT (folder with .sln file):
# docker build --pull -t publicapi -f src/PublicApi/Dockerfile .
#
# RUN COMMAND (the app listens on port 8080; outside Development it needs a private signing key,
# the same one Web uses). Generate the key once and use the same value for both apps:
#  export ESHOP_JWT_SIGNING_KEY="$(openssl rand -base64 48)"
#  docker run --name eshoppublicapi --rm -it -p 5200:8080 -e Authentication__JwtSigningKey="$ESHOP_JWT_SIGNING_KEY" publicapi

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app
COPY . .
#COPY ["src/PublicApi/PublicApi.csproj", "./PublicApi/"]
#RUN dotnet restore "./PublicApi/PublicApi.csproj"
#COPY . .
WORKDIR "/app/src/PublicApi"
RUN dotnet restore

RUN dotnet build "./PublicApi.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "./PublicApi.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
# The aspnet image provides the non-root "app" user but does not switch to it.
USER $APP_UID
ENTRYPOINT ["dotnet", "PublicApi.dll"]
