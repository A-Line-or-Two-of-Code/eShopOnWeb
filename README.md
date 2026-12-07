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

    The in-memory database cannot run transactions, so checkout is refused in this mode: the checkout page says that checkout is not available and leaves the basket unchanged. Checkout saves the order and removes the basket in one transaction, so that a failure partway cannot leave an order beside a basket that can be ordered again.

    Signing in does not move the items of a basket you filled before signing in, because that move also needs a transaction. Sign-in still succeeds, and those items stay in the anonymous basket: sign out in the same browser to see them again.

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

    The first time you run the application, it will seed both databases with data such that you should see products in the store. When `ASPNETCORE_ENVIRONMENT` is `Development`, you should also be able to log in using the demouser@microsoft.com account (see [Sample accounts and the administrator](#sample-accounts-and-the-administrator)).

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
export ESHOP_ADMIN_EMAIL="you@example.com"
read -rs -p "Administrator password: " ESHOP_ADMIN_PASSWORD && export ESHOP_ADMIN_PASSWORD
docker-compose build
docker-compose up
```

`ESHOP_JWT_SIGNING_KEY` is the key that signs the admin API's tokens. Compose passes the same value to both apps and refuses to start without it (see [The JWT signing key](#the-jwt-signing-key)).

Compose runs the apps in the `Docker` environment, so the sample accounts are not created. Instead, the Web app creates an administrator from `ESHOP_ADMIN_EMAIL` and `ESHOP_ADMIN_PASSWORD`, and Compose refuses to start without them. Replace the email with your own. Generate the password in a password manager or take it from your secret store, and paste it at the `read` prompt. The prompt does not show what you type, so the password stays out of the terminal output and the shell history. You sign in with the same password from the password manager. It must have at least 6 characters, with an uppercase letter, a lowercase letter, a digit and a symbol (see [Sample accounts and the administrator](#sample-accounts-and-the-administrator)).

The administrator is created only on the first start against an empty identity database. On later runs against the same database, the app leaves that administrator as it is, so sign in with its current password. If you changed the password in the app, `ESHOP_ADMIN_PASSWORD` no longer signs in. Compose still needs the variable, so keep supplying the value from your secret store; the app does not read it for an administrator that already exists.

Outside `Development`, an app stops when it cannot prepare the identity database. On a first `docker-compose up`, that can happen while SQL Server is still starting. If so, run `docker-compose up` again.

You should be able to make requests to localhost:5106 for the Web project, and localhost:5200 for the Public API project once these commands complete. Inside their containers both apps listen on port 8080 and run as the image's non-root `app` user. If you have any problems, especially with login, try from a new guest or incognito browser instance.

You can also run the applications by using the instructions located in their `Dockerfile` file in the root of each project. Again, run these commands from the root of the solution (where the .sln file is located). Set `ESHOP_JWT_SIGNING_KEY`, `ESHOP_ADMIN_EMAIL` and `ESHOP_ADMIN_PASSWORD` with the commands above first, in the same shell, so both containers get the same key. The Web container also needs `ConnectionStrings__IdentityConnection` pointing to a SQL Server it can reach, as `src/Web/Dockerfile` describes. Without it, the container stops before it creates the administrator. Without the two administrator settings, a container outside `Development` has no administrator.

## The JWT signing key

The Web app issues the tokens that the Blazor admin page sends to the Public API, and the Public API validates them, so both apps must use the same signing key. The key in `AuthorizationConstants.JWT_SECRET_KEY` is published in this repository, so anyone could forge an administrator token with it. That sample key is used only when `ASPNETCORE_ENVIRONMENT` is `Development` and no key is configured. Never deploy with the `Development` environment.

In every other environment, set `Authentication__JwtSigningKey` (the `Authentication:JwtSigningKey` setting) on both apps to the same randomly generated value of at least 32 bytes, for example the output of `openssl rand -base64 48`. An app with a missing or shorter key, or with the published sample key, stops at startup.

When an existing deployment moves to this version, switch Web and the Public API to the new key at the same time. Tokens signed with the old sample key stop working at once, so API clients and signed-in admin users must sign in again. Do not keep the old key configured for compatibility, because anyone can sign tokens with it.

## Sample accounts and the administrator

The sample accounts `demouser@microsoft.com` and `admin@microsoft.com` share the password in `AuthorizationConstants.DEFAULT_PASSWORD`, which is published in this repository. Anyone could sign in with them, and `admin@microsoft.com` is an administrator. The apps therefore create these accounts only when `ASPNETCORE_ENVIRONMENT` is `Development`, and only there does the login page show their credentials.

In every other environment, create the administrator from private settings. Set `Identity__Administrator__Email` (the `Identity:Administrator:Email` setting) and `Identity__Administrator__Password` (the `Identity:Administrator:Password` setting), for example as environment variables or user secrets. Never commit them to `appsettings` files. At startup the app does the following:

- When no user has that email, it creates the user with that password and makes it an administrator.
- When the user is already an administrator, it leaves the user alone. A restart never resets a password you have since changed.
- When a user that is not an administrator already has that email, it reports an error and makes nobody an administrator. Anyone can register an account, so an existing account is never promoted. Choose an email that no account uses.

Set these settings on the Web app only, as the Compose file does. Both apps prepare the same identity database at startup, so if both create the administrator at the same moment, one of them can fail.

In every environment, the app refuses to start when only one of the two settings is set, when the email is one of the sample user names, or when the password is the published sample password. Without either setting, no administrator is created. Outside `Development`, any failure while preparing the identity database stops the app instead of being logged and ignored. Such failures include a password that does not meet the app's password rules, an email that an existing account uses, and a database that is not reachable yet. In `Development` these failures are logged and the app keeps running.

### Upgrading a deployment that has the sample accounts

A database created by an earlier version holds both sample accounts with the published password. Earlier versions also make `admin@microsoft.com` an administrator again every time they start. So stop every Web and Public API instance of the earlier version before the first new instance starts, and do not start an earlier version on the database again. Otherwise an earlier instance that restarts gives the administrator role back.

When a host outside `Development` starts on such a database, it disables the published credentials:

- It removes the password from each sample account that still has the published password, so nobody can sign in to it. The account rows and their baskets and orders stay.
- A sample account whose password was already changed keeps that password. Anyone could have changed it while the published password worked, so `admin@microsoft.com` stops being an administrator in any case. Use the private administrator settings above for administration.
- Removing the password or the administrator role changes the account's security stamp. A sample account's sign-in cookies and admin API tokens are refused when they do not carry its current security stamp. So every session and token of `admin@microsoft.com`, and of a sample account that still had the published password, stops working. Sign in again to get new ones.
- `demouser@microsoft.com` with a password that was already changed keeps its stamp, so its sessions opened with that changed password keep working. Ending them would not lock anyone out, because whoever knows that password can sign in again. Remove the account if you do not trust whoever changed its password.
- A sample account cannot be given the published password again, and the sample user names can no longer be registered.

After the new instances have started, and before you send traffic to the site again, check in the identity database that `admin@microsoft.com` has no row in the `AspNetUserRoles` table.

To finish the upgrade, set the private administrator settings described above. Also switch both apps to a new `Authentication__JwtSigningKey` at the same time (see [The JWT signing key](#the-jwt-signing-key)). That ends every token issued before the upgrade, not only those for the sample accounts.

## Community Extensions

We have some great contributions from the community, and while these aren't maintained by Microsoft we still want to highlight them.

[eShopOnWeb VB.NET](https://github.com/VBAndCs/eShopOnWeb_VB.NET) by Mohammad Hamdy Ghanem
