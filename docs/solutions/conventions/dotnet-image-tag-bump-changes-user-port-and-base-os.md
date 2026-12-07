---
module: Container images and dev container
date: 2026-12-07
problem_type: convention
component: infrastructure
severity: medium
audience: both
related_components:
  - development_workflow
tags:
  - docker
  - dotnet-upgrade
  - non-root
  - devcontainer
applies_when:
  - Changing the tag of mcr.microsoft.com/dotnet/aspnet or dotnet/sdk images in src/Web/Dockerfile, src/PublicApi/Dockerfile or .devcontainer/Dockerfile
  - Editing port mappings or volume mounts in docker-compose.override.yml
---
# A .NET image tag bump changes the user, the port and the base OS

## Context

The .NET 10 upgrade moved the images from `aspnet:6.0`/`sdk:6.0` (and `sdk:5.0` for the dev container) to the `10.0` tags. The newer images change three defaults that the Dockerfiles and the compose file relied on. Changing only the tag still builds, so each break shows up later.

## Solution

Treat the tag change as four edits that go together:

- **Port.** The app listens on 8080, not 80. Set `EXPOSE 8080`, set `ASPNETCORE_URLS=http://+:8080` in compose, and map `5106:8080` and `5200:8080`. Also fix the standalone `docker run` comments in each Dockerfile, not only compose.
- **User.** The aspnet image ships a non-root `app` user but still runs as root. Add `USER $APP_UID` to each runtime stage. Do not take the absence of `USER root` as proof.
- **Mounts.** Under the `app` user the home folder is `/home/app`. Move the read-only https and user-secrets mounts from `/root/...` to `/home/app/...`.
- **Dev container.** The `sdk:10.0` image is based on Ubuntu 24.04, which already has an `ubuntu` user and group with ID 1000. The `groupadd`/`useradd` lines that create `vscode` with ID 1000 then fail. Remove the existing user first: `if id -u ubuntu > /dev/null 2>&1; then userdel --remove ubuntu; fi`. This keeps `remoteUser` as `vscode`.

## Why it matters

A container that is still on port 80 answers nothing on the mapped host port. A container that is still root reads the mounted development secrets and HTTPS keys with more access than it needs. Mounts left under `/root` are silently missing for the `app` user. The dev container fails to build before anyone can open it.

## Evidence

PR #3 changes `src/Web/Dockerfile` and `src/PublicApi/Dockerfile` to the `10.0` tags and adds `USER $APP_UID` with the comment that the aspnet image provides the `app` user but does not switch to it. `src/PublicApi/Dockerfile` replaces `EXPOSE 80` and `EXPOSE 443` with `EXPOSE 8080`. `docker-compose.override.yml` moves to port 8080 and to `/home/app` mounts. `.devcontainer/Dockerfile` adds the `userdel --remove ubuntu` step. The review record for PR #3 shows the old user-creation lines on `ubuntu:24.04` failing with `groupadd: GID '1000' already exists` (exit 4), and the new lines succeeding on both `ubuntu:24.04` and `ubuntu:22.04`. The full dev container image build was not run, because pulling the SDK image was refused.
