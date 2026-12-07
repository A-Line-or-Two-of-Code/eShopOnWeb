---
module: Docker Compose
date: 2026-12-07
problem_type: convention
component: infrastructure
severity: high
audience: both
related_components:
  - database
  - documentation
tags:
  - docker-compose
  - data-loss
  - sql-server
  - upgrade
applies_when:
  - A change edits the image of a Compose database service that mounts no volume for its data.
---
# Changing a Compose database image deletes data that no volume holds

## Context

The `sqlserver` service in `docker-compose.yml` mounts no volume. Its databases live in the container's writable layer. This change replaced `mcr.microsoft.com/azure-sql-edge` with `mcr.microsoft.com/mssql/server:2022-latest`. When the image changes, the next `docker-compose up` recreates the container. The new container starts empty, Web seeds the sample data again, and the user's catalog changes, orders and accounts are lost.

## Solution

When a change edits the image of a database service with no volume, document the upgrade in the same change:

- Put the warning before the first start command in the README, not after it. A reader runs commands in order.
- Stop every writer first. Here that is `docker compose stop eshopwebmvc eshoppublicapi` and any other client on port 1433. Otherwise an order placed after the backup is lost.
- Keep a fallback copy of the old container (`docker commit`) before you change anything.
- Back up only the application databases, verify the backups with `RESTORE VERIFYONLY`, and restore them into the new server. Do not copy the whole data directory, because that brings the old server's system databases into a different image.
- Start only the database service, check the row counts, and then start the apps.

## Why it matters

The diff is one image line. Nothing in the Compose file shows that the data is not on a volume. CI starts no stack, so the loss happens only on a user's machine, on the first start after they update.

## Evidence

- PR #11 changes the `sqlserver` image in `docker-compose.yml`, and the service declares no `volumes`.
- `README.md` in the same pull request adds the warning at the top of "Running the sample using Docker" and a section, "Keeping your data when you update from azure-sql-edge". Its four steps stop the apps, commit the old container, back up and verify the `CatalogDb` and `Identity` databases, restore them, and check the counts.
- The README itself says that these steps have not been tested against a running container. A live backup and restore across the two images was not run for this pull request.
