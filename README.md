[![Build Status](https://github.com/dotnet-architecture/eShopOnWeb/workflows/eShopOnWeb%20Build%20and%20Test/badge.svg)](https://github.com/dotnet-architecture/eShopOnWeb/actions)

# Microsoft eShopOnWeb ASP.NET Core Reference Application

Sample ASP.NET Core reference application, powered by Microsoft, demonstrating a single-process (monolithic) application architecture and deployment model. If you're new to .NET development, read the [Getting Started for Beginners](https://github.com/dotnet-architecture/eShopOnWeb/wiki/Getting-Started-for-Beginners) guide.

A list of Frequently Asked Questions about this repository can be found [here](https://github.com/dotnet-architecture/eShopOnWeb/wiki/Frequently-Asked-Questions).

## Overview Video

[Steve "ardalis" Smith](https://twitter.com/ardalis) recorded [a live stream providing an overview of the eShopOnWeb reference app](https://www.youtube.com/watch?v=vRZ8ucGac8M&ab_channel=Ardalis) in October 2020. 

## eBook

This reference application is meant to support the free .PDF download ebook: [Architecting Modern Web Applications with ASP.NET Core and Azure](https://aka.ms/webappebook), updated to **ASP.NET Core 6.0**. [Also available in ePub/mobi formats](https://dotnet.microsoft.com/learn/web/aspnet-architecture).

You can also read the book in online pages at the .NET docs here: 
https://docs.microsoft.com/dotnet/architecture/modern-web-apps-azure/

[<img src="https://dotnet.microsoft.com/blob-assets/images/e-books/aspnet.png" height="300" />](https://dotnet.microsoft.com/learn/web/aspnet-architecture)

The **eShopOnWeb** sample is related to the [eShopOnContainers](https://github.com/dotnet/eShopOnContainers) sample application which, in that case, focuses on a microservices/containers-based application architecture. However, **eShopOnWeb** is much simpler in regards to its current functionality and focuses on traditional Web Application Development with a single deployment.

The goal for this sample is to demonstrate some of the principles and patterns described in the [eBook](https://aka.ms/webappebook). It is not meant to be an eCommerce reference application, and as such it does not implement many features that would be obvious and/or essential to a real eCommerce application.

> ### VERSIONS
> #### The `main` branch is currently running ASP.NET Core 10.0.
> #### Older versions are tagged.

## Topics (eBook TOC)

- Introduction
- Characteristics of Modern Web Applications
- Choosing Between Traditional Web Apps and SPAs
- Architectural Principles
- Common Web Application Architectures
- Common Client Side Technologies
- Developing ASP.NET Core MVC Apps
- Working with Data in ASP.NET Core Apps
- Testing ASP.NET Core MVC Apps
- Development Process for Azure-Hosted ASP.NET Core Apps
- Azure Hosting Recommendations for ASP.NET Core Web Apps

## Running the sample

The store's home page should look like this:

![eShopOnWeb home page screenshot](https://user-images.githubusercontent.com/782127/88414268-92d83a00-cdaa-11ea-9b4c-db67d95be039.png)

Most of the site's functionality works with just the web application running. However, the site's Admin page relies on Blazor WebAssembly running in the browser, and it must communicate with the server using the site's PublicApi web application. You'll need to also run this project. You can configure Visual Studio to start multiple projects, or just go to the PublicApi folder in a terminal window and run `dotnet run` from there. After that from the Web folder you should run `dotnet run --launch-profile Web`. Now you should be able to browse to `https://localhost:5001/`.   Note that if you use this approach, you'll need to stop the application manually in order to build the solution (otherwise you'll get file locking errors).

After cloning or downloading the sample you must setup your database. 
To use the sample with a persistent database, you will need to run its Entity Framework Core migrations before you will be able to run the app.

You can also run the samples in Docker (see below).

### Configuring the sample to use SQL Server

1. By default, the project uses a real database. If you want an in memory database, you can add in `appsettings.json`

    ```json
   {
       "UseOnlyInMemoryDatabase": true
   }

    ```

1. Ensure your connection strings in `appsettings.json` point to a local SQL Server instance.
1. Ensure the tool EF was already installed. You can find some help [here](https://docs.microsoft.com/ef/core/miscellaneous/cli/dotnet)

    ```
    dotnet tool update --global dotnet-ef
    ```

1. Open a command prompt in the Web folder and execute the following commands:

    ```
    dotnet restore
    dotnet tool restore
    dotnet ef database update -c catalogcontext -p ../Infrastructure/Infrastructure.csproj -s Web.csproj
    dotnet ef database update -c appidentitydbcontext -p ../Infrastructure/Infrastructure.csproj -s Web.csproj
    ```

    These commands will create two separate databases, one for the store's catalog data and shopping cart information, and one for the app's user credentials and identity data.

1. Run the application.

    The first time you run the application, it will seed both databases with data such that you should see products in the store, and you should be able to log in using the demouser@microsoft.com account.

    Note: If you need to create migrations, you can use these commands:

    ```
    -- create migration (from Web folder CLI)
    dotnet ef migrations add InitialModel --context catalogcontext -p ../Infrastructure/Infrastructure.csproj -s Web.csproj -o Data/Migrations

    dotnet ef migrations add InitialIdentityModel --context appidentitydbcontext -p ../Infrastructure/Infrastructure.csproj -s Web.csproj -o Identity/Migrations
    ```

## Running the sample using Docker

You can run the Web sample by running these commands from the root folder (where the .sln file is located):

```
export ESHOP_JWT_SIGNING_KEY="$(openssl rand -base64 48)"
docker-compose build
docker-compose up
```

`ESHOP_JWT_SIGNING_KEY` is the key that signs the admin API's tokens. Compose passes the same value to both apps and refuses to start without it (see [The JWT signing key](#the-jwt-signing-key)).

You should be able to make requests to localhost:5106 for the Web project, and localhost:5200 for the Public API project once these commands complete. Inside their containers both apps listen on port 8080 and run as the image's non-root `app` user. If you have any problems, especially with login, try from a new guest or incognito browser instance.

Compose reads both `docker-compose.yml` and `docker-compose.override.yml`, and the stack needs both. The first file sets the start order, and the second sets the environment, the ports and the signing key.

The stack starts in this order:

- The `sqlserver` service runs the `mcr.microsoft.com/mssql/server:2022-latest` image. Its health check logs in with `sqlcmd` and runs `SELECT 1`. An open port is not enough, because SQL Server opens the port before it accepts logins. The first start can take a minute or more.
- Web and the Public API start only after that health check passes. If SQL Server never becomes healthy, Compose reports that the dependency failed and does not start them.
- Web applies the database migrations and seeds the sample catalog and users. The Public API does not migrate or seed. It sets `DatabaseSeeding__Mode=WaitForSeedThenServe` and checks the database until the migrations are applied, the catalog has items, the demo user exists, and the sample administrator has its role. After each check that fails, it waits 5 seconds before the next one, and it serves requests only once a check succeeds. If the database is still not ready after 60 checks, it logs an error and exits. This way the two apps never run the first migration at the same time.

If you already ran this stack with the earlier `mcr.microsoft.com/azure-sql-edge` image, read this before you update. The databases live inside the `sqlserver` container, because Compose mounts no volume for them. The image change makes Compose replace that container on the next `docker compose up`. The new container starts with empty databases, and Web seeds the sample data again. Any catalog changes, orders and accounts you made are lost. If you want to keep them, copy the database files out before you update, and copy them into the new container before it first starts:

```
# Before you pull this change, with the old stack still in place
docker compose stop
docker cp "$(docker compose ps -aq sqlserver)":/var/opt/mssql/data ./mssql-data-backup

# After you pull this change
docker compose create
docker cp ./mssql-data-backup/. "$(docker compose ps -aq sqlserver)":/var/opt/mssql/data
docker compose up
```

These steps have not been tested against a running container. If SQL Server cannot open the copied files (for example, because of file ownership inside the container), the backup still holds them, so you can retry or attach the databases by hand.

That SQL Server image is published for amd64 only. `docker-compose.yml` sets `platform: linux/amd64` for it, so on Apple Silicon and other arm64 machines Docker must be able to emulate amd64. Docker Desktop can do this, and it runs slower.

Web still answers on its port after a seeding failure, so an open port does not prove the stack works. To check the stack, open the catalog at localhost:5106 and sign in, and request localhost:5200/api/catalog-items from the Public API. Also check that the Web logs do not contain `An error occurred seeding the DB.`, and that the Public API container is still running.

You can also run the applications by using the instructions located in their `Dockerfile` file in the root of each project. Again, run these commands from the root of the solution (where the .sln file is located). Set `ESHOP_JWT_SIGNING_KEY` with the `export` command above first, in the same shell, so both containers get the same key.

## The JWT signing key

The Web app issues the tokens that the Blazor admin page sends to the Public API, and the Public API validates them, so both apps must use the same signing key. The key in `AuthorizationConstants.JWT_SECRET_KEY` is published in this repository, so anyone could forge an administrator token with it. That sample key is used only when `ASPNETCORE_ENVIRONMENT` is `Development` and no key is configured. Never deploy with the `Development` environment.

In every other environment, set `Authentication__JwtSigningKey` (the `Authentication:JwtSigningKey` setting) on both apps to the same randomly generated value of at least 32 bytes, for example the output of `openssl rand -base64 48`. An app with a missing or shorter key, or with the published sample key, stops at startup.

When an existing deployment moves to this version, switch Web and the Public API to the new key at the same time. Tokens signed with the old sample key stop working at once, so API clients and signed-in admin users must sign in again. Do not keep the old key configured for compatibility, because anyone can sign tokens with it.

## Community Extensions

We have some great contributions from the community, and while these aren't maintained by Microsoft we still want to highlight them.

[eShopOnWeb VB.NET](https://github.com/VBAndCs/eShopOnWeb_VB.NET) by Mohammad Hamdy Ghanem
