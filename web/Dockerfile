# syntax=docker/dockerfile:1

# The web app: built with Node, served by Caddy (09 §3). Node never runs in the final image.

# ---- Build ----
FROM node:26-alpine AS build
WORKDIR /web

# Packages first: this layer stays cached until package-lock.json changes
COPY package.json package-lock.json ./
RUN npm ci

COPY . .
RUN npx ng build

# ---- Serve ----
FROM caddy:2.11-alpine
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /web/dist/web/browser /srv