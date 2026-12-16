#!/bin/bash
# Upload recaps.json to the backend. Re-uploading keeps everyone's share links and choices.
#   OUT=~/recap-2026 ADMIN_API_KEY=... 2026/scripts/upload.sh [https://2026.teamleads.kz]
set -euo pipefail
OUT=${OUT:?}; KEY=${ADMIN_API_KEY:?}; BASE=${1:-https://2026.teamleads.kz}
curl -sS --fail-with-body -X PUT "$BASE/api/admin/recaps/2026" \
  -H "X-Api-Key: $KEY" -H "Content-Type: application/json" --data-binary "@$OUT/recaps.json"
echo
