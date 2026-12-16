#!/bin/bash
# Upload the personal recaps to the live backend. Everything runs on this machine: the export and the
# recaps were built by run.sh into $OUT; member data never goes through GitHub.
# Re-uploading keeps everyone's share links and their public/private choices.
#
#   OUT=~/recap-2026 2026/scripts/upload.sh                  # shows what it will send, asks, uploads
#   OUT=~/recap-2026 2026/scripts/upload.sh --yes            # no question
#   OUT=~/recap-2026 2026/scripts/upload.sh --yes http://127.0.0.1:5080   # another backend
#
# The admin key: $ADMIN_API_KEY, else ADMIN_API_KEY from backend/backend.env.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:?set OUT to the folder run.sh wrote, e.g. ~/recap-2026}
YES=0; [ "${1:-}" = "--yes" ] && { YES=1; shift; }
BASE=${1:-https://2026.teamleads.kz}
KEY=${ADMIN_API_KEY:-$(grep '^ADMIN_API_KEY=' "$REPO/backend/backend.env" 2>/dev/null | cut -d= -f2- || true)}
[ -n "$KEY" ] || { echo "No ADMIN_API_KEY (env or backend/backend.env)" >&2; exit 1; }
FILE="$OUT/recaps.json"
[ -s "$FILE" ] || { echo "No $FILE – run run.sh first" >&2; exit 1; }

python3 -I - "$FILE" <<'EOF'
import json, sys
d = json.load(open(sys.argv[1], encoding="utf-8"))
u = d["users"].values()
c = d.get("community") or {}
print(f"{len(d['users'])} members, data until {c.get('data_until')}, {c.get('messages')} messages")
print(f"  with topics: {sum(1 for x in u if x.get('topics'))}, "
      f"with quotes: {sum(1 for x in u if (x.get('voice') or {}).get('said') or (x.get('topics') or {}).get('said'))}")
EOF
echo "  -> PUT $BASE/api/admin/recaps/2026"
if [ "$YES" != 1 ]; then
  read -r -p "Upload? [y/N] " a; [ "$a" = y ] || { echo "Not uploaded."; exit 0; }
fi
curl -sS --fail-with-body -X PUT "$BASE/api/admin/recaps/2026" \
  -H "X-Api-Key: $KEY" -H "Content-Type: application/json" --data-binary "@$FILE"
echo
