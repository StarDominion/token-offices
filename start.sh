#!/usr/bin/env bash
# Runs the office and its bridge until you close the window or press Ctrl+C here; then both stop.
# Sets the office up first, or rebuilds it, when needed.
#   ./start.sh [path to Godot 4.8 .NET]
set -e
cd "$(dirname "$0")"
if ! command -v node >/dev/null; then
  echo "Node.js was not found. Install it from https://nodejs.org" >&2
  exit 1
fi
node setup.mjs --if-needed "$@"
exec node bridge/start.mjs
