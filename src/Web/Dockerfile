# RUN ALL CONTAINERS FROM ROOT (folder with .sln file):
# docker-compose build
# docker-compose up
#
# RUN JUST THIS CONTAINER FROM ROOT (folder with .sln file):
# docker build --pull -t web -f src/Web/Dockerfile .
#
# RUN COMMAND (the app listens on port 8080; outside Development it needs a private signing key,
# the same one PublicApi uses, and creates no sample accounts, so pass the private administrator settings).
# Generate the key once and use the same value for both apps. Paste the administrator password from a
# password manager; the prompt does not show it. The docker run line sets the signing key and the
# password in docker's environment under the names the app reads, and `-e Authentication__JwtSigningKey`
# and `-e Identity__Administrator__Password` pass only those names, so neither value ever appears in the
# docker command's arguments:
#  export ESHOP_JWT_SIGNING_KEY="$(openssl rand -base64 48)"
#  export ESHOP_ADMIN_EMAIL="you@example.com"
#  read -rs -p "Administrator password: " ESHOP_ADMIN_PASSWORD && export ESHOP_ADMIN_PASSWORD
#  Authentication__JwtSigningKey="$ESHOP_JWT_SIGNING_KEY" Identity__Administrator__Password="$ESHOP_ADMIN_PASSWORD" \
#    docker run --name eshopweb --rm -it -p 5106:8080 \
#    -e Authentication__JwtSigningKey -e Identity__Administrator__Email="$ESHOP_ADMIN_EMAIL" \
#    -e Identity__Administrator__Password web
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY *.sln .
COPY . .
WORKDIR /app/src/Web
RUN dotnet restore

RUN dotnet publish -c Release -o out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/src/Web/out ./
# The aspnet image provides the non-root "app" user but does not switch to it.
USER $APP_UID

# Optional: Set this here if not setting it from docker-compose.yml
# ENV ASPNETCORE_ENVIRONMENT Development

ENTRYPOINT ["dotnet", "Web.dll"]
