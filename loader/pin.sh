#!/bin/sh
# After committing a release: points version.json's downloads at that exact commit, so no install ever
# gets a not-yet-updated (or missing) file from GitHub's cache. Commit and push again afterwards.
set -e
cd "$(dirname "$0")"
SHA=$(git rev-parse HEAD)
sed -i "s#/refs/heads/main/loader/dist/u-#/$SHA/loader/dist/u-#g; s#/[0-9a-f]\{40\}/loader/dist/u-#/$SHA/loader/dist/u-#g" version.json
echo "Pinned downloads to $SHA"
