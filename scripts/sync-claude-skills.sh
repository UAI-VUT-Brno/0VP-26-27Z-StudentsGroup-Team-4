#!/usr/bin/env bash
# Copies skills/<name>/ to .claude/skills/<name>/ so Claude Code discovers the skill,
# registers the skill's subagents (skills/<name>/agents/*.md) under .claude/agents/,
# and, when skills/<name>/copilot-prompt.md exists, copies it to
# .github/prompts/<name>.prompt.md so GitHub Copilot's VS Code agent mode discovers
# the same command as /<name>. The source of truth stays in skills/ - never edit any
# of the generated copies by hand. See SOUL.md §5 for why the Copilot copy is a thin
# pointer file rather than a second copy of the procedure.
#
#   bash scripts/sync-claude-skills.sh              # sync issue-to-pr
#   bash scripts/sync-claude-skills.sh --check      # change nothing, exit 1 if out of sync
#   bash scripts/sync-claude-skills.sh other-skill  # sync another skill
set -euo pipefail

SKILL="issue-to-pr"
CHECK=0
for arg in "$@"; do
  case "$arg" in
    --check) CHECK=1 ;;
    *) SKILL="$arg" ;;
  esac
done

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SOURCE="$REPO_ROOT/skills/$SKILL"
TARGET="$REPO_ROOT/.claude/skills/$SKILL"
AGENTS_SOURCE="$SOURCE/agents"
AGENTS_TARGET="$REPO_ROOT/.claude/agents"
COPILOT_PROMPT_SOURCE="$SOURCE/copilot-prompt.md"
COPILOT_PROMPT_TARGET="$REPO_ROOT/.github/prompts/$SKILL.prompt.md"

if [[ ! -d "$SOURCE" ]]; then
  echo "Source skill not found: $SOURCE" >&2
  exit 1
fi

if (( CHECK )); then
  status=0

  # 1) The whole skill directory must match its generated copy.
  if ! diff -r "$SOURCE" "$TARGET" > /dev/null 2>&1; then
    echo "Out of sync: $TARGET" >&2
    status=1
  fi

  # 2) Every subagent must be registered under .claude/agents/ with identical content.
  if [[ -d "$AGENTS_SOURCE" ]]; then
    for file in "$AGENTS_SOURCE"/*.md; do
      [[ -e "$file" ]] || continue
      name="$(basename "$file")"
      if ! cmp -s "$file" "$AGENTS_TARGET/$name"; then
        echo "Out of sync: $AGENTS_TARGET/$name" >&2
        status=1
      fi
    done
  fi

  # 3) The Copilot prompt file, when the skill has one, must match its generated copy.
  if [[ -e "$COPILOT_PROMPT_SOURCE" ]]; then
    if ! cmp -s "$COPILOT_PROMPT_SOURCE" "$COPILOT_PROMPT_TARGET"; then
      echo "Out of sync: $COPILOT_PROMPT_TARGET" >&2
      status=1
    fi
  fi

  if (( status == 0 )); then
    echo "In sync: $TARGET, $AGENTS_TARGET and $COPILOT_PROMPT_TARGET"
    exit 0
  fi
  echo "Run: bash scripts/sync-claude-skills.sh $SKILL" >&2
  exit 1
fi

# Skill copy: recreated from scratch so files deleted in skills/ disappear too.
rm -rf "$TARGET"
mkdir -p "$TARGET"
cp -R "$SOURCE/." "$TARGET/"
echo "Synced $SOURCE -> $TARGET"

# Subagent registration: .claude/agents/ is shared, so only the files that exist in
# skills/<name>/agents/ are copied (other agents in that directory are left alone).
if [[ -d "$AGENTS_SOURCE" ]]; then
  mkdir -p "$AGENTS_TARGET"
  for file in "$AGENTS_SOURCE"/*.md; do
    [[ -e "$file" ]] || continue
    cp "$file" "$AGENTS_TARGET/"
    echo "Registered agent: $AGENTS_TARGET/$(basename "$file")"
  done
fi

# Copilot prompt registration: optional, only when the skill ships copilot-prompt.md.
if [[ -e "$COPILOT_PROMPT_SOURCE" ]]; then
  mkdir -p "$(dirname "$COPILOT_PROMPT_TARGET")"
  cp "$COPILOT_PROMPT_SOURCE" "$COPILOT_PROMPT_TARGET"
  echo "Registered Copilot prompt: $COPILOT_PROMPT_TARGET"
fi
