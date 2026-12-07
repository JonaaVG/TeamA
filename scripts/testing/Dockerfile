FROM mcr.microsoft.com/dotnet/sdk:11.0.100 AS dotnet-sdk
FROM mcr.microsoft.com/mssql/server:2025-latest@sha256:2b5b581621126574f3d1f75e78d3eebe8d05aedb59ad0cfdf9aa42cb0634d726 AS sql-tools

FROM node:24.15.0-trixie-slim AS built-tests

ENV DOTNET_ROOT=/usr/share/dotnet \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_GENERATE_ASPNET_CERTIFICATE=false \
    DOTNET_NOLOGO=1 \
    GH_STORY_CHROME_BINARY=/usr/bin/google-chrome \
    GH_STORY_CHROMEDRIVER_DIR=/usr/bin \
    SE_OFFLINE=true \
    TZ=Europe/Amsterdam
ENV PATH="/usr/share/dotnet:/opt/mssql-tools18/bin:${PATH}"

RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        ca-certificates chromium chromium-driver curl libgssapi-krb5-2 libicu76 \
        liblttng-ust1t64 libodbc2 libssl3t64 odbcinst openssl tzdata xauth xvfb zlib1g \
    && rm -rf /var/lib/apt/lists/*

COPY --from=dotnet-sdk /usr/share/dotnet /usr/share/dotnet
COPY --from=sql-tools /opt/mssql-tools18 /opt/mssql-tools18
COPY --from=sql-tools /opt/microsoft/msodbcsql18 /opt/microsoft/msodbcsql18

COPY scripts/testing/chrome-for-tests.sh /usr/bin/google-chrome
RUN sed -i 's/\r$//' /usr/bin/google-chrome \
    && chmod 0755 /usr/bin/google-chrome \
    && odbcinst -i -d -f /opt/microsoft/msodbcsql18/etc/odbcinst.ini

WORKDIR /workspace
RUN chown node:node /workspace
USER node

COPY --chown=node:node GentleHealersClient/package.json GentleHealersClient/package-lock.json /workspace/GentleHealersClient/
RUN npm --prefix GentleHealersClient ci

COPY --chown=node:node GentleHealersApi/GentleHealersApi.csproj /workspace/GentleHealersApi/
COPY --chown=node:node GentleHealersApi.Tests/GentleHealersApi.Tests.csproj /workspace/GentleHealersApi.Tests/
RUN dotnet restore GentleHealersApi.Tests/GentleHealersApi.Tests.csproj

COPY --chown=node:node GentleHealersClient/ /workspace/GentleHealersClient/
COPY --chown=node:node GentleHealersApi/ /workspace/GentleHealersApi/
COPY --chown=node:node GentleHealersApi.Tests/ /workspace/GentleHealersApi.Tests/
# The Linux test image resolves this existing mixed-case import like Windows does.
RUN if [ ! -e GentleHealersClient/src/services/googleCalendarApi.js ]; then \
        ln -s GoogleCalendarApi.js GentleHealersClient/src/services/googleCalendarApi.js; \
    fi
RUN npm --prefix GentleHealersClient run build \
    && dotnet build GentleHealersApi.Tests/GentleHealersApi.Tests.csproj -c Release --no-restore

FROM built-tests
ENV SE_BROWSER_PATH=/usr/bin/google-chrome
COPY --chown=node:node scripts/testing/ /workspace/scripts/testing/
RUN sed -i 's/\r$//' /workspace/scripts/testing/run-tests.sh

CMD ["xvfb-run", "-a", "-s", "-screen 0 1600x1200x24", "bash", "/workspace/scripts/testing/run-tests.sh"]
