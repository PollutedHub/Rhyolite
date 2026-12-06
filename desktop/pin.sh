#!/bin/sh
# After committing a release: points version.json's downloads at that exact commit, so no install ever
# gets a not-yet-updated (or missing) file from GitHub's cache. Commit and push again afterwards.
set -e
cd "$(dirname "$0")"
SHA=$(git rev-parse HEAD)
# every download must be in that commit, or installs get a 404
FILES=version.json; [ -f version-beta.json ] && FILES="version.json version-beta.json"
for f in $(grep -ho 'dist/u-[^"]*' $FILES); do
  git cat-file -e "$SHA:desktop/$f" 2>/dev/null || { echo "Not committed: desktop/$f (check .gitignore)"; exit 1; }
done
sed -i "s#/refs/heads/main/desktop/dist/u-#/$SHA/desktop/dist/u-#g; s#/[0-9a-f]\{40\}/desktop/dist/u-#/$SHA/desktop/dist/u-#g" $FILES
echo "Pinned downloads to $SHA"
