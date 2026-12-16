#!/bin/bash
# Recompute «Итоги 2026». Member data stays in $OUT (outside the repo); only the aggregate
# site/data/year.json lands in the repo.
#   OUT=~/recap-2026 2026/scripts/run.sh            # export, stats, topics, community
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:?set OUT to a folder outside the repo}
mkdir -p "$OUT"
DB='host=bot-data.postgres.database.azure.com port=5432 dbname=chats user=projects sslmode=require connect_timeout=20'

echo "1/6 export (read-only)"
PGOPTIONS='-c default_transaction_read_only=on' psql "$DB" -X -c "\copy (SELECT messageid, created_at, user_tgid, user_login, user_name, reply_to_messageid, user_message FROM messages WHERE chat_tgid='-1002424547330' AND is_bot=false AND created_at>='2024-01-01' ORDER BY created_at) TO '$OUT/messages.csv' WITH CSV HEADER"

echo "2/6 per-user stats"
python3 -I "$REPO/2026/scripts/recaps.py" "$OUT/messages.csv" "$OUT/recaps.json" --insights "$REPO/landing-main/content/insights"

echo "3/6 topics (OpenRouter; cached per person, only new text is paid for)"
OPENROUTER_API_KEY=${OPENROUTER_API_KEY:-$(grep '^OPENROUTER_API_KEY=' "$REPO/backend/backend.env" | cut -d= -f2-)} \
  python3 -I "$REPO/2026/scripts/topics.py" "$OUT/messages.csv" "$OUT/recaps.json" \
  --threads "$REPO/landing-main/data/insight_threads.yaml" --cache "$OUT/topics-cache" --prune --hide "$OUT/quotes-hide.txt"

echo "4/6 community numbers for the landing"
python3 -I "$REPO/2026/scripts/community.py" "$OUT/messages.csv" "$REPO/2026/site/data/year.json" \
  --insights "$REPO/landing-main/content/insights" --threads "$REPO/landing-main/data/insight_threads.yaml"

echo "5/6 core members and the anonymous network (needs networkx: PY=/path/to/venv/python)"
PY=${PY:-python3}
"$PY" -I "$REPO/2026/scripts/core.py" "$OUT/messages.csv" "$REPO/2026/site/data/core.json" "$OUT/core-people.json"
"$PY" -I "$REPO/2026/scripts/network_view.py" "$OUT/messages.csv" "$REPO/2026/site/static/data/network.json" \
  "$REPO/2026/site/data/core_people.json" "$OUT/core-map.json"
# Avatars of the named core: Telegram photo, else the 2025 avatar, else initials (needs Pillow and TG_BOT_TOKEN)
"$PY" -I "$REPO/2026/scripts/core_avatars.py" "$OUT/core-map.json" "$REPO/2026/site/static/img/core" \
  --fallback "$REPO/2025/hugo-claude/data/profiles.json"
# One-sentence summaries for the hover cards (OpenRouter; cached, known people keep theirs)
python3 -I "$REPO/2026/scripts/core_bios.py" "$OUT/messages.csv" "$OUT/core-map.json" "$REPO/2026/site/data/core_people.json" \
  --threads "$REPO/landing-main/data/insight_threads.yaml" --cache "$OUT/core-bios-cache"

echo "6/6 maturity from the texts (OpenRouter, DeepSeek; cached by batch: a rerun pays only for new messages)"
python3 -I "$REPO/2026/scripts/maturity.py" "$OUT/messages.csv" "$OUT" --workers 32
python3 -I "$REPO/2026/scripts/thread_topics.py" "$OUT/messages.csv" "$OUT" --threads "$REPO/landing-main/data/insight_threads.yaml"
python3 -I "$REPO/2026/scripts/aggregate_maturity.py" "$OUT/messages.csv" "$OUT" "$REPO/2026/site/data/maturity.json" \
  --threads "$REPO/landing-main/data/insight_threads.yaml"

echo "Done. Named core list (private, for asking consent): $OUT/core-people.json"
echo "Upload with: OUT=$OUT ADMIN_API_KEY=... 2026/scripts/upload.sh"
