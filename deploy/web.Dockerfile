# syntax=docker/dockerfile:1
# HospitalityOS web apps (task 0.12a: staff; 2.13: the landing page at the site root; 3.2: the guest app on 8081). Build context: ./frontend; named
# context "deploy" = ./deploy (nginx config).
#   docker build -f deploy/web.Dockerfile --build-arg APP=staff --build-context deploy=deploy frontend
# Multi-arch (linux/amd64, linux/arm64; .github/workflows/images.yml): the build output is static files, so the build
# stage always runs on the builder's own platform ($BUILDPLATFORM); only the nginx stage is per architecture.

# ---------- build ----------
FROM --platform=$BUILDPLATFORM node:24-alpine AS build
WORKDIR /src
ENV NX_NO_CLOUD=true NX_DAEMON=false CI=true

COPY package.json package-lock.json ./
RUN --mount=type=cache,id=npm,target=/root/.npm npm ci --no-audit --no-fund

COPY . .
ARG APP=staff
# The prerendered landing page (task 2.13) shares the html root with the app: nginx serves its page as /landing.html for
# exactly "/" (deploy/nginx/staff.conf). Its hashed bundles and the shared font files cannot clash with the app's; any
# other file present in both builds with different content fails the build.
RUN npx nx run-many -t build -p ${APP},landing,guest --configuration=production --output-style=static \
 && cp -r dist/apps/guest/browser /out-guest \
 && cp -r dist/apps/${APP}/browser /out \
 && cd dist/apps/landing/browser \
 && rm index.csr.html && mv index.html landing.html \
 && for file in $(find . -type f); do \
      if [ -e "/out/$file" ] && ! cmp -s "$file" "/out/$file"; then echo "landing and ${APP} both ship $file" >&2; exit 1; fi; \
    done \
 && cp -r . /out/

# ---------- runtime ----------
FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime
ARG APP=staff
COPY --from=build /out /usr/share/nginx/html
COPY --from=deploy nginx/${APP}.conf /etc/nginx/conf.d/default.conf
# The guest app (task 3.2): its own server on 8081 and its own document root; it shares nothing with the staff app.
COPY --from=build /out-guest /usr/share/nginx/guest
COPY --from=deploy nginx/guest.conf /etc/nginx/conf.d/guest.conf
EXPOSE 8080 8081
HEALTHCHECK --interval=10s --timeout=3s --start-period=5s --retries=3 \
    CMD wget -q -O /dev/null http://127.0.0.1:8080/healthz || exit 1
