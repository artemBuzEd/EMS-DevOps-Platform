#!/usr/bin/env bash
set -euo pipefail

# auth is on so even a single member replica set needs a key file
keyfile=/etc/mongo-keyfile
rm -f "$keyfile"
openssl rand -base64 756 > "$keyfile"
chmod 400 "$keyfile"
chown mongodb:mongodb "$keyfile"

exec docker-entrypoint.sh mongod --replSet rs0 --keyFile "$keyfile" "$@"
