#!/bin/bash
# usage: generate.sh OUTDIR – the 2026 art set with imagegen, 6 at a time. Pick the best of each
# into one folder (name.png) and run install.py. Two prompts were re-run with "Full-bleed …" added.
OUT=$1; mkdir -p "$OUT"
STYLE=(--art-style paper-cut --colors "#00AFCA,#FEC50C,#D97757,#12222B" --bg "#12222B"
  --style-notes "Full-bleed layered paper cut-out illustration with soft shadows between layers, edge to edge, NO frame, NO border, NO ornamental corners. Deep night-blue ground with sky-blue, gold and coral paper layers. Calm, warm, adult and editorial, not childish. Kazakh steppe landscape language: rolling hills, distant mountains, open sky. Absolutely no text, letters, numbers, logos or watermarks. No human faces; people, if any, are small silhouettes."
  --style-name teamleads2026 --no-watermark)
gen() { # name size prompt
  source "$OUT/.style"
  imagegen "${STYLE[@]}" --sizes "$2" -o "$OUT/$1" -p "$3" >"$OUT/$1.log" 2>&1 && echo "ok $1" || echo "FAIL $1"
}
export -f gen; export OUT; declare -p STYLE > "$OUT/.style"
jobs=(
"hero|banner|A wide steppe at night, on the ground a scattered constellation of about two hundred small warm lights connected by thin glowing gold threads into a network that grows denser towards a round open gathering place glowing like a campfire, with small silhouettes sitting around it. Mountains on the horizon. Calm empty sky in the left third for a headline."
"act-winter|content|Winter steppe at night under snow, a single warm round yurt-like gathering place glowing brightly, a tight small circle of lights close around it, the rest of the snowy plain dark and quiet. Feeling: momentum kept by a small close core."
"act-spring|content|Spring steppe at dawn, tulips and fresh grass in paper layers, many new small lights arriving along paths from every direction towards a large open circle where people gather weekly, threads between the lights multiplying. Feeling: opening up, the circle widens."
"act-summer|content|Summer steppe at golden hour, a small busy workshop camp being built: paper scaffolding, a lantern tower, tools, a small robot-like helper figure made of paper (a friendly bot) carrying lanterns, a few silhouettes building. Feeling: building infrastructure together."
"act-autumn|content|Autumn steppe at dusk with golden grass and falling leaves, fewer lights but each one bigger and brighter, deep long threads between them, an open book and a lantern on a hill. Feeling: depth instead of volume, quiet focused conversations."
"honest|content|A paper-cut steppe path at dusk where many small lights enter from the left but only a few continue along the path to the campfire on the right; some lights fade out midway. Melancholic but hopeful, an open gate in the middle inviting them back."
"next-2027|content|Sunrise over the steppe, a wider open gathering circle with empty places waiting, new paths being laid towards it, a few lanterns being lit on a ladder of hills. Feeling: invitation and plans for next year."
"arch-veteran|square|Archetype emblem: an old strong saxaul tree with deep paper roots on a hill under stars, rings of light around its trunk showing many seasons. Centered composition, single subject, generous empty space around."
"arch-hub|square|Archetype emblem: a bright central lantern with many gold threads radiating to small lights around it, like a hub of a network. Centered composition, single subject, generous empty space around."
"arch-asker|square|Archetype emblem: a single spark thrown up into the night sky that unfolds into a branching tree of glowing threads, each branch ending in a small light. Centered composition, single subject, generous empty space around."
"arch-librarian|square|Archetype emblem: a paper-cut shelf of scrolls and books on a steppe hill, little lights flying out of the books like fireflies carrying pages. Centered composition, single subject, generous empty space around."
"arch-sage|square|Archetype emblem: a lone silhouette sitting calmly on a hill under a huge starry sky, one long thoughtful golden thread drifting from them across the sky. Centered composition, single subject, generous empty space around."
"arch-expert|square|Archetype emblem: a sturdy paper bridge made of precise gears and beams crossing a gorge, lights crossing it safely. Centered composition, single subject, generous empty space around."
"arch-rookie|square|Archetype emblem: a young sprout of steppe tulip growing quickly from the ground with a fresh bright light at its tip, a small path leading towards a distant campfire. Centered composition, single subject, generous empty space around."
"arch-companion|square|Archetype emblem: two paper teacups (kese) on a low round table with steam forming a gold thread between them. Centered composition, single subject, generous empty space around."
"arch-sniper|square|Archetype emblem: a single golden arrow of light flying from the dark and lighting up a large circle of lights where it lands. Centered composition, single subject, generous empty space around."
"arch-new-voice|square|Archetype emblem: a small new lantern being lit at the edge of a circle of lights, its first thread reaching towards the others. Centered composition, single subject, generous empty space around."
"arch-quiet-voice|square|Archetype emblem: a quiet lone light on a far hill, listening, faint threads of sound waves reaching it from a distant bright campfire. Peaceful, not lonely. Centered composition, single subject, generous empty space around."
"arch-community|square|Archetype emblem: a round shanyrak (yurt crown) seen from below against the night sky, its lattice made of glowing threads with many small lights. Centered composition, single subject, generous empty space around."
"reader-who|square|Emblem: a small group of paper silhouettes standing on a hill at dusk, each holding a lantern that lights the path for a few smaller lights behind them, like leaders guiding a team. Centered composition, generous empty space around."
"reader-help|square|Emblem: a warm open yurt door at night with light pouring out onto the steppe, a speech-bubble shaped paper lantern hanging at the entrance, a small figure approaching. Feeling: you can come in and ask. Centered composition, generous empty space around."
"reader-tools|square|Emblem: a retro paper-cut computer terminal on a low table in the steppe, its screen glowing sky-blue with an abstract grid of a sudoku-like puzzle (no digits, no letters), small tools (a ruler, a lantern, a compass) around it. Centered composition, generous empty space around."
)
# ONLY="name1 name2" regenerates just those
printf '%s\n' "${jobs[@]}" | { if [ -n "$ONLY" ]; then grep -E "^($(echo $ONLY | tr ' ' '|'))\|"; else cat; fi; } | while IFS='|' read -r n s p; do printf '%s\0%s\0%s\0' "$n" "$s" "$p"; done | xargs -0 -n3 -P6 bash -c 'gen "$0" "$1" "$2"'
