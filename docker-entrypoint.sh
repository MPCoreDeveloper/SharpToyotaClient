#!/bin/sh
set -eu

# Home Assistant bind-mounts the app's private /data directory as root. The
# application itself runs as the unprivileged `app` user; this short root phase
# only repairs ownership, then drops privileges with setpriv (util-linux).
if [ "$(id -u)" = "0" ]; then
    data_dir="${DASHBOARD_DATA_DIR:-/data}"
    mkdir -p "$data_dir"
    chown -R app:app "$data_dir"
    exec setpriv --reuid=app --regid=app --init-groups dotnet /app/SharpToyotaClient.Dashboard.dll "$@"
fi

exec dotnet /app/SharpToyotaClient.Dashboard.dll "$@"
