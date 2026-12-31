#!/usr/bin/env bash
# The extension downloads `install.sh` from the tag of the daemon release it names and runs it only when its SHA-256 is the
# one compiled in. This script holds the two together before an extension is released: src_vs_code/min-daemon.json names the
# release (`installDaemon`) and the hash (`installerSha256`), and the file at that tag must have it. A wrong pin would make
# every installation stop at its hash check.
#
#   verify-installer-pin.sh
#
# Run from the root of a checkout that has the tags.
set -euo pipefail

readonly PINS='src_vs_code/min-daemon.json'

refuse() {
  echo "::error::installer pin: $*"
  exit 1
}

pins="$(python3 -c '
import json, sys
pins = json.load(open(sys.argv[1], encoding="utf-8"))
print(pins["installDaemon"], pins["installerSha256"])
' "$PINS")" || refuse "$PINS names no installDaemon with its installerSha256"
read -r version pinned <<< "$pins"

file="refs/tags/daemon-v$version:install.sh"
git cat-file -e "$file" 2> /dev/null || refuse "this checkout has no install.sh at daemon-v$version"
real="$(git cat-file blob "$file" | sha256sum | cut -d ' ' -f 1)"
[ "$real" = "$pinned" ] || refuse "install.sh of daemon-v$version is $real, and $PINS says $pinned: set INSTALL_DAEMON_SHA256 in src_vs_code/src/client/handshake.ts"
echo "installer pin: install.sh of daemon-v$version is $real"
