# RUN ALL CONTAINERS FROM ROOT (folder with .sln file):
# docker-compose build
# docker-compose up
#
# RUN JUST THIS CONTAINER FROM ROOT (folder with .sln file):
# docker build --pull -t web -f src/Web/Dockerfile .
#
# RUN COMMAND (the app listens on port 8080; outside Development it needs a private signing key,
# the same one PublicApi uses, and creates no sample accounts, so pass the private administrator settings).
#
# The app also needs an identity database on a SQL Server it can reach. The default connection string
# points to Windows LocalDB, which a Linux container cannot use, and outside Development the app stops
# when it cannot prepare the identity database. On startup it applies the identity migrations and then
# creates the administrator, so the SQL Server must meet all of these conditions:
#  - The login can create the Microsoft.eShopOnWeb.Identity database, or owns (db_owner) an existing one.
#  - The connection passes the certificate check. The check runs inside the Web container, so trusting a
#    private certificate authority on the host is not enough. Build an image FROM web, tagged
#    web-private-ca, that, as root, copies the authority's PEM certificate into
#    /usr/local/share/ca-certificates/ under a .crt name and runs update-ca-certificates, then switches
#    back to USER $APP_UID. Run web-private-ca in place of web in the docker run command below.
#    Do not turn the check off instead.
#  - ESHOP_ADMIN_EMAIL is unused in that database, or already belongs to an administrator. The app creates
#    a new administrator with ESHOP_ADMIN_PASSWORD. It leaves an existing administrator and its password
#    unchanged, so in that case sign in with that administrator's current password.
# This command sets only the identity database. CatalogConnection keeps its LocalDB default. The app starts,
# creates the administrator and shows the sign-in page. But everything that reads the catalog database
# fails until you also set ConnectionStrings__CatalogConnection: the home page catalog, the basket, the
# basket count in the page header after sign-in, and sign-in itself when the browser has a basket cookie.
# Inside the container, "localhost" is the container itself, so use a host name the container can reach.
# If SQL Server runs in another container, put both on a private Docker network: add --network <network>
# to docker run, use the SQL Server container's name as <host>, and do not publish its port.
# Only for a disposable local test server with a self-signed certificate and throwaway data, add
# "TrustServerCertificate=True;" to the connection string. It skips the check that the app reached the
# right server, so never use it for a server that holds real accounts.
#
# docker-compose is a local sample only: its SQL Server uses a password published in this repository and
# publishes its port on every host interface. Do not use it as a deployment.
#
# Generate the signing key once and use the same value for both apps. Paste the administrator and SQL
# passwords from a password manager; the prompts do not show them. Choose a SQL password without ";".
# docker run copies each "-e NAME" from this shell, so no secret appears on its command line. Anyone
# allowed to use Docker can still read them with docker inspect.
#  export ESHOP_JWT_SIGNING_KEY="$(openssl rand -base64 48)"
#  export ESHOP_ADMIN_EMAIL="you@example.com"
#  read -rs -p "Administrator password: " ESHOP_ADMIN_PASSWORD && export ESHOP_ADMIN_PASSWORD
#  read -rs -p "SQL Server password: " ESHOP_SQL_PASSWORD
#  export Authentication__JwtSigningKey="$ESHOP_JWT_SIGNING_KEY" \
#    Identity__Administrator__Email="$ESHOP_ADMIN_EMAIL" \
#    Identity__Administrator__Password="$ESHOP_ADMIN_PASSWORD" \
#    ConnectionStrings__IdentityConnection="Server=<host>,1433;Database=Microsoft.eShopOnWeb.Identity;User Id=<login>;Password=$ESHOP_SQL_PASSWORD;"
#  docker run --name eshopweb --rm -it -p 5106:8080 -e Authentication__JwtSigningKey \
#    -e Identity__Administrator__Email -e Identity__Administrator__Password \
#    -e ConnectionStrings__IdentityConnection web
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
